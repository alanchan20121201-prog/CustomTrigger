using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed class TimeWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly TriggerRouter _router;
    private readonly RuleExecutionService _executionService;
    private readonly RunLogStore _logStore;
    private readonly System.Threading.Timer _timer;
    private readonly HashSet<string> _fired = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _missed = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _tickGate = new(1, 1);
    private DateTimeOffset _lastTick = DateTimeOffset.MinValue;
    private bool _started;

    public TimeWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        RuleExecutionService executionService, RunLogStore logStore)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _executionService = executionService;
        _logStore = logStore;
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
            DateTimeOffset now = DateTimeOffset.Now;
            bool resumedFromSuspension = _lastTick != DateTimeOffset.MinValue &&
                                         now - _lastTick > TimeSpan.FromMinutes(2);
            _lastTick = now;
            DateOnly today = DateOnly.FromDateTime(now.LocalDateTime);

            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Enabled && rule.Trigger.Type == RuleTypes.Time))
            {
                if (!TryGetSchedule(rule, out TimeOnly configured, out int[] weekdays, out DateOnly? dateOnly) ||
                    (dateOnly.HasValue && dateOnly.Value != today) ||
                    !MatchesWeekday(today, weekdays))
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
                if (_fired.Contains(fireKey) || _missed.Contains(fireKey))
                {
                    continue;
                }

                if (_logStore.HasTimeRun(rule.Id, today, time))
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
                    DeduplicationKey = fireKey,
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

    private static bool TryGetSchedule(Rule rule, out TimeOnly time, out int[] weekdays, out DateOnly? dateOnly)
    {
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

    private static bool MatchesWeekday(DateOnly date, int[] weekdays)
    {
        return weekdays.Length == 0 || weekdays.Contains((int)date.DayOfWeek);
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
