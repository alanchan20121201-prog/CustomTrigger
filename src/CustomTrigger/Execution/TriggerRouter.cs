using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Execution;

public sealed class TriggerRouter
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly RuleExecutionService _executionService;
    private readonly Func<bool>? _isPaused;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAccepted = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSeen = new();

    public TriggerRouter(Func<IReadOnlyList<Rule>> rulesProvider, RuleExecutionService executionService,
        Func<bool>? isPaused = null)
    {
        _rulesProvider = rulesProvider;
        _executionService = executionService;
        _isPaused = isPaused;
    }

    public async Task<IReadOnlyList<RunRecord>> DispatchAsync(TriggerEvent triggerEvent,
        CancellationToken cancellationToken = default)
    {
        if (_isPaused?.Invoke() == true)
        {
            return [];
        }

        List<Rule> matches = _rulesProvider()
            .Where(rule => rule.Enabled && Matches(rule, triggerEvent))
            .OrderBy(rule => rule.Steps.Any(step => step.Type == RuleTypes.LockScreen) ? 1 : 0)
            .ToList();

        List<RunRecord> results = [];
        foreach (Rule rule in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string dedupeKey = $"{rule.Id}|{triggerEvent.TriggerType}|{triggerEvent.DeduplicationKey}";
            DateTimeOffset now = DateTimeOffset.Now;
            TimeSpan debounce = GetDebounce(triggerEvent.TriggerType);
            if (_lastSeen.TryGetValue(dedupeKey, out DateTimeOffset seen) && now - seen < debounce)
            {
                continue;
            }
            _lastSeen[dedupeKey] = now;

            if (_executionService.IsRuleBusy(rule.Id))
            {
                results.Add(_executionService.RecordSkipped(rule, triggerEvent, "busy"));
                continue;
            }

            int cooldown = GetCooldown(rule);
            string cooldownKey = $"{rule.Id}|{triggerEvent.TriggerType}";
            if (_lastAccepted.TryGetValue(cooldownKey, out DateTimeOffset accepted) &&
                now - accepted < TimeSpan.FromSeconds(cooldown))
            {
                continue;
            }

            _lastAccepted[cooldownKey] = now;
            results.Add(await _executionService.ExecuteAsync(rule.Clone(), triggerEvent, cancellationToken)
                .ConfigureAwait(false));
        }

        return results;
    }

    private static bool Matches(Rule rule, TriggerEvent triggerEvent)
    {
        if (rule.Trigger.Type != triggerEvent.TriggerType)
        {
            return false;
        }

        JsonObject data = triggerEvent.Data;
        JsonObject parameters = rule.Trigger.Params;
        switch (triggerEvent.TriggerType)
        {
            case RuleTypes.Usb:
            {
                string expectedLabel = ReadString(parameters, "volumeLabel");
                string expectedDrive = ReadString(parameters, "driveLetter").TrimEnd(':', '\\');
                if (expectedLabel.Length == 0 && expectedDrive.Length == 0)
                {
                    return true;
                }
                string actualLabel = ReadString(data, "volumeLabel");
                string actualDrive = ReadString(data, "driveLetter").TrimEnd(':', '\\');
                return (expectedLabel.Length > 0 &&
                        string.Equals(expectedLabel, actualLabel, StringComparison.OrdinalIgnoreCase)) ||
                       (expectedDrive.Length > 0 &&
                        string.Equals(expectedDrive, actualDrive, StringComparison.OrdinalIgnoreCase));
            }
            case RuleTypes.Wifi:
            {
                if (data["ssidKnown"]?.GetValue<bool>() == false)
                {
                    return true;
                }
                string currentSsid = ReadString(data, "ssid");
                string[] targets = ReadString(parameters, "ssids")
                    .Split(['\r', '\n', ','], StringSplitOptions.RemoveEmptyEntries |
                                             StringSplitOptions.TrimEntries);
                return targets.Any(target => string.Equals(target, currentSsid,
                    StringComparison.OrdinalIgnoreCase));
            }
            case RuleTypes.App:
                return string.Equals(ReadString(parameters, "exeName"),
                    ReadString(data, "exeName"), StringComparison.OrdinalIgnoreCase);
            case RuleTypes.Time:
                return ReadString(parameters, "time") == ReadString(data, "time");
            case RuleTypes.Hotkey:
            {
                bool expectedParsed = HotkeyGesture.TryParse(ReadString(parameters, "combination"),
                    out HotkeyGesture? expected, out _);
                bool actualParsed = HotkeyGesture.TryParse(ReadString(data, "combination"),
                    out HotkeyGesture? actual, out _);
                return expectedParsed && actualParsed && expected is not null && actual is not null &&
                       expected.Modifiers == actual.Modifiers && expected.VirtualKey == actual.VirtualKey;
            }
            default:
                return false;
        }
    }

    private static int GetCooldown(Rule rule)
    {
        if (rule.Trigger.CooldownSeconds > 0)
        {
            return rule.Trigger.CooldownSeconds;
        }
        return rule.Trigger.Type switch
        {
            RuleTypes.Usb => 30,
            RuleTypes.Wifi => 60,
            RuleTypes.App => 60,
            RuleTypes.Hotkey => 1,
            _ => 60
        };
    }

    private static TimeSpan GetDebounce(string triggerType)
    {
        return triggerType switch
        {
            RuleTypes.Usb => TimeSpan.FromSeconds(3),
            RuleTypes.Wifi => TimeSpan.FromSeconds(1),
            RuleTypes.Time => TimeSpan.FromSeconds(1),
            RuleTypes.App => TimeSpan.FromMilliseconds(500),
            RuleTypes.Hotkey => TimeSpan.FromMilliseconds(500),
            _ => TimeSpan.FromMilliseconds(500)
        };
    }

    private static string ReadString(JsonObject obj, string key)
    {
        try
        {
            return obj[key]?.GetValue<string>() ?? "";
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return obj[key]?.ToString() ?? "";
        }
    }
}
