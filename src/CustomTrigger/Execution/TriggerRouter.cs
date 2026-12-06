using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;

namespace CustomTrigger.Execution;

public sealed class TriggerRouter
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly RuleExecutionService _executionService;
    private readonly Func<bool>? _isPaused;
    private readonly TriggerStateStore? _stateStore;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAccepted = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastSeen = new();

    public TriggerRouter(Func<IReadOnlyList<Rule>> rulesProvider, RuleExecutionService executionService,
        Func<bool>? isPaused = null, TriggerStateStore? stateStore = null)
    {
        _rulesProvider = rulesProvider;
        _executionService = executionService;
        _isPaused = isPaused;
        _stateStore = stateStore;
    }

    public async Task<IReadOnlyList<RunRecord>> DispatchAsync(TriggerEvent triggerEvent,
        CancellationToken cancellationToken = default)
    {
        HashSet<string>? idleTransitionRuleIds = triggerEvent.TriggerType == RuleTypes.Idle
            ? AdvanceIdleRuleStates(triggerEvent)
            : null;
        if (_isPaused?.Invoke() == true)
        {
            return [];
        }
        if (!AcceptEnvironmentTransition(triggerEvent))
        {
            return [];
        }

        List<Rule> matches = _rulesProvider()
            .Where(rule => rule.Enabled &&
                           (triggerEvent.TargetRuleId is null ||
                            rule.Id.Equals(triggerEvent.TargetRuleId, StringComparison.OrdinalIgnoreCase)) &&
                           (idleTransitionRuleIds is null ||
                            idleTransitionRuleIds.Contains(rule.Id)) &&
                           (triggerEvent.IsSkipped || Matches(rule, triggerEvent)))
            .OrderBy(rule => rule.Steps.Any(step => step.Type == RuleTypes.LockScreen) ? 1 : 0)
            .ToList();

        List<Task<RunRecord>> pending = [];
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
                pending.Add(Task.FromResult(
                    _executionService.RecordSkipped(rule, triggerEvent, "busy")));
                continue;
            }

            int cooldown = GetCooldown(rule);
            string cooldownKey = $"{rule.Id}|{triggerEvent.TriggerType}";
            bool pairedAudioSwitch = triggerEvent.TriggerType == RuleTypes.AudioDevice &&
                                     triggerEvent.Data["pairedTransition"]?.GetValue<bool>() == true;
            bool transitionCooldownExempt = triggerEvent.TriggerType == RuleTypes.Idle;
            if (!pairedAudioSwitch && !transitionCooldownExempt &&
                _lastAccepted.TryGetValue(cooldownKey, out DateTimeOffset accepted) &&
                now - accepted < TimeSpan.FromSeconds(cooldown))
            {
                pending.Add(Task.FromResult(
                    _executionService.RecordSkipped(rule, triggerEvent, "cooldown")));
                continue;
            }

            if (!AcceptStateTransition(rule, triggerEvent))
            {
                continue;
            }
            _lastAccepted[cooldownKey] = now;
            _stateStore?.Update(rule.Id, state => state.LastFiredAtUtc = now.ToUniversalTime());
            pending.Add(_executionService.ExecuteAsync(rule.Clone(), triggerEvent, cancellationToken));
        }

        return await Task.WhenAll(pending).ConfigureAwait(false);
    }

    private bool Matches(Rule rule, TriggerEvent triggerEvent)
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
            case RuleTypes.ProcessStart:
            case RuleTypes.ProcessStop:
                return string.Equals(NormalizeProcessName(ReadString(parameters, "processName")),
                    NormalizeProcessName(ReadString(data, "processName")),
                    StringComparison.OrdinalIgnoreCase);
            case RuleTypes.Boot:
                return true;
            case RuleTypes.Idle:
                {
                    int threshold = IdleTriggerPolicy.ThresholdFor(rule);
                    double idleSeconds = ReadIdleSeconds(data,
                        ReadString(data, "phase") == "idle" ? threshold * 60d : 0d);
                    bool idle = idleSeconds >= TimeSpan.FromMinutes(threshold).TotalSeconds;
                    return ReadString(parameters, "mode") switch
                    {
                        "start" => idle,
                        "end" => !idle,
                        _ => false
                    };
                }
            case RuleTypes.SessionLock:
                return ReadString(parameters, "mode") switch
                {
                    "lock" => ReadString(data, "state") == "locked",
                    "unlock" => ReadString(data, "state") == "unlocked",
                    _ => false
                };
            case RuleTypes.AudioDevice:
                return ReadString(parameters, "mode") == ReadString(data, "transition");
            case RuleTypes.PowerSource:
                return ReadString(parameters, "mode") == ReadString(data, "source");
            case RuleTypes.FolderChange:
                {
                    string expectedPath = ReadString(parameters, "path");
                    string actualPath = ReadString(data, "path");
                    if (!string.Equals(Path.GetFullPath(expectedPath), Path.GetFullPath(actualPath),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                    string change = ReadString(data, "event");
                    return parameters["events"] is JsonArray events &&
                           events.Any(node => string.Equals(node?.ToString(), change,
                               StringComparison.OrdinalIgnoreCase));
                }
            default:
                return false;
        }
    }

    private bool AcceptStateTransition(Rule rule, TriggerEvent triggerEvent)
    {
        if (_stateStore is null)
        {
            return true;
        }
        TriggerRuntimeState state = _stateStore.Get(rule.Id);
        string value = triggerEvent.DeduplicationKey;
        switch (triggerEvent.TriggerType)
        {
            case RuleTypes.Time:
                if (string.Equals(state.LastTimeKey, value, StringComparison.Ordinal))
                {
                    return false;
                }
                _stateStore.Update(rule.Id, current => current.LastTimeKey = value);
                return true;
            case RuleTypes.Boot:
                if (string.Equals(state.LastBootId, value, StringComparison.Ordinal))
                {
                    return false;
                }
                _stateStore.Update(rule.Id, current => current.LastBootId = value);
                return true;
            case RuleTypes.Idle:
            case RuleTypes.SessionLock:
            case RuleTypes.PowerSource:
                return true;
            case RuleTypes.AudioDevice:
                {
                    string deviceId = triggerEvent.Data["deviceId"]?.ToString() ?? "";
                    bool same = string.Equals(state.LastAudioDeviceId, deviceId, StringComparison.Ordinal);
                    if (same && triggerEvent.Data["transition"]?.ToString() == "connect")
                    {
                        return false;
                    }
                    _stateStore.Update(rule.Id, current =>
                        current.LastAudioDeviceId = triggerEvent.Data["transition"]?.ToString() == "disconnect"
                            ? null
                            : deviceId);
                    return true;
                }
            default:
                return true;
        }
    }

    private bool AcceptEnvironmentTransition(TriggerEvent triggerEvent)
    {
        if (_stateStore is null)
        {
            return true;
        }
        bool accepted;
        switch (triggerEvent.TriggerType)
        {
            case RuleTypes.Idle:
                return true;
            case RuleTypes.SessionLock:
                {
                    string state = ReadString(triggerEvent.Data, "state");
                    if (!TriggerStateStore.IsKnownSessionLockState(state))
                    {
                        return false;
                    }
                    accepted = _stateStore.AdvanceSessionLockState(state);
                    if (accepted)
                    {
                        foreach (Rule rule in _rulesProvider().Where(rule =>
                                     rule.Trigger.Type == RuleTypes.SessionLock))
                        {
                            _stateStore.Update(rule.Id, current => current.LastLockState = state);
                        }
                    }
                    return accepted;
                }
            case RuleTypes.PowerSource:
                {
                    string source = ReadString(triggerEvent.Data, "source");
                    accepted = _stateStore.AdvancePowerSource(source);
                    if (accepted)
                    {
                        foreach (Rule rule in _rulesProvider().Where(rule =>
                                     rule.Trigger.Type == RuleTypes.PowerSource))
                        {
                            _stateStore.Update(rule.Id, state => state.LastPowerSource = source);
                        }
                    }
                    return accepted;
                }
            default:
                return true;
        }
    }

    private int IdleThreshold(TriggerEvent triggerEvent)
    {
        int fromEvent = ReadInt(triggerEvent.Data, "thresholdMinutes", 0);
        if (fromEvent > 0)
        {
            return fromEvent;
        }
        Rule? target = triggerEvent.TargetRuleId is null
            ? _rulesProvider().FirstOrDefault(rule => rule.Trigger.Type == RuleTypes.Idle)
            : _rulesProvider().FirstOrDefault(rule =>
                rule.Id.Equals(triggerEvent.TargetRuleId, StringComparison.OrdinalIgnoreCase));
        return target is null ? 10 : ReadInt(target.Trigger.Params, "thresholdMinutes", 10);
    }

    private HashSet<string> AdvanceIdleRuleStates(TriggerEvent triggerEvent)
    {
        HashSet<string> result = new(StringComparer.OrdinalIgnoreCase);
        List<Rule> idleRules = _rulesProvider()
            .Where(rule => rule.Trigger.Type == RuleTypes.Idle)
            .ToList();
        string requestedPhase = ReadString(triggerEvent.Data, "phase");
        foreach (IGrouping<int, Rule> group in idleRules.GroupBy(IdleTriggerPolicy.ThresholdFor))
        {
            double fallbackSeconds = requestedPhase == "idle" ? group.Key * 60d : 0d;
            double idleSeconds = ReadIdleSeconds(triggerEvent.Data, fallbackSeconds);
            string phase = idleSeconds >= group.Key * 60d ? "idle" : "active";
            if (_stateStore is null)
            {
                if (triggerEvent.Data["canonicalTransition"]?.GetValue<bool>() != false)
                {
                    foreach (Rule rule in group)
                    {
                        result.Add(rule.Id);
                    }
                }
                continue;
            }
            if (!_stateStore.AdvanceIdlePhase(group.Key, phase))
            {
                continue;
            }
            foreach (Rule rule in group)
            {
                result.Add(rule.Id);
                _stateStore.Update(rule.Id, state => state.IdlePhase = phase);
            }
        }
        return result;
    }

    private static int GetCooldown(Rule rule)
    {
        if (rule.Trigger.CooldownSeconds >= 0)
        {
            return rule.Trigger.CooldownSeconds;
        }
        return rule.Trigger.Type switch
        {
            RuleTypes.Usb => 30,
            RuleTypes.Wifi => 60,
            RuleTypes.App => 60,
            RuleTypes.Hotkey => 1,
            RuleTypes.Time or RuleTypes.Boot => 0,
            RuleTypes.FolderChange => 30,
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
            RuleTypes.ProcessStart or RuleTypes.ProcessStop => TimeSpan.FromMilliseconds(500),
            RuleTypes.FolderChange => TimeSpan.FromSeconds(5),
            _ => TimeSpan.FromMilliseconds(500)
        };
    }

    private static string NormalizeProcessName(string value)
    {
        string name = Path.GetFileName(value.Trim());
        return Path.GetExtension(name).Length == 0 ? name + ".exe" : name;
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

    private static int ReadInt(JsonObject obj, string key, int fallback)
    {
        try
        {
            return obj[key]?.GetValue<int>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return int.TryParse(obj[key]?.ToString(), out int parsed) ? parsed : fallback;
        }
    }

    private static double ReadIdleSeconds(JsonObject obj, double fallback)
    {
        JsonNode? node = obj["idleSeconds"];
        if (node is null)
        {
            return fallback;
        }
        try
        {
            return node.GetValue<double>();
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return double.TryParse(node.ToString(), out double parsed) ? parsed : fallback;
        }
    }
}
