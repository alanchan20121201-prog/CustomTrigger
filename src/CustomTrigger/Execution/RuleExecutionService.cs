using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CustomTrigger.Actions;
using CustomTrigger.Data;
using CustomTrigger.Editing;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Execution;

public sealed record RuleExecutedEventArgs(string RuleId, DateTimeOffset At, string Result, RunRecord Record);

public sealed record RuleStartedEventArgs(string RunId, string RuleId, string RuleName,
    string TriggerType, string Source, DateTimeOffset StartedAt);

public sealed record ActiveRunInfo(string RunId, string RuleId, string RuleName,
    string TriggerType, string Source, DateTimeOffset StartedAt);

public sealed class RuleExecutionService
{
    private readonly IStepActionRunner _actionRunner;
    private readonly IConfirmationService _confirmationService;
    private readonly IUserPromptService _promptService;
    private readonly RunLogStore _logStore;
    private readonly SettingsModel _settings;
    private readonly IEnvironmentConditions _environment;
    private readonly AppPaths? _paths;
    private readonly FifoAsyncLock _globalActionGate = new();
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _runCancellations =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _activeRunByRule =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, ActiveRunInfo> _activeRuns =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _runGate;
    private readonly RunCheckpointStore? _checkpointStore;
    private readonly Func<DateTimeOffset> _now;
    private readonly bool _legacySerialization;
    private int _queuedRuns;
    private int _waitingRuns;
    private long _runSequence;

    public RuleExecutionService(IStepActionRunner actionRunner,
        IConfirmationService confirmationService, RunLogStore logStore, SettingsModel settings,
        IUserPromptService? promptService = null, AppPaths? paths = null,
        Func<DateTimeOffset>? nowProvider = null,
        IEnvironmentConditions? environment = null)
    {
        _actionRunner = actionRunner;
        _confirmationService = confirmationService;
        _logStore = logStore;
        _settings = settings;
        _environment = environment ?? new DefaultEnvironmentConditions();
        _paths = paths;
        _promptService = promptService ?? new AllowUserPromptService();
        _checkpointStore = paths is null ? null : new RunCheckpointStore(paths);
        _legacySerialization = paths is null;
        _now = nowProvider ?? (() => DateTimeOffset.Now);
        int parallel = Math.Clamp(settings.MaxParallelRunning, 1, 5);
        _runGate = new SemaphoreSlim(parallel, parallel);
    }

    public TimeSpan StepTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan StepInterval { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan ConfirmationTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan DialogTimeout { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan MenuTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public event EventHandler<RuleExecutedEventArgs>? RuleExecuted;
    public event EventHandler<RuleStartedEventArgs>? RuleStarted;

    public bool IsRuleBusy(string ruleId) => _inFlight.ContainsKey(ruleId);

    public bool CancelRun(string runId)
    {
        if (!_runCancellations.TryGetValue(runId, out CancellationTokenSource? cancellation))
        {
            return false;
        }
        cancellation.Cancel();
        return true;
    }

    public string? ActiveRunId(string ruleId) =>
        _activeRunByRule.TryGetValue(ruleId, out string? runId) ? runId : null;

    public IReadOnlyList<ActiveRunInfo> ActiveRunsSnapshot() =>
        _activeRuns.Values.OrderByDescending(run => run.StartedAt).ToList();

    public int WaitingRunCount => Volatile.Read(ref _waitingRuns);

    public int CancelAllRuns()
    {
        int cancelled = 0;
        foreach (string runId in _runCancellations.Keys)
        {
            if (CancelRun(runId))
            {
                cancelled++;
            }
        }
        return cancelled;
    }

    public async Task<RunRecord> ExecuteAsync(Rule rule, TriggerEvent triggerEvent,
        CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _waitingRuns) >= _settings.MaxParallelWaiting)
        {
            RunRecord waitingCap = CreateSkippedRecord(rule, triggerEvent, "busy");
            TryAppend(waitingCap);
            Publish(rule, waitingCap);
            return waitingCap;
        }
        if (!_inFlight.TryAdd(rule.Id, 0))
        {
            RunRecord busy = CreateSkippedRecord(rule, triggerEvent, "busy");
            TryAppend(busy);
            Publish(rule, busy);
            return busy;
        }

        if (Interlocked.Increment(ref _queuedRuns) > _runGate.CurrentCount + _settings.QueueLimit)
        {
            Interlocked.Decrement(ref _queuedRuns);
            RunRecord saturated = CreateSkippedRecord(rule, triggerEvent, "busy");
            TryAppend(saturated);
            Publish(rule, saturated);
            _inFlight.TryRemove(rule.Id, out _);
            return saturated;
        }

        bool gateAcquired = false;
        bool dequeued = false;
        bool legacyGateAcquired = false;
        RunLease? runLease = null;
        string runId = NewRunId(_now());
        ActiveRunInfo activeRun = new(runId, rule.Id, rule.Name, triggerEvent.TriggerType,
            triggerEvent.Source, _now());
        using CancellationTokenSource runCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            _activeRunByRule[rule.Id] = runId;
            _runCancellations[runId] = runCancellation;
            _activeRuns[runId] = activeRun;
            PublishStarted(activeRun);
            await _runGate.WaitAsync(runCancellation.Token).ConfigureAwait(false);
            gateAcquired = true;
            runLease = new RunLease(_runGate);
            Interlocked.Decrement(ref _queuedRuns);
            dequeued = true;
            if (_legacySerialization)
            {
                await _globalActionGate.WaitAsync(runCancellation.Token).ConfigureAwait(false);
                legacyGateAcquired = true;
            }
            return await ExecuteCoreAsync(rule, triggerEvent, runCancellation.Token, runId, runLease)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (runCancellation.IsCancellationRequested)
        {
            RunRecord cancelled = CreateCancelledRecord(rule, triggerEvent, "cancelled", runId);
            TryAppend(cancelled);
            Publish(rule, cancelled);
            return cancelled;
        }
        finally
        {
            if (gateAcquired)
            {
                runLease?.Release();
            }
            if (!dequeued && _queuedRuns > 0)
            {
                Interlocked.Decrement(ref _queuedRuns);
            }
            if (runId.Length > 0)
            {
                _activeRunByRule.TryRemove(rule.Id, out _);
                _runCancellations.TryRemove(runId, out _);
                _activeRuns.TryRemove(runId, out _);
                _checkpointStore?.Delete(runId);
            }
            if (legacyGateAcquired)
            {
                _globalActionGate.Release();
            }
            _inFlight.TryRemove(rule.Id, out _);
        }
    }

    public Task<RunRecord> ExecuteManualAsync(Rule rule, CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(rule.Clone(),
            new TriggerEvent
            {
                TriggerType = rule.Trigger.Type,
                Source = "manual",
                DeduplicationKey = "manual"
            }, cancellationToken);
    }

    public async Task<RunRecord> ResumeFromCheckpointAsync(Rule rule, RunCheckpoint checkpoint,
        CancellationToken cancellationToken = default)
    {
        if (_checkpointStore is null || !_inFlight.TryAdd(rule.Id, 0))
        {
            return RecordInterrupted(checkpoint, "busy");
        }

        using CancellationTokenSource runCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _runCancellations[checkpoint.RunId] = runCancellation;
        _activeRunByRule[rule.Id] = checkpoint.RunId;
        ActiveRunInfo activeRun = new(checkpoint.RunId, rule.Id, rule.Name,
            checkpoint.TriggerType, checkpoint.Source, checkpoint.StartedAt);
        _activeRuns[checkpoint.RunId] = activeRun;
        PublishStarted(activeRun);
        RunLease? runLease = null;
        bool countedWaiting = false;
        try
        {
            DateTimeOffset now = _now();
            DateTimeOffset? due = checkpoint.DueAtUtc?.ToLocalTime();
            if (due > now)
            {
                if (Volatile.Read(ref _waitingRuns) >= _settings.MaxParallelWaiting)
                {
                    return RecordInterrupted(checkpoint, "busy");
                }
                Interlocked.Increment(ref _waitingRuns);
                countedWaiting = true;
                try
                {
                    await Task.Delay(due.Value - now, runCancellation.Token).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref _waitingRuns);
                    countedWaiting = false;
                }
            }
            await _runGate.WaitAsync(runCancellation.Token).ConfigureAwait(false);
            runLease = new RunLease(_runGate);

            RunRecord record = new()
            {
                Ts = now,
                RunId = checkpoint.RunId,
                RuleId = rule.Id,
                RuleName = rule.Name,
                Trigger = checkpoint.TriggerType,
                Source = string.IsNullOrWhiteSpace(checkpoint.Source) ? "resume" : checkpoint.Source,
                Result = RunResults.Failed,
                TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
                Late = checkpoint.Late || (due is DateTimeOffset dueValue && dueValue < _now()),
                ScheduledAt = checkpoint.ScheduledAt,
                DiscoveredAt = checkpoint.DiscoveredAt?.ToString("O"),
                ResumeCount = checkpoint.ResumeCount + 1,
                Steps = checkpoint.CompletedSteps.Select(step => new StepRunRecord
                {
                    Id = step.Id,
                    Type = step.Type,
                    Result = step.Result,
                    DurationMs = step.DurationMs,
                    Summary = step.Summary,
                    Output = step.Output,
                    ErrorCode = step.ErrorCode,
                    Error = step.Error,
                    Iteration = step.Iteration,
                    CurrentIndex = step.CurrentIndex,
                    CurrentItem = step.CurrentItem
                }).ToList()
            };
            record.CompletedSteps = record.Steps.Count(step => step.Result == StepResults.Ok);
            if (checkpoint.Stack.Count == 0)
            {
                checkpoint.Stack = [new CheckpointFrame
                {
                    SequenceKind = "root",
                    Index = -1,
                    Remaining = rule.Blocks.Count
                }];
            }
            ExecutionContext context = new()
            {
                Lease = runLease,
                TriggerOutputs = (JsonObject?)checkpoint.TriggerOutputs?.DeepClone() ?? new JsonObject(),
                TriggerPrefix = TriggerOutputCatalog.PrefixFor(rule.Trigger.Type),
                CheckpointFrames = checkpoint.Stack.Select(CloneFrame).ToList(),
                Counters = new ExecutionContextCounters(checkpoint.ExecutedBlocks)
            };
            checkpoint.State = "running";
            _checkpointStore.Save(checkpoint);
            SequenceOutcome outcome = await ResumeContinuationAsync(rule, record, context,
                runCancellation.Token).ConfigureAwait(false);
            record.ExecutedBlocks = context.ExecutedBlocks;
            FinalizeRecord(record, outcome);
            record.FinishedAt = _now();
            TryAppend(record);
            Publish(rule, record);
            return record;
        }
        catch (OperationCanceledException)
        {
            RunRecord cancelled = new()
            {
                Ts = _now(),
                RunId = checkpoint.RunId,
                RuleId = rule.Id,
                RuleName = rule.Name,
                Trigger = checkpoint.TriggerType,
                Source = checkpoint.Source,
                Result = RunResults.Cancelled,
                SkippedReason = "cancelled",
                ResumeCount = checkpoint.ResumeCount,
                TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
                FinishedAt = _now()
            };
            TryAppend(cancelled);
            Publish(rule, cancelled);
            return cancelled;
        }
        finally
        {
            runLease?.Release();
            _runCancellations.TryRemove(checkpoint.RunId, out _);
            _activeRunByRule.TryRemove(rule.Id, out _);
            _activeRuns.TryRemove(checkpoint.RunId, out _);
            if (countedWaiting)
            {
                Interlocked.Decrement(ref _waitingRuns);
            }
            _checkpointStore.Delete(checkpoint.RunId);
            _inFlight.TryRemove(rule.Id, out _);
        }
    }

    public RunRecord RecordInterrupted(RunCheckpoint checkpoint, string reason)
    {
        RunRecord record = new()
        {
            Ts = _now(),
            RunId = checkpoint.RunId,
            RuleId = checkpoint.RuleId,
            RuleName = checkpoint.RuleName,
            Trigger = checkpoint.TriggerType,
            Source = checkpoint.Source,
            Result = RunResults.Interrupted,
            SkippedReason = reason,
            Late = checkpoint.Late,
            ResumeCount = checkpoint.ResumeCount,
            ScheduledAt = checkpoint.ScheduledAt,
            DiscoveredAt = checkpoint.DiscoveredAt?.ToString("O")
            ,
            FinishedAt = _now()
        };
        TryAppend(record);
        Rule placeholder = new()
        {
            Id = checkpoint.RuleId,
            Name = checkpoint.RuleName,
            Trigger = new TriggerDefinition { Type = checkpoint.TriggerType }
        };
        Publish(placeholder, record);
        _checkpointStore?.Delete(checkpoint.RunId);
        return record;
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
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
            FinishedAt = discoveredAt
        };
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private async Task<RunRecord> ExecuteCoreAsync(Rule rule, TriggerEvent triggerEvent,
        CancellationToken cancellationToken, string runId, RunLease runLease)
    {
        DateTimeOffset startedAt = _now();
        RunRecord record = new()
        {
            Ts = _settings.LogTimestamp ? startedAt : null,
            RunId = runId,
            RuleId = rule.Id,
            RuleName = rule.Name,
            Trigger = triggerEvent.TriggerType,
            Source = triggerEvent.IsSkipped ? triggerEvent.SkipReason ?? "skipped" : triggerEvent.Source,
            Result = RunResults.Failed,
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
            Late = triggerEvent.Late,
            ScheduledAt = triggerEvent.ScheduledAt,
            DiscoveredAt = triggerEvent.DiscoveredAt?.ToString("O"),
            SkippedReason = triggerEvent.SkipReason
        };

        if (triggerEvent.IsSkipped)
        {
            record.Result = RunResults.Skipped;
            record.FinishedAt = _now();
            TryAppend(record);
            Publish(rule, record);
            return record;
        }

        ValidationResult validation = RuleValidator.Validate(rule,
            allowScripts: _settings.AllowScripts);
        if (!validation.IsValid)
        {
            record.Result = RunResults.Failed;
            record.FinishedAt = _now();
            record.SkippedReason = string.Join("；", validation.Errors);
            record.Steps.Add(new StepRunRecord
            {
                Id = "validation",
                Type = "validation",
                Result = StepResults.Failed,
                ErrorCode = "invalid_rule",
                Error = record.SkippedReason
            });
            TryAppend(record);
            Publish(rule, record);
            return record;
        }

        ExecutionContext context = new()
        {
            Lease = runLease,
            Clock = _now,
            TriggerOutputs = TriggerOutputSnapshot.Capture(triggerEvent, rule),
            TriggerPrefix = TriggerOutputCatalog.PrefixFor(rule.Trigger.Type),
            Counters = new ExecutionContextCounters(),
            CheckpointFrames =
            [
                new CheckpointFrame
                {
                    SequenceKind = "root",
                    Remaining = rule.Blocks.Count
                }
            ]
        };
        SequenceOutcome outcome = await ExecuteSequenceAsync(rule, rule.Blocks, record, context,
            cancellationToken, startIndex: 0, frame: context.CheckpointFrames[0]).ConfigureAwait(false);
        record.ExecutedBlocks = context.ExecutedBlocks;
        record.CompletedSteps = record.Steps.Count(step => step.Result == StepResults.Ok);
        record.Result = outcome.Kind switch
        {
            OutcomeKind.Stopped => RunResults.Stopped,
            OutcomeKind.Cancelled => RunResults.Cancelled,
            OutcomeKind.Failed => record.CompletedSteps > 0 ? RunResults.Partial : RunResults.Failed,
            _ when record.Steps.Count > 0 &&
                   record.Steps.All(step => step.Result == StepResults.Skipped) => RunResults.Skipped,
            _ => RunResults.Ok
        };
        if (outcome.Kind == OutcomeKind.Cancelled)
        {
            record.SkippedReason = outcome.Reason;
        }
        record.FinishedAt = _now();
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private async Task<SequenceOutcome> ExecuteSequenceAsync(Rule rule,
        IReadOnlyList<StepDefinition> blocks, RunRecord record, ExecutionContext context,
        CancellationToken cancellationToken, int startIndex = 0, CheckpointFrame? frame = null)
    {
        bool ownsFrame = frame is not null &&
                         !context.CheckpointFrames.Contains(frame);
        if (ownsFrame)
        {
            context.CheckpointFrames.Add(frame!);
        }
        try
        {
        for (int index = startIndex; index < blocks.Count; index++)
        {
            if (frame is not null)
            {
                frame.Index = index;
                frame.Remaining = Math.Max(0, blocks.Count - index - 1);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (_now() - record.Ts is { } elapsed &&
                elapsed > TimeSpan.FromMinutes(_settings.RunLimitMinutes))
            {
                record.SkippedReason = "run_limit";
                return SequenceOutcome.Stopped;
            }
            if (context.ExecutedBlocks >= _settings.BlockLimit)
            {
                record.SkippedReason = "block_limit";
                record.ExecutedBlocks = context.ExecutedBlocks;
                return SequenceOutcome.Stopped;
            }
            context.IncrementExecutedBlock();
            StepDefinition block = blocks[index];
            if (!RuleTypes.StepTypes.Contains(block.Type))
            {
                record.Steps.Add(FailedRecord(block, "unknown_block",
                    $"含新版或不支援的積木：{block.Type}"));
                return SequenceOutcome.Failed;
            }

            SequenceOutcome outcome = block.Type switch
            {
                RuleTypes.Wait => await WaitAsync(rule, block, index, blocks.Count, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.Repeat => await ExecuteRepeatAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.ForEach => await ExecuteForEachAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.If => await ExecuteIfAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.Menu => await ExecuteMenuAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.Stop => AddAndReturn(block, record, StepResults.Stopped,
                    summary: "已停止捷徑", outcome: SequenceOutcome.Stopped),
                RuleTypes.Skip => AddAndReturn(block, record, StepResults.Skipped,
                    summary: "跳過本輪剩餘積木", outcome: SequenceOutcome.SkipIteration,
                    errorCode: "skip_iteration"),
                RuleTypes.SetVar or RuleTypes.Text or RuleTypes.Number or RuleTypes.List or
                    RuleTypes.Dictionary or RuleTypes.GetItem or RuleTypes.Count or
                    RuleTypes.GetKey or RuleTypes.ParseJson or RuleTypes.RegexBlock or
                    RuleTypes.StringOp => ExecuteDataBlock(block, record, context),
                RuleTypes.Script => await ExecuteScriptAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                RuleTypes.Dialog => await ExecuteDialogAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false),
                _ => await ExecuteActionBlockAsync(rule, block, record, context,
                    cancellationToken).ConfigureAwait(false)
            };

            if (outcome.Kind == OutcomeKind.Stopped || outcome.Kind == OutcomeKind.Cancelled)
            {
                return outcome;
            }
            if (outcome.Kind == OutcomeKind.SkipIteration)
            {
                return outcome;
            }
            if (outcome.Kind == OutcomeKind.Failed)
            {
                if (block.OnError != OnErrorPolicies.Continue)
                {
                    return outcome;
                }
                context.HasFailure = true;
            }
            record.CompletedSteps = record.Steps.Count(step => step.Result == StepResults.Ok);
            SaveCheckpoint(rule, record, context, "running", null, dueAtUtc: null);
            if (index < blocks.Count - 1 && StepInterval > TimeSpan.Zero)
            {
                await Task.Delay(StepInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        return context.HasFailure ? SequenceOutcome.Failed : SequenceOutcome.Success;
        }
        finally
        {
            if (ownsFrame && frame is not null)
            {
                context.CheckpointFrames.Remove(frame);
            }
        }
    }

    private async Task<SequenceOutcome> ExecuteActionBlockAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        StepDefinition source = block;
        try
        {
            block = ResolveBlockForExecution(block, context);
        }
        catch (CtValueException exception)
        {
            StepRunRecord invalid = FailedRecord(source, exception.Code, exception.Message);
            CopyIterationContext(invalid, context);
            record.Steps.Add(invalid);
            context.HasFailure = true;
            return SequenceOutcome.Failed;
        }
        SaveCheckpoint(rule, record, context, "inAction", block.Id, dueAtUtc: null);
        bool serialize = !_legacySerialization && IsMutexAction(block);
        if (serialize)
        {
            await _globalActionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        try
        {
        if (NeedsConfirmation(block))
        {
            bool confirmed;
            try
            {
                confirmed = await _confirmationService.ConfirmAsync(rule.Name,
                        ConfirmationMessage(block), ConfirmationTimeout, cancellationToken)
                    .WaitAsync(ConfirmationTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                confirmed = false;
            }

            if (!confirmed)
            {
                StepRunRecord skipped = new()
                {
                    Id = block.Id,
                    Type = block.Type,
                    Result = StepResults.Skipped,
                    ErrorCode = "confirm_timeout",
                    Error = "使用者未在 10 秒內確認，已取消。",
                    Summary = PrivacyMasker.BuildStepSummary(block)
                };
                CopyIterationContext(skipped, context);
                record.Steps.Add(skipped);
                return RuleTypes.TerminalActionTypes.Contains(block.Type)
                    ? SequenceOutcome.Cancelled
                    : SequenceOutcome.Success;
            }
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        TimeSpan timeout = block.Type == RuleTypes.FileOp ? TimeSpan.FromMinutes(5) : StepTimeout;
        using CancellationTokenSource actionCancellation =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<ActionExecutionResult> actionTask =
            _actionRunner.ExecuteAsync(block, actionCancellation.Token);
        StepRunRecord stepRecord = new()
        {
            Id = block.Id,
            Type = block.Type,
            Summary = PrivacyMasker.BuildStepSummary(block)
        };
        try
        {
            ActionExecutionResult result = await actionTask.WaitAsync(timeout, cancellationToken)
                .ConfigureAwait(false);
            stopwatch.Stop();
            stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
            stepRecord.Result = result.Result;
            stepRecord.ErrorCode = result.ErrorCode;
            stepRecord.Error = result.Error;
            stepRecord.Output = result.Output;
            stepRecord.Summary = result.Summary ?? stepRecord.Summary;
            context.LastOutput = result.Output;
            if (result.Output is not null)
            {
                context.LastValue = CtValue.OfText(result.Output);
            }
        }
        catch (TimeoutException)
        {
            actionCancellation.Cancel();
            stopwatch.Stop();
            stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
            stepRecord.Result = StepResults.Failed;
            stepRecord.ErrorCode = "timeout";
            stepRecord.Error = "動作超過逾時上限。";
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
            stepRecord.Error = "動作超過逾時上限。";
            _ = actionTask.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            stepRecord.DurationMs = stopwatch.ElapsedMilliseconds;
            stepRecord.Result = StepResults.Failed;
            stepRecord.ErrorCode = "action_exception";
            stepRecord.Error = exception.GetType().Name;
        }
        CopyIterationContext(stepRecord, context);
        record.Steps.Add(stepRecord);
        if (stepRecord.Result == StepResults.Failed)
        {
            context.HasFailure = true;
            return SequenceOutcome.Failed;
        }
        return SequenceOutcome.Success;
        }
        finally
        {
            if (serialize)
            {
                _globalActionGate.Release();
            }
        }
    }

    private SequenceOutcome ExecuteDataBlock(StepDefinition block, RunRecord record,
        ExecutionContext context)
    {
        StepRunRecord step = new()
        {
            Id = block.Id,
            Type = block.Type
        };
        try
        {
            DataBlockResult result = DataBlockEvaluator.Evaluate(block, context.Values,
                _environment);
            step.Result = StepResults.Ok;
            step.Summary = result.Summary;
            if (result.ProducesOutput)
            {
                string text = result.Value.ToText();
                context.LastValue = result.Value;
                context.LastOutput = text;
                step.Output = Truncate(text, 10_000);
            }
        }
        catch (CtValueException exception)
        {
            step.Result = StepResults.Failed;
            step.ErrorCode = exception.Code;
            step.Error = exception.Message;
            context.HasFailure = true;
        }
        CopyIterationContext(step, context);
        record.Steps.Add(step);
        return step.Result == StepResults.Failed
            ? SequenceOutcome.Failed
            : SequenceOutcome.Success;
    }

    private static StepDefinition ResolveBlockForExecution(StepDefinition block,
        ExecutionContext context)
    {
        StepDefinition resolved = block.Clone();
        resolved.Params = ResolveParams(block.Params, context.Values);
        return resolved;
    }

    private static JsonObject ResolveParams(JsonObject source, ValueContext values)
    {
        JsonObject target = new();
        foreach (KeyValuePair<string, JsonNode?> pair in source)
        {
            target[pair.Key] = ResolveValue(pair.Value, values);
        }
        return target;
    }

    private static JsonNode? ResolveValue(JsonNode? node, ValueContext values)
    {
        if (ValueExpression.IsExpression(node))
        {
            return ValueExpression.Resolve(node, values).ToJsonNode();
        }
        if (node is JsonObject obj)
        {
            return ResolveParams(obj, values);
        }
        if (node is JsonArray array)
        {
            return new JsonArray(array.Select(item => ResolveValue(item, values)).ToArray());
        }
        return node?.DeepClone();
    }

    private static CtValue ResolveList(JsonObject parameters, ExecutionContext context)
    {
        CtValue value = ValueExpression.Resolve(parameters["items"], context.Values);
        return value.Kind == CtValueKind.List
            ? value
            : DataBlockEvaluator.ParseList(value.ToText());
    }

    private static string Truncate(string text, int limit) =>
        text.Length <= limit ? text : text[..limit] + "…";

    private static bool IsMutexAction(StepDefinition block) =>
        block.Type is RuleTypes.LockScreen or RuleTypes.Power or RuleTypes.Mute;

    private async Task<SequenceOutcome> WaitAsync(Rule rule, StepDefinition block, int index,
        int sequenceCount, RunRecord record, ExecutionContext context,
        CancellationToken cancellationToken)
    {
        int seconds = Math.Clamp(PrivacyMasker.GetInt(block.Params, "seconds", 5), 1, 43200);
        DateTimeOffset dueAt = _now().AddSeconds(seconds);
        SaveCheckpoint(rule, record, context, "waiting", block.Id, dueAt.ToUniversalTime());
        Interlocked.Increment(ref _waitingRuns);
        context.Lease?.Release();
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
            if (context.Lease is not null)
            {
                await context.Lease.AcquireAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _waitingRuns);
        }
        SaveCheckpoint(rule, record, context, "running", null, null);
        return SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> ExecuteRepeatAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        int count = Math.Clamp(PrivacyMasker.GetInt(block.Params, "count", 1), 1, 100);
        for (int iteration = 1; iteration <= count; iteration++)
        {
            int skippedBefore = record.Steps.Count(step => step.Result == StepResults.Skipped);
            ExecutionContext child = context.CreateLoop(iteration, null, null);
            SequenceOutcome outcome = await ExecuteSequenceAsync(rule, block.Body, record, child,
                cancellationToken, frame: new CheckpointFrame
                {
                    SequenceKind = "repeat",
                    ParentBlockId = block.Id,
                    Iteration = iteration,
                    Remaining = count - iteration
                }).ConfigureAwait(false);
            int skippedBlocks = record.Steps.Count(step => step.Result == StepResults.Skipped) -
                                skippedBefore;
            record.LoopSummaries.Add(new LoopIterationSummary(block.Id, iteration, null, null,
                skippedBlocks, OutcomeLabel(outcome), $"本輪跳過 {skippedBlocks} 塊"));
            if (outcome.Kind == OutcomeKind.SkipIteration)
            {
                continue;
            }
            if (outcome.Kind is OutcomeKind.Failed or OutcomeKind.Stopped or OutcomeKind.Cancelled)
            {
                return outcome;
            }
        }
        return SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> ExecuteForEachAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<CtValue> items;
        try
        {
            items = ResolveList(block.Params, context).AsList();
        }
        catch (CtValueException exception)
        {
            return AddAndReturn(block, record, StepResults.Failed, exception.Message,
                SequenceOutcome.Failed, exception.Code);
        }
        if (items.Count > 1000)
        {
            return AddAndReturn(block, record, StepResults.Failed,
                "對每個最多 1000 項。", SequenceOutcome.Failed, "item_limit");
        }
        for (int index = 0; index < items.Count; index++)
        {
            CtValue itemValue = items[index];
            string item = itemValue.ToText();
            int skippedBefore = record.Steps.Count(step => step.Result == StepResults.Skipped);
            ExecutionContext child = context.CreateLoop(index + 1, itemValue, index + 1);
            SequenceOutcome outcome = await ExecuteSequenceAsync(rule, block.Body, record, child,
                cancellationToken, frame: new CheckpointFrame
                {
                    SequenceKind = "forEach",
                    ParentBlockId = block.Id,
                    Iteration = index + 1,
                    CurrentItem = item,
                    Remaining = items.Count - index - 1
                }).ConfigureAwait(false);
            int skippedBlocks = record.Steps.Count(step => step.Result == StepResults.Skipped) -
                                skippedBefore;
            record.LoopSummaries.Add(new LoopIterationSummary(block.Id, index + 1, index + 1, item,
                skippedBlocks, OutcomeLabel(outcome), $"本輪跳過 {skippedBlocks} 塊"));
            if (outcome.Kind == OutcomeKind.SkipIteration)
            {
                continue;
            }
            if (outcome.Kind is OutcomeKind.Failed or OutcomeKind.Stopped or OutcomeKind.Cancelled)
            {
                return outcome;
            }
        }
        return SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> ExecuteIfAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        bool matches;
        try
        {
            matches = ConditionEvaluator.EvaluateGroup(block.Params, context.Values, _environment);
        }
        catch (CtValueException exception)
        {
            return AddAndReturn(block, record, StepResults.Failed, exception.Message,
                SequenceOutcome.Failed, exception.Code);
        }
        if (matches)
        {
            return await ExecuteSequenceAsync(rule, block.Then, record, context, cancellationToken,
                    frame: new CheckpointFrame
                    {
                        SequenceKind = "then",
                        ParentBlockId = block.Id
                    })
                .ConfigureAwait(false);
        }
        for (int index = 0; index < block.ElseIf.Count; index++)
        {
            bool elseIfMatches;
            try
            {
                elseIfMatches = ConditionEvaluator.EvaluateGroup(block.ElseIf[index].Params,
                    context.Values, _environment);
            }
            catch (CtValueException exception)
            {
                return AddAndReturn(block, record, StepResults.Failed, exception.Message,
                    SequenceOutcome.Failed, exception.Code);
            }
            if (elseIfMatches)
            {
                return await ExecuteSequenceAsync(rule, block.ElseIf[index].Body, record, context,
                    cancellationToken, frame: new CheckpointFrame
                    {
                        SequenceKind = "elseIf",
                        ParentBlockId = block.Id,
                        BranchIndex = index
                    }).ConfigureAwait(false);
            }
        }
        if (block.Else.Count > 0)
        {
            return await ExecuteSequenceAsync(rule, block.Else, record, context, cancellationToken,
                    frame: new CheckpointFrame
                    {
                        SequenceKind = "else",
                        ParentBlockId = block.Id
                    })
                .ConfigureAwait(false);
        }
        record.Steps.Add(new StepRunRecord
        {
            Id = block.Id,
            Type = block.Type,
            Result = StepResults.Skipped,
            ErrorCode = "condition_false",
            Summary = "條件不符且沒有否則；略過並繼續下一塊"
        });
        return SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> ExecuteMenuAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        SaveCheckpoint(rule, record, context, "prompting", block.Id, dueAtUtc: null);
        string[] choices = GetStringArray(block.Params["options"]);
        if (choices.Length is < 2 or > 10 || block.Branches.Count != choices.Length)
        {
            return AddAndReturn(block, record, StepResults.Failed,
                "選單必須有 2–10 個選項且每個選項都有一個子序列。", SequenceOutcome.Failed,
                "invalid_menu");
        }
        bool promptGate = !_legacySerialization;
        if (promptGate)
        {
            await _globalActionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        PromptChoice? choice;
        try
        {
            choice = await _promptService.ChooseAsync("請選擇", choices, MenuTimeout,
                cancellationToken).WaitAsync(MenuTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            choice = null;
        }
        finally
        {
            if (promptGate)
            {
                _globalActionGate.Release();
            }
        }
        if (choice is null)
        {
            record.Steps.Add(new StepRunRecord
            {
                Id = block.Id,
                Type = block.Type,
                Result = StepResults.Skipped,
                ErrorCode = "menu_timeout",
                Error = "使用者未在 5 分鐘內完成選單，已取消。"
            });
            return SequenceOutcome.Cancelled;
        }
        int selected = Math.Clamp(choice.Index, 0, block.Branches.Count - 1);
        context.MenuChoice = choices[selected];
        return await ExecuteSequenceAsync(rule, block.Branches[selected].Body, record, context,
            cancellationToken, frame: new CheckpointFrame
            {
                SequenceKind = "menuBranch",
                ParentBlockId = block.Id,
                BranchIndex = selected
            }).ConfigureAwait(false);
    }

    private const int MaximumScriptOutputBytes = 64 * 1024;
    private const int MaximumScriptLogPreview = 2000;

    private async Task<SequenceOutcome> ExecuteScriptAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
    {
        StepRunRecord step = new()
        {
            Id = block.Id,
            Type = block.Type
        };
        string? scriptPath = null;
        try
        {
            if (!_settings.AllowScripts)
            {
                throw new CtValueException("script_disabled",
                    "腳本積木未開啟：請到設定開啟「允許腳本積木（風險自負）」。");
            }
            if (!rule.ScriptConsent)
            {
                throw new CtValueException("script_consent_required",
                    "這條捷徑含腳本，必須勾選「我已了解腳本可用我的權限做任何事」。");
            }
            string language = PrivacyMasker.GetString(block.Params, "language");
            string content = PrivacyMasker.GetString(block.Params, "script");
            string workingDirectory = PrivacyMasker.GetString(block.Params, "workingDir");
            int timeoutSeconds = Math.Clamp(
                PrivacyMasker.GetInt(block.Params, "timeoutSeconds", 60), 15, 600);
            if (language is not ("powershell" or "cmd"))
            {
                throw new CtValueException("script_language",
                    "腳本類型必須是 powershell 或 cmd。");
            }
            if (string.IsNullOrWhiteSpace(content))
            {
                throw new CtValueException("script_empty", "腳本內容是空的。");
            }

            SaveCheckpoint(rule, record, context, "inAction", block.Id, dueAtUtc: null);
            string root = _paths?.TempDirectory ??
                          Path.Combine(Path.GetTempPath(), "CustomTrigger", "tmp");
            Directory.CreateDirectory(root);
            scriptPath = Path.Combine(root,
                $"script_{Guid.NewGuid():N}{(language == "cmd" ? ".cmd" : ".ps1")}");
            await File.WriteAllTextAsync(scriptPath, content, new UTF8Encoding(false),
                cancellationToken).ConfigureAwait(false);

            ProcessStartInfo startInfo = new()
            {
                FileName = language == "cmd" ? "cmd.exe" : "powershell.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            if (language == "cmd")
            {
                startInfo.ArgumentList.Add("/d");
                startInfo.ArgumentList.Add("/c");
            }
            else
            {
                startInfo.ArgumentList.Add("-NoProfile");
                startInfo.ArgumentList.Add("-NonInteractive");
                startInfo.ArgumentList.Add("-ExecutionPolicy");
                startInfo.ArgumentList.Add("Bypass");
                startInfo.ArgumentList.Add("-File");
            }
            startInfo.ArgumentList.Add(scriptPath);
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                startInfo.WorkingDirectory = workingDirectory;
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            using Process process = new() { StartInfo = startInfo };
            try
            {
                process.Start();
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception
                                                  or InvalidOperationException)
            {
                throw new CtValueException("script_start_failed",
                    "無法啟動腳本：" + exception.Message);
            }

            bool timedOut = false;
            string stdout;
            string stderr;
            try
            {
                Task<string> stdoutTask = ReadCappedAsync(process.StandardOutput,
                    MaximumScriptOutputBytes);
                Task<string> stderrTask = ReadCappedAsync(process.StandardError,
                    MaximumScriptOutputBytes);
                Task exitTask = process.WaitForExitAsync(cancellationToken);
                Task timeoutTask = Task.Delay(TimeSpan.FromSeconds(timeoutSeconds),
                    cancellationToken);
                Task finished = await Task.WhenAny(exitTask, timeoutTask).ConfigureAwait(false);
                timedOut = finished != exitTask;
                if (timedOut)
                {
                    TryKillTree(process);
                }
                await exitTask.ConfigureAwait(false);
                stdout = await stdoutTask.ConfigureAwait(false);
                stderr = await stderrTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillTree(process);
                throw;
            }
            stopwatch.Stop();

            step.ScriptCommand = content;
            step.ScriptDurationMs = stopwatch.ElapsedMilliseconds;
            step.ScriptOutputPreview = Truncate(stdout, MaximumScriptLogPreview);
            step.Output = Truncate(stdout, 10_000);
            context.LastOutput = stdout;
            context.LastValue = CtValue.OfText(stdout);
            if (timedOut)
            {
                step.Result = StepResults.Failed;
                step.ErrorCode = "timeout";
                step.Error = $"腳本超過 {timeoutSeconds} 秒，已連同子行程終止。";
                step.Summary = $"腳本（{language}）：逾時 {timeoutSeconds} 秒，已終止";
            }
            else
            {
                step.ScriptExitCode = process.ExitCode;
                if (process.ExitCode == 0)
                {
                    step.Result = StepResults.Ok;
                    step.Summary =
                        $"腳本（{language}）：離開碼 0，{stopwatch.ElapsedMilliseconds} ms，" +
                        $"輸出 {stdout.Length:N0} 字元";
                }
                else
                {
                    step.Result = StepResults.Failed;
                    step.ErrorCode = "script_exit";
                    step.Error = $"腳本離開碼 {process.ExitCode}。" +
                                 (string.IsNullOrWhiteSpace(stderr)
                                     ? ""
                                     : " stderr：" + Truncate(stderr, 500));
                    step.Summary = $"腳本（{language}）：離開碼 {process.ExitCode}";
                    context.HasFailure = true;
                }
            }
        }
        catch (CtValueException exception)
        {
            step.Result = StepResults.Failed;
            step.ErrorCode = exception.Code;
            step.Error = exception.Message;
            step.Summary = "腳本未執行";
            context.HasFailure = true;
        }
        finally
        {
            if (scriptPath is not null)
            {
                try
                {
                    File.Delete(scriptPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        CopyIterationContext(step, context);
        record.Steps.Add(step);
        return step.Result == StepResults.Failed
            ? SequenceOutcome.Failed
            : SequenceOutcome.Success;
    }

    private static async Task<string> ReadCappedAsync(StreamReader reader, int limit)
    {
        char[] buffer = new char[4096];
        StringBuilder builder = new();
        while (builder.Length < limit)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0,
                Math.Min(buffer.Length, limit - builder.Length))).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }
            builder.Append(buffer, 0, read);
        }
        return builder.ToString();
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private async Task<SequenceOutcome> ExecuteDialogAsync(Rule rule, StepDefinition block,
        RunRecord record,
        ExecutionContext context, CancellationToken cancellationToken)
    {
        SaveCheckpoint(rule, record, context, "prompting", block.Id, dueAtUtc: null);
        string title = PrivacyMasker.GetString(block.Params, "title");
        string body = PrivacyMasker.GetString(block.Params, "body");
        bool cancelButton = PrivacyMasker.GetString(block.Params, "buttons") == "okCancel";
        TimeSpan timeout = TimeSpan.FromMinutes(Math.Max(1,
            PrivacyMasker.GetInt(block.Params, "timeoutMinutes", 10)));
        bool promptGate = !_legacySerialization;
        if (promptGate)
        {
            await _globalActionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        DialogPromptResult answer;
        try
        {
            answer = await _promptService.ShowDialogAsync(title, body, cancelButton, timeout,
                cancellationToken).WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            answer = new DialogPromptResult(false, true, true);
        }
        finally
        {
            if (promptGate)
            {
                _globalActionGate.Release();
            }
        }
        StepRunRecord step = new()
        {
            Id = block.Id,
            Type = block.Type,
            Result = answer.Cancelled ? StepResults.Skipped : StepResults.Ok,
            Output = answer.Confirmed ? "true" : "false",
            ErrorCode = answer.TimedOut ? "dialog_timeout" :
                answer.Cancelled ? "dialog_cancelled" : null,
            Error = answer.Cancelled ? "使用者未完成對話框，已取消。" : null,
            Summary = "顯示對話框（內容不進日誌）"
        };
        CopyIterationContext(step, context);
        record.Steps.Add(step);
        context.LastOutput = step.Output;
        context.LastValue = CtValue.OfBool(answer.Confirmed);
        return answer.Cancelled ? SequenceOutcome.Cancelled : SequenceOutcome.Success;
    }

    private bool NeedsConfirmation(StepDefinition block)
    {
        return block.Type switch
        {
            RuleTypes.LockScreen => block.Confirm ?? _settings.ConfirmLock,
            RuleTypes.Power => true,
            RuleTypes.Mute => block.Confirm ?? _settings.ConfirmMute,
            RuleTypes.FileOp => block.Params["conflict"]?.ToString() == "overwrite" &&
                                DestinationExists(block),
            RuleTypes.WriteFile => block.Params["mode"]?.ToString() == "overwrite" &&
                                   File.Exists(PrivacyMasker.GetString(block.Params, "path")),
            _ => block.Confirm ?? false
        };
    }

    private static bool DestinationExists(StepDefinition block)
    {
        try
        {
            string destination = PrivacyMasker.GetString(block.Params, "destination");
            return File.Exists(destination) || Directory.Exists(destination);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException)
        {
            return false;
        }
    }

    private static string ConfirmationMessage(StepDefinition block) => block.Type switch
    {
        RuleTypes.LockScreen => "這條捷徑現在要鎖屏，繼續嗎？",
        RuleTypes.Power => "這條捷徑現在要執行電源動作。10 秒內未確認將取消，繼續嗎？",
        RuleTypes.FileOp => "目的位置已有同名項目；這一步設定為覆蓋，繼續嗎？",
        RuleTypes.WriteFile => "文字檔已存在；這一步設定為覆寫，繼續嗎？",
        _ => "這條捷徑現在要將系統輸出靜音，繼續嗎？"
    };

    private static SequenceOutcome AddAndReturn(StepDefinition block, RunRecord record,
        string result, string? summary = null, SequenceOutcome? outcome = null,
        string? errorCode = null)
    {
        record.Steps.Add(new StepRunRecord
        {
            Id = block.Id,
            Type = block.Type,
            Result = result,
            ErrorCode = errorCode,
            Error = result is StepResults.Failed ? summary : null,
            Summary = summary
        });
        return outcome ?? (result == StepResults.Failed
            ? SequenceOutcome.Failed
            : SequenceOutcome.Success);
    }

    private static StepRunRecord FailedRecord(StepDefinition block, string code, string message) => new()
    {
        Id = block.Id,
        Type = block.Type,
        Result = StepResults.Failed,
        ErrorCode = code,
        Error = message,
        Summary = PrivacyMasker.BuildStepSummary(block)
    };

    private static void CopyIterationContext(StepRunRecord target, ExecutionContext context)
    {
        target.Iteration = context.LoopDepth == 0 ? null : context.Iteration;
        target.CurrentIndex = context.CurrentIndex;
        target.CurrentItem = context.CurrentItem;
    }

    private static string[] GetStringArray(JsonNode? node) =>
        node is JsonArray array ? array.Select(value => NodeToText(value)).ToArray() : [];

    private static string NodeToText(JsonNode? node) => node switch
    {
        null => "",
        JsonValue value when value.TryGetValue<string>(out string? text) => text ?? "",
        JsonObject obj when obj.ContainsKey("literal") => NodeToText(obj["literal"]),
        _ => node.ToJsonString().Trim('"')
    };

    private static string UnwrapLiteral(string value) => value;

    private static string OutcomeLabel(SequenceOutcome outcome) => outcome.Kind switch
    {
        OutcomeKind.Success => "ok",
        OutcomeKind.Failed => "failed",
        OutcomeKind.Stopped => "stopped",
        OutcomeKind.Cancelled => "cancelled",
        OutcomeKind.SkipIteration => "skipped",
        _ => outcome.Kind.ToString().ToLowerInvariant()
    };

    private async Task<SequenceOutcome> ResumeContinuationAsync(Rule rule, RunRecord record,
        ExecutionContext context, CancellationToken cancellationToken)
    {
        int level = context.CheckpointFrames.Count - 1;
        CheckpointFrame current = context.CheckpointFrames[level];
        IReadOnlyList<StepDefinition> sequence = ResolveCheckpointSequence(rule, current);
        SequenceOutcome outcome = await ExecuteSequenceAsync(rule, sequence, record, context,
            cancellationToken, startIndex: Math.Max(0, current.Index + 1), frame: current)
            .ConfigureAwait(false);
        if (IsTerminal(outcome))
        {
            return outcome;
        }

        while (level > 0)
        {
            CheckpointFrame child = context.CheckpointFrames[level];
            CheckpointFrame parent = context.CheckpointFrames[level - 1];
            IReadOnlyList<StepDefinition> parentSequence = ResolveCheckpointSequence(rule, parent);
            if (parent.Index < 0 || parent.Index >= parentSequence.Count)
            {
                return SequenceOutcome.Failed;
            }
            StepDefinition container = parentSequence[parent.Index];
            outcome = await CompleteContainerRemaindersAsync(rule, container, child, record, context,
                cancellationToken).ConfigureAwait(false);
            if (IsTerminal(outcome))
            {
                return outcome;
            }
            outcome = await ExecuteSequenceAsync(rule, parentSequence, record, context,
                cancellationToken, startIndex: parent.Index + 1, frame: parent)
                .ConfigureAwait(false);
            if (IsTerminal(outcome))
            {
                return outcome;
            }
            level--;
        }
        return context.HasFailure ? SequenceOutcome.Failed : SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> CompleteContainerRemaindersAsync(Rule rule,
        StepDefinition container, CheckpointFrame child, RunRecord record, ExecutionContext context,
        CancellationToken cancellationToken)
    {
        if (container.Type == RuleTypes.Repeat)
        {
            int count = Math.Clamp(PrivacyMasker.GetInt(container.Params, "count", 1), 1, 100);
            for (int iteration = child.Iteration + 1; iteration <= count; iteration++)
            {
                SequenceOutcome outcome = await ExecuteSequenceAsync(rule, container.Body, record,
                    context.CreateLoop(iteration, null, null), cancellationToken,
                    frame: new CheckpointFrame
                    {
                        SequenceKind = "repeat",
                        ParentBlockId = container.Id,
                        Iteration = iteration,
                        Remaining = count - iteration
                    }).ConfigureAwait(false);
                if (IsTerminal(outcome))
                {
                    return outcome;
                }
            }
        }
        else if (container.Type == RuleTypes.ForEach)
        {
            IReadOnlyList<CtValue> items;
            try
            {
                items = ResolveList(container.Params, context).AsList();
            }
            catch (CtValueException exception)
            {
                record.Steps.Add(new StepRunRecord
                {
                    Id = container.Id,
                    Type = container.Type,
                    Result = StepResults.Skipped,
                    ErrorCode = "variable_lost",
                    Error = "續跑時清單已無法重建（變數不跨重啟保存）：" + exception.Message,
                    Summary = "續跑略過剩餘迴圈"
                });
                return SequenceOutcome.Success;
            }
            for (int index = Math.Max(0, child.Iteration); index < items.Count; index++)
            {
                CtValue itemValue = items[index];
                string item = itemValue.ToText();
                SequenceOutcome outcome = await ExecuteSequenceAsync(rule, container.Body, record,
                    context.CreateLoop(index + 1, itemValue, index + 1), cancellationToken,
                    frame: new CheckpointFrame
                    {
                        SequenceKind = "forEach",
                        ParentBlockId = container.Id,
                        Iteration = index + 1,
                        CurrentItem = item,
                        Remaining = items.Count - index - 1
                    }).ConfigureAwait(false);
                if (IsTerminal(outcome))
                {
                    return outcome;
                }
            }
        }
        return SequenceOutcome.Success;
    }

    private static IReadOnlyList<StepDefinition> ResolveCheckpointSequence(Rule rule,
        CheckpointFrame frame)
    {
        if (frame.SequenceKind == "root" || frame.ParentBlockId is null)
        {
            return rule.Blocks;
        }
        StepDefinition? parent = BlockEditorModel.FindBlock(rule.Blocks, frame.ParentBlockId);
        if (parent is null)
        {
            return [];
        }
        return frame.SequenceKind switch
        {
            "repeat" or "forEach" => parent.Body,
            "then" => parent.Then,
            "else" => parent.Else,
            "elseIf" when frame.BranchIndex >= 0 && frame.BranchIndex < parent.ElseIf.Count =>
                parent.ElseIf[frame.BranchIndex].Body,
            "menuBranch" when frame.BranchIndex >= 0 && frame.BranchIndex < parent.Branches.Count =>
                parent.Branches[frame.BranchIndex].Body,
            _ => []
        };
    }

    private static bool IsTerminal(SequenceOutcome outcome) =>
        outcome.Kind is OutcomeKind.Failed or OutcomeKind.Stopped or OutcomeKind.Cancelled;

    private static CheckpointFrame CloneFrame(CheckpointFrame frame) => new()
    {
        SequenceKind = frame.SequenceKind,
        ParentBlockId = frame.ParentBlockId,
        BranchIndex = frame.BranchIndex,
        Index = frame.Index,
        Iteration = frame.Iteration,
        Remaining = frame.Remaining,
        CurrentItem = frame.CurrentItem
    };

    private static void FinalizeRecord(RunRecord record, SequenceOutcome outcome)
    {
        record.CompletedSteps = record.Steps.Count(step => step.Result == StepResults.Ok);
        record.Result = outcome.Kind switch
        {
            OutcomeKind.Stopped => RunResults.Stopped,
            OutcomeKind.Cancelled => RunResults.Cancelled,
            OutcomeKind.Failed => record.CompletedSteps > 0 ? RunResults.Partial : RunResults.Failed,
            _ when record.Steps.Count > 0 &&
                   record.Steps.All(step => step.Result == StepResults.Skipped) => RunResults.Skipped,
            _ => RunResults.Ok
        };
        if (outcome.Kind == OutcomeKind.Cancelled)
        {
            record.SkippedReason = outcome.Reason;
        }
    }

    private RunRecord CreateSkippedRecord(Rule rule, TriggerEvent triggerEvent, string reason)
    {
        DateTimeOffset now = _now();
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
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
            Late = triggerEvent.Late,
            ScheduledAt = triggerEvent.ScheduledAt,
            DiscoveredAt = triggerEvent.DiscoveredAt?.ToString("O"),
            FinishedAt = now
        };
    }

    private RunRecord CreateCancelledRecord(Rule rule, TriggerEvent triggerEvent, string reason,
        string? runId = null)
    {
        DateTimeOffset now = _now();
        return new RunRecord
        {
            Ts = _settings.LogTimestamp ? now : null,
            RunId = runId ?? NewRunId(now),
            RuleId = rule.Id,
            RuleName = rule.Name,
            Trigger = triggerEvent.TriggerType,
            Source = triggerEvent.Source,
            Result = RunResults.Cancelled,
            SkippedReason = reason,
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
            FinishedAt = now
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
            // The in-memory result remains available if the log disk is unavailable.
        }
    }

    private void SaveCheckpoint(Rule rule, RunRecord record, ExecutionContext context,
        string state, string? waitingBlockId, DateTimeOffset? dueAtUtc)
    {
        if (_checkpointStore is null)
        {
            return;
        }
        try
        {
            _checkpointStore.Save(new RunCheckpoint
            {
                RunId = record.RunId,
                RuleId = rule.Id,
                RuleName = rule.Name,
                RuleHash = RuleHash.Compute(rule),
                State = state,
                Stack = context.CheckpointFrames.Select(frame => new CheckpointFrame
                {
                    SequenceKind = frame.SequenceKind,
                    ParentBlockId = frame.ParentBlockId,
                    BranchIndex = frame.BranchIndex,
                    Index = frame.Index,
                    Iteration = frame.Iteration,
                    Remaining = frame.Remaining,
                    CurrentItem = frame.CurrentItem
                }).ToList(),
                WaitingBlockId = waitingBlockId,
                DueAtUtc = dueAtUtc,
                CompletedBlocks = record.CompletedSteps,
                ExecutedBlocks = context.ExecutedBlocks,
                ResumeCount = record.ResumeCount,
                StartedAt = record.Ts ?? _now(),
                TriggerType = record.Trigger,
                Source = record.Source,
                ScheduledAt = record.ScheduledAt,
                DiscoveredAt = record.DiscoveredAt is null
                    ? null
                    : DateTimeOffset.TryParse(record.DiscoveredAt, out DateTimeOffset discovered)
                        ? discovered
                        : null,
                Late = record.Late,
                TriggerOutputs = (JsonObject?)context.TriggerOutputs?.DeepClone() ?? new JsonObject(),
                CompletedSteps = record.Steps.Select(step => new StepRunRecord
                {
                    Id = step.Id,
                    Type = step.Type,
                    Result = step.Result,
                    DurationMs = step.DurationMs,
                    Summary = step.Summary,
                    Output = step.Output,
                    ErrorCode = step.ErrorCode,
                    Error = step.Error,
                    Iteration = step.Iteration,
                    CurrentIndex = step.CurrentIndex,
                    CurrentItem = step.CurrentItem
                }).ToList()
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            record.SkippedReason ??= "checkpoint_failed";
        }
    }

    private void Publish(Rule rule, RunRecord record)
    {
        _activeRuns.TryRemove(record.RunId, out _);
        _activeRunByRule.TryRemove(rule.Id, out _);
        RuleExecuted?.Invoke(this,
            new RuleExecutedEventArgs(rule.Id, DateTimeOffset.Now, record.Result, record));
    }

    private void PublishStarted(ActiveRunInfo run)
    {
        RuleStarted?.Invoke(this, new RuleStartedEventArgs(run.RunId, run.RuleId, run.RuleName,
            run.TriggerType, run.Source, run.StartedAt));
    }

    private enum OutcomeKind
    {
        Success,
        Failed,
        Stopped,
        Cancelled,
        SkipIteration
    }

    private sealed record SequenceOutcome(OutcomeKind Kind, string? Reason = null)
    {
        public static SequenceOutcome Success { get; } = new(OutcomeKind.Success);
        public static SequenceOutcome Failed { get; } = new(OutcomeKind.Failed);
        public static SequenceOutcome Stopped { get; } = new(OutcomeKind.Stopped);
        public static SequenceOutcome SkipIteration { get; } = new(OutcomeKind.SkipIteration);
        public static SequenceOutcome Cancelled { get; } = new(OutcomeKind.Cancelled);
    }

    private sealed class ExecutionContext
    {
        public bool HasFailure { get; set; }
        public string? LastOutput { get; set; }
        public CtValue? LastValue { get; set; }
        public int LoopDepth { get; init; }
        public int? Iteration { get; init; }
        public string? CurrentItem { get; init; }
        public CtValue? CurrentItemValue { get; init; }
        public int? CurrentIndex { get; init; }
        public string? MenuChoice { get; set; }
        public JsonObject? TriggerOutputs { get; init; }
        public string? TriggerPrefix { get; init; }
        public VariableStore Variables { get; init; } = new();
        public Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.Now;
        public ExecutionContextCounters Counters { get; init; } = new();
        public int ExecutedBlocks => Counters.Executed;
        public List<CheckpointFrame> CheckpointFrames { get; set; } = [];
        public RunLease? Lease { get; init; }

        public ValueContext Values => new(Variables)
        {
            PreviousOutput = LastValue,
            CurrentItem = CurrentItemValue ??
                         (CurrentItem is null ? null : CtValue.OfText(CurrentItem)),
            CurrentIndex = CurrentIndex,
            MenuChoice = MenuChoice,
            TriggerOutputs = TriggerOutputs,
            TriggerPrefix = TriggerPrefix,
            Now = Clock()
        };

        public int IncrementExecutedBlock() => Counters.Increment();

        public ExecutionContext CreateLoop(int iteration, CtValue? item, int? index) => new()
        {
            HasFailure = HasFailure,
            LastOutput = LastOutput,
            LastValue = LastValue,
            LoopDepth = LoopDepth + 1,
            Iteration = iteration,
            CurrentItem = item?.ToText(),
            CurrentItemValue = item,
            CurrentIndex = index,
            MenuChoice = MenuChoice,
            TriggerOutputs = TriggerOutputs,
            TriggerPrefix = TriggerPrefix,
            Variables = Variables,
            Clock = Clock,
            Counters = Counters,
            Lease = Lease
        };
    }

    private sealed class ExecutionContextCounters(int executed = 0)
    {
        private int _executed = executed;

        public int Executed => Volatile.Read(ref _executed);

        public int Increment() => Interlocked.Increment(ref _executed);
    }

    private sealed class RunLease
    {
        private readonly SemaphoreSlim _gate;
        private int _held;

        public RunLease(SemaphoreSlim gate)
        {
            _gate = gate;
            _held = 1;
        }

        public void Release()
        {
            if (Interlocked.Exchange(ref _held, 0) == 1)
            {
                _gate.Release();
            }
        }

        public async Task AcquireAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.CompareExchange(ref _held, 1, 0) != 0)
            {
                return;
            }
            try
            {
                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                Interlocked.Exchange(ref _held, 0);
                throw;
            }
        }
    }
}
