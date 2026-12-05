using CustomTrigger.Models;

namespace CustomTrigger.Services;

public enum HistoryFilter
{
    All,
    Success,
    Failure,
    Waiting
}

public static class HistoryViewLogic
{
    public static bool Matches(RunRecord record, HistoryFilter filter) => filter switch
    {
        HistoryFilter.Success => record.Result == RunResults.Ok,
        HistoryFilter.Failure => record.Result is
            RunResults.Failed or RunResults.Partial or RunResults.Cancelled or RunResults.Stopped or
            RunResults.Interrupted,
        HistoryFilter.Waiting => record.Result is RunResults.Missed or RunResults.Skipped,
        _ => true
    };

    public static IReadOnlyList<RunRecord> Filter(IEnumerable<RunRecord> records,
        HistoryFilter filter, int? days, string? ruleId, DateTimeOffset now)
    {
        DateTimeOffset? threshold = days is int value
            ? now.AddDays(-value)
            : null;
        return records.Where(record =>
                Matches(record, filter) &&
                (ruleId is null || record.RuleId == ruleId) &&
                (threshold is null || record.Ts is null || record.Ts >= threshold))
            .OrderByDescending(record => record.Ts ?? DateTimeOffset.MinValue)
            .ToList();
    }

    public static long TotalDurationMs(RunRecord record) =>
        record.Steps.Sum(step => step.DurationMs);

    public static (string Label, string BrushKey, string TintKey) Status(RunRecord record) =>
        record.Result switch
        {
            RunResults.Ok => ("成功", "SuccessBrush", "SuccessTintBrush"),
            RunResults.Interrupted => ("已中斷", "DangerBrush", "DangerTintBrush"),
            RunResults.Failed or RunResults.Partial or RunResults.Cancelled or RunResults.Stopped =>
                ("失敗", "DangerBrush", "DangerTintBrush"),
            _ => ("等待中", "WarningBrush", "WarningTintBrush")
        };

    public static (int Today, int Success, int Failure) TodaySummary(
        IEnumerable<RunRecord> records, DateTimeOffset now)
    {
        List<RunRecord> today = records.Where(record =>
                record.Ts is not null &&
                record.Ts.Value.ToLocalTime().Date == now.ToLocalTime().Date)
            .ToList();
        return (today.Count, today.Count(record => record.Result == RunResults.Ok),
            today.Count(record => Matches(record, HistoryFilter.Failure)));
    }
}
