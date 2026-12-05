using System.Collections.Concurrent;
using System.Diagnostics;
using CustomTrigger.Actions;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Execution;

public sealed record RuleExecutedEventArgs(string RuleId, DateTimeOffset At, string Result, RunRecord Record);

public sealed class RuleExecutionService
{
    private readonly IStepActionRunner _actionRunner;
    private readonly IConfirmationService _confirmationService;
    private readonly RunLogStore _logStore;
    private readonly SettingsModel _settings;
    private readonly SemaphoreSlim _globalActionGate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private long _runSequence;

    public RuleExecutionService(IStepActionRunner actionRunner, IConfirmationService confirmationService,
        RunLogStore logStore, SettingsModel settings)
    {
        _actionRunner = actionRunner;
        _confirmationService = confirmationService;
        _logStore = logStore;
        _settings = settings;
    }

    public TimeSpan StepTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan StepInterval { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan ConfirmationTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public event EventHandler<RuleExecutedEventArgs>? RuleExecuted;

    public bool IsRuleBusy(string ruleId) => _inFlight.ContainsKey(ruleId);

    public async Task<RunRecord> ExecuteAsync(Rule rule, TriggerEvent triggerEvent,
        CancellationToken cancellationToken = default)
    {
        if (!_inFlight.TryAdd(rule.Id, 0))
        {
            RunRecord busy = CreateSkippedRecord(rule, triggerEvent, "busy");
            TryAppend(busy);
            Publish(rule, busy);
            return busy;
        }

        bool gateAcquired = false;
        try
        {
            await _globalActionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;
            return await ExecuteCoreAsync(rule, triggerEvent, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (gateAcquired)
            {
                _globalActionGate.Release();
            }
            _inFlight.TryRemove(rule.Id, out _);
        }
    }

    public Task<RunRecord> ExecuteManualAsync(Rule rule, CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(rule.Clone(),
            new TriggerEvent { TriggerType = rule.Trigger.Type, Source = "manual", DeduplicationKey = "manual" },
            cancellationToken);
    }

    public RunRecord RecordSkipped(Rule rule, TriggerEvent triggerEvent, string reason)
    {
        RunRecord record = CreateSkippedRecord(rule, triggerEvent, reason);
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    public RunRecord RecordMissed(Rule rule, DateOnly date, string configuredTime,
        DateTimeOffset discoveredAt)
    {
        RunRecord record = new()
        {
            Ts = _settings.LogTimestamp ? discoveredAt : null,
            RunId = NewRunId(discoveredAt),
            RuleId = rule.Id,
            RuleName = rule.Name,
            Trigger = RuleTypes.Time,
            Source = RuleTypes.Time,
            Result = RunResults.Missed,
            Late = true,
            SkippedReason = "missed",
            ScheduledAt = $"{date:yyyy-MM-dd}T{configuredTime}:00{discoveredAt:zzz}",
            DiscoveredAt = discoveredAt.ToString("O"),
            TotalSteps = rule.Steps.Count
        };
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private async Task<RunRecord> ExecuteCoreAsync(Rule rule, TriggerEvent triggerEvent,
        CancellationToken cancellationToken)
    {
        RuleValidator.MoveLockStepLast(rule);
        DateTimeOffset startedAt = DateTimeOffset.Now;
        RunRecord record = new()
        {
            Ts = _settings.LogTimestamp ? startedAt : null,
            RunId = NewRunId(startedAt),
            RuleId = rule.Id,
            RuleName = rule.Name,
            Trigger = triggerEvent.TriggerType,
            Source = triggerEvent.IsSkipped ? triggerEvent.SkipReason ?? "skipped" : triggerEvent.Source,
            Result = RunResults.Failed,
            TotalSteps = rule.Steps.Count,
            Late = triggerEvent.Late,
            ScheduledAt = triggerEvent.ScheduledAt,
            DiscoveredAt = triggerEvent.DiscoveredAt?.ToString("O"),
            SkippedReason = triggerEvent.SkipReason
        };

        if (triggerEvent.IsSkipped)
        {
            record.Result = RunResults.Skipped;
            TryAppend(record);
            Publish(rule, record);
            return record;
        }

        if (rule.Steps.Count is < 1 or > 5)
        {
            record.Result = RunResults.Failed;
            record.SkippedReason = "invalid_step_count";
            TryAppend(record);
            Publish(rule, record);
            return record;
        }

        bool hasFailure = false;
        bool hasSuccess = false;
        bool hasSkipped = false;
        int completedSteps = 0;

        for (int index = 0; index < rule.Steps.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StepDefinition step = rule.Steps[index];
            StepRunRecord stepRecord = new()
            {
                Id = step.Id,
                Type = step.Type,
                Summary = PrivacyMasker.BuildStepSummary(step)
            };

            if (NeedsConfirmation(step, out string confirmationMessage))
            {
                bool confirmed;
                try
                {
                    confirmed = await _confirmationService.ConfirmAsync(rule.Name, confirmationMessage,
                        ConfirmationTimeout, cancellationToken).WaitAsync(ConfirmationTimeout, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    confirmed = false;
                }

                if (!confirmed)
                {
                    stepRecord.Result = StepResults.Skipped;
                    stepRecord.ErrorCode = "confirm_timeout";
                    stepRecord.Error = "使用者未在 10 秒內確認，已取消。";
                    record.Steps.Add(stepRecord);
                    hasSkipped = true;
                    break;
                }
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            using CancellationTokenSource stepCancellation =
                CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            stepCancellation.CancelAfter(StepTimeout);
            Task<ActionExecutionResult> actionTask =
                _actionRunner.ExecuteAsync(step, stepCancellation.Token);
            try
            {
                ActionExecutionResult actionResult = await actionTask.WaitAsync(StepTimeout, cancellationToken)
                    .ConfigureAwait(false);
                stopwatch.Stop();
                stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
                stepRecord.Result = actionResult.Result;
                stepRecord.ErrorCode = actionResult.ErrorCode;
                stepRecord.Error = actionResult.Error;
            }
            catch (TimeoutException)
            {
                stepCancellation.Cancel();
                stopwatch.Stop();
                stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
                stepRecord.Result = StepResults.Failed;
                stepRecord.ErrorCode = "timeout";
                stepRecord.Error = "步驟超過 15 秒上限。";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                stopwatch.Stop();
                stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
                stepRecord.Result = StepResults.Failed;
                stepRecord.ErrorCode = "timeout";
                stepRecord.Error = "步驟超過 15 秒上限。";
                _ = actionTask.ContinueWith(task => _ = task.Exception,
                    CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            }
            catch (Exception exception)
            {
                stopwatch.Stop();
                stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
                stepRecord.Result = StepResults.Failed;
                stepRecord.ErrorCode = "action_exception";
                stepRecord.Error = exception.GetType().Name;
            }

            record.Steps.Add(stepRecord);
            if (stepRecord.Result == StepResults.Ok)
            {
                hasSuccess = true;
                completedSteps++;
            }
            else if (stepRecord.Result == StepResults.Skipped)
            {
                hasSkipped = true;
                break;
            }
            else
            {
                hasFailure = true;
                if (step.OnError != OnErrorPolicies.Continue)
                {
                    break;
                }
            }

            if (index < rule.Steps.Count - 1 && StepInterval > TimeSpan.Zero)
            {
                await Task.Delay(StepInterval, cancellationToken).ConfigureAwait(false);
            }
        }

        record.CompletedSteps = completedSteps;
        record.Result = DetermineOverallResult(hasSuccess, hasFailure, hasSkipped);
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private bool NeedsConfirmation(StepDefinition step, out string message)
    {
        bool needsConfirmation = step.Type switch
        {
            RuleTypes.LockScreen => step.Confirm ?? _settings.ConfirmLock,
            RuleTypes.Mute => step.Confirm ?? _settings.ConfirmMute,
            _ => step.Confirm ?? false
        };
        message = step.Type == RuleTypes.LockScreen
            ? "這條捷徑現在要鎖屏，繼續嗎？"
            : "這條捷徑現在要將系統輸出靜音，繼續嗎？";
        return needsConfirmation;
    }

    private static string DetermineOverallResult(bool hasSuccess, bool hasFailure, bool hasSkipped)
    {
        if (hasFailure)
        {
            return hasSuccess ? RunResults.Partial : RunResults.Failed;
        }
        if (hasSkipped)
        {
            return hasSuccess ? RunResults.Partial : RunResults.Skipped;
        }
        return RunResults.Ok;
    }

    private RunRecord CreateSkippedRecord(Rule rule, TriggerEvent triggerEvent, string reason)
    {
        DateTimeOffset now = DateTimeOffset.Now;
        return new RunRecord
        {
            Ts = _settings.LogTimestamp ? now : null,
            RunId = NewRunId(now),
            RuleId = rule.Id,
            RuleName = rule.Name,
            Trigger = triggerEvent.TriggerType,
            Source = triggerEvent.Source,
            Result = RunResults.Skipped,
            SkippedReason = reason,
            TotalSteps = rule.Steps.Count,
            Late = triggerEvent.Late,
            ScheduledAt = triggerEvent.ScheduledAt,
            DiscoveredAt = triggerEvent.DiscoveredAt?.ToString("O")
        };
    }

    private string NewRunId(DateTimeOffset at) =>
        $"run_{at:yyyyMMdd_HHmmss}_{Interlocked.Increment(ref _runSequence):000}";

    private void TryAppend(RunRecord record)
    {
        try
        {
            _logStore.Append(record);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The in-memory result remains available to the UI even if the disk is unavailable.
        }
    }

    private void Publish(Rule rule, RunRecord record)
    {
        RuleExecuted?.Invoke(this, new RuleExecutedEventArgs(rule.Id, DateTimeOffset.Now, record.Result, record));
    }
}
