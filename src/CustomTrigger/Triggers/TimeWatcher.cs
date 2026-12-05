using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed class TimeWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly TriggerRouter _router;
    private readonly RuleExecutionService _executionService;
    private readonly RunLogStore _logStore;
    private readonly TriggerStateStore? _stateStore;
    private readonly ClockProvider _clock;
    private readonly System.Threading.Timer _timer;
    private readonly HashSet<string> _fired = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missed = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _tickGate = new(1, 1);
    private DateTimeOffset _lastTick = DateTimeOffset.MinValue;
    private bool _started;

    public TimeWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        RuleExecutionService executionService, RunLogStore logStore,
        TriggerStateStore? stateStore = null, ClockProvider? clock = null)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _executionService = executionService;
        _logStore = logStore;
        _stateStore = stateStore;
        _clock = clock ?? new ClockProvider(null);
        _timer = new Timer(_ => _ = TickAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _timer.Change(TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _tickGate.Dispose();
    }

    private async Task TickAsync()
    {
        if (!await _tickGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            DateTimeOffset now = _clock.Now;
            bool resumedFromSuspension = _lastTick != DateTimeOffset.MinValue &&
                                         now - _lastTick > TimeSpan.FromMinutes(2);
            _lastTick = now;
            DateOnly today = DateOnly.FromDateTime(now.LocalDateTime);

            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Enabled && rule.Trigger.Type == RuleTypes.Time))
            {
                if (rule.ExpiredAt is not null ||
                    !TryGetSchedule(rule, out string mode, out TimeOnly configured, out int[] weekdays,
                        out DateOnly? dateOnly) ||
                    !MatchesSchedule(today, mode, weekdays, dateOnly))
                {
                    continue;
                }

                string time = configured.ToString("HH:mm");
                DateTime target = today.ToDateTime(configured);
                if (now.LocalDateTime < target)
                {
                    continue;
                }

                string fireKey = $"{rule.Id}|{today:yyyy-MM-dd}|{time}";
                string stateKey = $"time:{today:yyyy-MM-dd}T{time}";
                if (_fired.Contains(fireKey) || _missed.Contains(fireKey))
                {
                    continue;
                }

                if (_stateStore?.Get(rule.Id).LastTimeKey == stateKey ||
                    _logStore.HasTimeRun(rule.Id, today, time))
                {
                    _fired.Add(fireKey);
                    continue;
                }

                if (now.LocalDateTime - target > TimeSpan.FromSeconds(15) || resumedFromSuspension)
                {
                    if (_fired.Contains(fireKey) || _missed.Contains(fireKey) ||
                        _logStore.HasMissed(rule.Id, today, time))
                    {
                        continue;
                    }
                    _missed.Add(fireKey);
                    _executionService.RecordMissed(rule, today, time, now);
                    _stateStore?.Update(rule.Id, state => state.LastTimeKey = stateKey);
                    continue;
                }

                if (!_fired.Add(fireKey))
                {
                    continue;
                }

                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Time,
                    Source = RuleTypes.Time,
                    DeduplicationKey = stateKey,
                    TargetRuleId = rule.Id,
                    Data = new JsonObject { ["time"] = time },
                    ScheduledAt = target.ToString("O"),
                    DiscoveredAt = now
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            _tickGate.Release();
        }
    }

    private static bool TryGetSchedule(Rule rule, out string mode, out TimeOnly time,
        out int[] weekdays, out DateOnly? dateOnly)
    {
        mode = GetString(rule.Trigger.Params, "mode");
        mode = mode.Length == 0 ? "daily" : mode;
        time = default;
        weekdays = [];
        dateOnly = null;
        string timeText = GetString(rule.Trigger.Params, "time");
        if (!TimeOnly.TryParseExact(timeText, "HH:mm", out time))
        {
            return false;
        }

        if (rule.Trigger.Params["weekdays"] is JsonArray array)
        {
            weekdays = array.Select(node => node?.GetValue<int>() ?? -1)
                .Where(day => day is >= 0 and <= 6)
                .ToArray();
        }
        string dateText = GetString(rule.Trigger.Params, "date");
        if (DateOnly.TryParseExact(dateText, "yyyy-MM-dd", out DateOnly parsedDate))
        {
            dateOnly = parsedDate;
        }
        return true;
    }

    private static bool MatchesSchedule(DateOnly date, string mode, int[] weekdays,
        DateOnly? dateOnly)
    {
        return mode switch
        {
            "daily" => weekdays.Length == 0 || weekdays.Contains((int)date.DayOfWeek),
            "weekly" => weekdays.Length == 1 && weekdays[0] == (int)date.DayOfWeek,
            "once" => dateOnly == date,
            _ => false
        };
    }

    private static string GetString(JsonObject parameters, string key)
    {
        try
        {
            return parameters[key]?.GetValue<string>() ?? "";
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return "";
        }
    }
}
