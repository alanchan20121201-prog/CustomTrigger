using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CustomTrigger.Actions;
using CustomTrigger.Editing;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Execution;

public sealed record RuleExecutedEventArgs(string RuleId, DateTimeOffset At, string Result, RunRecord Record);

public sealed class RuleExecutionService
{
    private readonly IStepActionRunner _actionRunner;
    private readonly IConfirmationService _confirmationService;
    private readonly IUserPromptService _promptService;
    private readonly RunLogStore _logStore;
    private readonly SettingsModel _settings;
    private readonly SemaphoreSlim _globalActionGate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private long _runSequence;

    public RuleExecutionService(IStepActionRunner actionRunner,
        IConfirmationService confirmationService, RunLogStore logStore, SettingsModel settings,
        IUserPromptService? promptService = null)
    {
        _actionRunner = actionRunner;
        _confirmationService = confirmationService;
        _logStore = logStore;
        _settings = settings;
        _promptService = promptService ?? new AllowUserPromptService();
    }

    public TimeSpan StepTimeout { get; init; } = TimeSpan.FromSeconds(15);
    public TimeSpan StepInterval { get; init; } = TimeSpan.FromMilliseconds(200);
    public TimeSpan ConfirmationTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan DialogTimeout { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan MenuTimeout { get; init; } = TimeSpan.FromMinutes(5);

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
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            RunRecord cancelled = CreateCancelledRecord(rule, triggerEvent, "cancelled");
            TryAppend(cancelled);
            Publish(rule, cancelled);
            return cancelled;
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
            new TriggerEvent
            {
                TriggerType = rule.Trigger.Type,
                Source = "manual",
                DeduplicationKey = "manual"
            }, cancellationToken);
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
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks)
        };
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private async Task<RunRecord> ExecuteCoreAsync(Rule rule, TriggerEvent triggerEvent,
        CancellationToken cancellationToken)
    {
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
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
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

        ValidationResult validation = RuleValidator.Validate(rule);
        if (!validation.IsValid)
        {
            record.Result = RunResults.Failed;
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

        ExecutionContext context = new();
        SequenceOutcome outcome = await ExecuteSequenceAsync(rule, rule.Blocks, record, context,
            cancellationToken).ConfigureAwait(false);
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
        TryAppend(record);
        Publish(rule, record);
        return record;
    }

    private async Task<SequenceOutcome> ExecuteSequenceAsync(Rule rule,
        IReadOnlyList<StepDefinition> blocks, RunRecord record, ExecutionContext context,
        CancellationToken cancellationToken)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StepDefinition block = blocks[index];
            if (!RuleTypes.StepTypes.Contains(block.Type))
            {
                record.Steps.Add(FailedRecord(block, "unknown_block",
                    $"含新版或不支援的積木：{block.Type}"));
                return SequenceOutcome.Failed;
            }

            SequenceOutcome outcome = block.Type switch
            {
                RuleTypes.Wait => await WaitAsync(block, cancellationToken).ConfigureAwait(false),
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
                RuleTypes.Dialog => await ExecuteDialogAsync(block, record, context,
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
            if (index < blocks.Count - 1 && StepInterval > TimeSpan.Zero)
            {
                await Task.Delay(StepInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        return context.HasFailure ? SequenceOutcome.Failed : SequenceOutcome.Success;
    }

    private async Task<SequenceOutcome> ExecuteActionBlockAsync(Rule rule, StepDefinition block,
        RunRecord record, ExecutionContext context, CancellationToken cancellationToken)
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

    private async Task<SequenceOutcome> WaitAsync(StepDefinition block,
        CancellationToken cancellationToken)
    {
        int seconds = Math.Clamp(PrivacyMasker.GetInt(block.Params, "seconds", 5), 1, 43200);
        await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken).ConfigureAwait(false);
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
                cancellationToken).ConfigureAwait(false);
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
        if (!TryReadItems(block.Params, out IReadOnlyList<JsonNode?> items))
        {
            return AddAndReturn(block, record, StepResults.Failed,
                "對每個清單不是有效的 JSON 陣列或逐行清單。", SequenceOutcome.Failed,
                "invalid_list");
        }
        if (items.Count > 1000)
        {
            return AddAndReturn(block, record, StepResults.Failed,
                "對每個最多 1000 項。", SequenceOutcome.Failed, "item_limit");
        }
        for (int index = 0; index < items.Count; index++)
        {
            string item = NodeToText(items[index]);
            int skippedBefore = record.Steps.Count(step => step.Result == StepResults.Skipped);
            ExecutionContext child = context.CreateLoop(index + 1, item, index + 1);
            SequenceOutcome outcome = await ExecuteSequenceAsync(rule, block.Body, record, child,
                cancellationToken).ConfigureAwait(false);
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
        if (EvaluateConditionGroup(block.Params))
        {
            return await ExecuteSequenceAsync(rule, block.Then, record, context, cancellationToken)
                .ConfigureAwait(false);
        }
        for (int index = 0; index < block.ElseIf.Count; index++)
        {
            if (EvaluateConditionGroup(block.ElseIf[index].Params))
            {
                return await ExecuteSequenceAsync(rule, block.ElseIf[index].Body, record, context,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        if (block.Else.Count > 0)
        {
            return await ExecuteSequenceAsync(rule, block.Else, record, context, cancellationToken)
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
        string[] choices = GetStringArray(block.Params["options"]);
        if (choices.Length is < 2 or > 10 || block.Branches.Count != choices.Length)
        {
            return AddAndReturn(block, record, StepResults.Failed,
                "選單必須有 2–10 個選項且每個選項都有一個子序列。", SequenceOutcome.Failed,
                "invalid_menu");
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
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<SequenceOutcome> ExecuteDialogAsync(StepDefinition block, RunRecord record,
        ExecutionContext context, CancellationToken cancellationToken)
    {
        string title = PrivacyMasker.GetString(block.Params, "title");
        string body = PrivacyMasker.GetString(block.Params, "body");
        bool cancelButton = PrivacyMasker.GetString(block.Params, "buttons") == "okCancel";
        TimeSpan timeout = TimeSpan.FromMinutes(Math.Max(1,
            PrivacyMasker.GetInt(block.Params, "timeoutMinutes", 10)));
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

    private static bool EvaluateConditionGroup(JsonObject parameters)
    {
        if (parameters["conditions"] is not JsonArray conditions || conditions.Count == 0)
        {
            return false;
        }
        bool all = parameters["match"]?.ToString() != "any";
        List<bool> matches = conditions.OfType<JsonObject>().Select(EvaluateCondition).ToList();
        return all ? matches.All(value => value) : matches.Any(value => value);
    }

    private static bool EvaluateCondition(JsonObject condition)
    {
        string kind = condition["kind"]?.ToString() ?? "";
        if (kind == "env")
        {
            string targetPath = NodeToText(condition["path"]) is { Length: > 0 } pathNode
                ? UnwrapLiteral(pathNode)
                : "";
            return condition["env"]?.ToString() switch
            {
                "folderExists" => Directory.Exists(targetPath),
                "fileExists" => File.Exists(targetPath),
                "programRunning" => Process.GetProcessesByName(
                    Path.GetFileNameWithoutExtension(targetPath)).Length > 0,
                _ => false
            };
        }

        string left = UnwrapLiteral(NodeToText(condition["left"]));
        string right = UnwrapLiteral(NodeToText(condition["right"]));
        string operation = condition["operator"]?.ToString() ?? "";
        return operation switch
        {
            "equals" => LiteralEquals(left, right),
            "notEquals" => !LiteralEquals(left, right),
            "greaterThan" => Compare(left, right) > 0,
            "lessThan" => Compare(left, right) < 0,
            "greaterOrEqual" => Compare(left, right) >= 0,
            "lessOrEqual" => Compare(left, right) <= 0,
            "contains" => left.Contains(right, StringComparison.Ordinal),
            "startsWith" => left.StartsWith(right, StringComparison.Ordinal),
            "endsWith" => left.EndsWith(right, StringComparison.Ordinal),
            "regex" => SafeRegexMatch(left, right),
            "isEmpty" => string.IsNullOrEmpty(left),
            _ => false
        };
    }

    private static bool LiteralEquals(string left, string right)
    {
        if (double.TryParse(left, out double leftNumber) &&
            double.TryParse(right, out double rightNumber))
        {
            return Math.Abs(leftNumber - rightNumber) < double.Epsilon;
        }
        if (bool.TryParse(left, out bool leftBool) && bool.TryParse(right, out bool rightBool))
        {
            return leftBool == rightBool;
        }
        return string.Equals(left, right, StringComparison.Ordinal);
    }

    private static int Compare(string left, string right)
    {
        if (double.TryParse(left, out double leftNumber) &&
            double.TryParse(right, out double rightNumber))
        {
            return leftNumber.CompareTo(rightNumber);
        }
        return string.CompareOrdinal(left, right);
    }

    private static bool SafeRegexMatch(string input, string pattern)
    {
        try
        {
            return Regex.IsMatch(input, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (Exception exception) when (exception is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool TryReadItems(JsonObject parameters, out IReadOnlyList<JsonNode?> items)
    {
        JsonNode? node = parameters["items"];
        if (node is JsonArray array)
        {
            items = array.ToList();
            return true;
        }
        string text = node?.ToString() ?? "";
        if (string.IsNullOrWhiteSpace(text))
        {
            items = [];
            return true;
        }
        if (text.TrimStart().StartsWith('['))
        {
            try
            {
                items = JsonNode.Parse(text)!.AsArray().ToList();
                return true;
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                items = [];
                return false;
            }
        }
        items = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(value => (JsonNode?)JsonValue.Create(value)).ToList();
        return true;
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
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks),
            Late = triggerEvent.Late,
            ScheduledAt = triggerEvent.ScheduledAt,
            DiscoveredAt = triggerEvent.DiscoveredAt?.ToString("O")
        };
    }

    private RunRecord CreateCancelledRecord(Rule rule, TriggerEvent triggerEvent, string reason)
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
            Result = RunResults.Cancelled,
            SkippedReason = reason,
            TotalSteps = BlockEditorModel.CountBlocks(rule.Blocks)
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

    private void Publish(Rule rule, RunRecord record)
    {
        RuleExecuted?.Invoke(this,
            new RuleExecutedEventArgs(rule.Id, DateTimeOffset.Now, record.Result, record));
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
        public int LoopDepth { get; init; }
        public int? Iteration { get; init; }
        public string? CurrentItem { get; init; }
        public int? CurrentIndex { get; init; }
        public string? MenuChoice { get; set; }
        public ExecutionContext CreateLoop(int iteration, string? item, int? index) => new()
        {
            HasFailure = HasFailure,
            LastOutput = LastOutput,
            LoopDepth = LoopDepth + 1,
            Iteration = iteration,
            CurrentItem = item,
            CurrentIndex = index,
            MenuChoice = MenuChoice
        };
    }
}
