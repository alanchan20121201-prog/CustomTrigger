using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static async Task TestM2dIdleApplicationLifecycleAsync()
    {
        using TestArea area = new("m2d-idle-application");
        string actionLog = Path.Combine(area.Paths.DataDirectory, "idle-actions.log");
        Stopwatch? observationClock = null;
        Func<TimeSpan> idleProbe = () =>
        {
            observationClock ??= Stopwatch.StartNew();
            return observationClock.Elapsed < TimeSpan.FromMilliseconds(1000)
                ? TimeSpan.Zero
                : observationClock.Elapsed < TimeSpan.FromMilliseconds(2700)
                    ? TimeSpan.FromSeconds(66)
                    : observationClock.Elapsed < TimeSpan.FromMilliseconds(3300)
                        ? TimeSpan.FromSeconds(6)
                        : TimeSpan.FromSeconds(66);
        };

        Rule idleStart = ApplicationIdleRule("r_m2d_idle_start", "start",
            [
                new StepDefinition
                {
                    Id = "slow_start",
                    Type = RuleTypes.Wait,
                    Params = new JsonObject { ["seconds"] = 1 }
                },
                WriteFileStep("log_start", actionLog, "idle-start\n")
            ]);
        Rule idleEnd = ApplicationIdleRule("r_m2d_idle_end", "end",
            [WriteFileStep("log_end", actionLog, "idle-end\n")]);

        ApplicationIdleResult result = await RunApplicationIdleScenarioAsync(
            area, [idleStart, idleEnd], idleProbe, TimeSpan.FromMilliseconds(20),
            requiredStartRuns: 2, requiredEndRuns: 1);

        Equal(2, result.Records.Count(record =>
            record.RuleId == idleStart.Id && record.Result == RunResults.Ok));
        Equal(1, result.Records.Count(record =>
            record.RuleId == idleEnd.Id && record.Result == RunResults.Ok));
        Equal("idle-start\nidle-end\nidle-start\n", File.ReadAllText(actionLog));
        Equal("active,idle,active,idle", result.CompressedCanonicalSequence);

        IdleTickTraceSnapshot? firstDispatch = result.Trace.FirstOrDefault(tick =>
            tick.Dispatches.Any(dispatch => dispatch.RuleId == idleStart.Id));
        True(firstDispatch?.DispatchCompletedAt is not null,
            "The application trace did not record the first slow dispatch completion.");
        int observationsDuringSlowDispatch = result.Trace.Count(tick =>
            tick.Timestamp < firstDispatch!.DispatchCompletedAt);
        True(observationsDuringSlowDispatch >= 5,
            "Later timer observations did not continue while the first action was slow.");

        WriteIdleTraceArtifact("rc-m2d-idle-app-trace.json", result);
        Console.WriteLine(
            $"      V-051 application lifecycle: {result.CompressedCanonicalSequence}; " +
            $"actions start/end/start=1/1/2; {observationsDuringSlowDispatch} ticks " +
            "observed before the slow first action completed");
    }

    private static async Task TestM2dIdleDispatchFailureIsolationAsync()
    {
        using TestArea area = new("m2d-idle-dispatch-failure");
        string invalidTarget = Path.Combine(area.Paths.DataDirectory, "write-to-directory");
        Directory.CreateDirectory(invalidTarget);
        Stopwatch? observationClock = null;
        Func<TimeSpan> idleProbe = () =>
        {
            observationClock ??= Stopwatch.StartNew();
            return observationClock.Elapsed < TimeSpan.FromMilliseconds(1000)
                ? TimeSpan.Zero
                : observationClock.Elapsed < TimeSpan.FromMilliseconds(1900)
                    ? TimeSpan.FromSeconds(66)
                    : observationClock.Elapsed < TimeSpan.FromMilliseconds(2300)
                        ? TimeSpan.FromSeconds(6)
                        : TimeSpan.FromSeconds(66);
        };
        Rule failingStart = ApplicationIdleRule("r_m2d_failing_start", "start",
            [WriteFileStep("fail_start", invalidTarget, "must-fail")]);

        ApplicationIdleResult result = await RunApplicationIdleScenarioAsync(
            area, [failingStart], idleProbe, TimeSpan.FromMilliseconds(20),
            requiredStartRuns: 2, requiredEndRuns: 0, requireSuccessfulAction: false);

        IdleTickTraceSnapshot? failed = result.Trace.FirstOrDefault(tick =>
            tick.DispatchError?.Contains(failingStart.Id, StringComparison.Ordinal) == true &&
            tick.DispatchCompletedAt is not null);
        True(failed is not null, "The failed rule action was not recorded in the trace.");
        IdleTickTraceSnapshot failure = failed!;
        int laterObservations = result.Trace.Count(tick =>
            tick.Timestamp > failure.DispatchCompletedAt);
        True(laterObservations >= 5,
            "Timer observations stopped after a failed idle dispatch.");
        True(result.Trace.Any(tick =>
            tick.CanonicalPhase == "idle" &&
            tick.Timestamp > failure.DispatchCompletedAt &&
            tick.Dispatches.Any(dispatch => dispatch.RuleId == failingStart.Id)),
            "The later idle segment was not dispatched after the earlier failure.");

        WriteIdleTraceArtifact("rc-m2d-idle-dispatch-failure.json", result);
        Console.WriteLine(
            "      V-051 dispatch failure isolation: recorded failure; " +
            $"{laterObservations} later observations and the second idle segment continued");
    }

    private static async Task<ApplicationIdleResult> RunApplicationIdleScenarioAsync(
        TestArea area, IReadOnlyList<Rule> rules, Func<TimeSpan> idleProbe,
        TimeSpan idleInterval, int requiredStartRuns, int requiredEndRuns,
        bool requireSuccessfulAction = true)
    {
        DefaultStepActionRunner actionRunner =
            new(new RecordingTrayNotifier(), new NoOpMuteController());
        RuleExecutionService execution = new(
            actionRunner,
            new AllowConfirmationService(),
            area.LogStore,
            area.Settings,
            paths: area.Paths)
        {
            StepInterval = TimeSpan.Zero,
            StepTimeout = TimeSpan.FromSeconds(5),
            ConfirmationTimeout = TimeSpan.FromMilliseconds(150)
        };
        ConcurrentQueue<RuleExecutedEventArgs> published = new();
        execution.RuleExecuted += (_, args) => published.Enqueue(args);

        TriggerStateStore state = new(area.Paths);
        TriggerRouter router = new(() => rules, execution, stateStore: state);
        IdlePhaseMachine phaseMachine = new();
        IdleTraceSink traceSink = new();
        TriggerCoordinator? coordinator = null;
        Dispatcher? dispatcher = null;
        Exception? startError = null;
        using ManualResetEventSlim ready = new();
        Thread coordinatorThread = new(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                coordinator = new TriggerCoordinator(
                    () => rules,
                    router,
                    execution,
                    area.LogStore,
                    area.Paths,
                    area.Settings,
                    new ClockProvider(null),
                    idleProbe,
                    idleInterval,
                    phaseMachine,
                    traceSink);
                coordinator.Start();
            }
            catch (Exception exception)
            {
                startError = exception;
                ready.Set();
                return;
            }
            ready.Set();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "CustomTrigger rc-m2d application lifecycle"
        };
        coordinatorThread.SetApartmentState(ApartmentState.STA);
        coordinatorThread.Start();
        True(ready.Wait(TimeSpan.FromSeconds(3)),
            "The application lifecycle thread did not initialize.");
        if (startError is not null)
        {
            throw new InvalidOperationException("Application lifecycle startup failed.",
                startError);
        }
        try
        {
            await WaitUntilAsync(() =>
            {
                RuleExecutedEventArgs[] records = published.ToArray();
                int starts = records.Count(args =>
                    args.Record.Trigger == RuleTypes.Idle &&
                    string.Equals(args.Record.RuleId, rules.First(rule =>
                        PrivacyMasker.GetString(rule.Trigger.Params, "mode") == "start").Id,
                        StringComparison.OrdinalIgnoreCase) &&
                    (requireSuccessfulAction
                        ? args.Result == RunResults.Ok
                        : args.Result == RunResults.Failed));
                int ends = records.Count(args =>
                    args.Record.Trigger == RuleTypes.Idle &&
                    rules.Any(rule =>
                        PrivacyMasker.GetString(rule.Trigger.Params, "mode") == "end" &&
                        string.Equals(rule.Id, args.Record.RuleId,
                            StringComparison.OrdinalIgnoreCase)) &&
                    args.Result == RunResults.Ok);
                return starts >= requiredStartRuns && ends >= requiredEndRuns &&
                       phaseMachine.CurrentPhase == "idle";
            }, TimeSpan.FromSeconds(8));
            await Task.Delay(100);
        }
        finally
        {
            _ = dispatcher!.BeginInvoke(() =>
            {
                try
                {
                    coordinator!.Dispose();
                }
                finally
                {
                    Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            True(coordinatorThread.Join(TimeSpan.FromSeconds(3)),
                "The application lifecycle thread did not stop.");
        }

        IReadOnlyList<IdleTickTraceSnapshot> trace = traceSink.Snapshot();
        RuleExecutedEventArgs[] publishedRecords = published.ToArray();
        string[] compressed = CompressPhases(trace);
        True(compressed.SequenceEqual(["active", "idle", "active", "idle"]),
            $"Canonical phase sequence was {string.Join(" -> ", compressed)}.");
        True(trace.All(tick => tick.DispatchQueued),
            "Every observed timer tick must hand off a dispatch.");
        True(trace.Count >= 20, "The real timer did not produce a meaningful trace.");

        return new ApplicationIdleResult(
            publishedRecords.Select(args => args.Record).ToList(),
            trace,
            string.Join(",", compressed));
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed >= timeout)
            {
                throw new TimeoutException("The application idle scenario timed out.");
            }
            await Task.Delay(20);
        }
    }

    private static Rule ApplicationIdleRule(string id, string mode,
        IReadOnlyList<StepDefinition> steps) =>
        new()
        {
            Id = id,
            Name = id,
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Idle,
                CooldownSeconds = 60,
                Params = new JsonObject
                {
                    ["mode"] = mode,
                    ["thresholdMinutes"] = 1
                }
            },
            Blocks = steps.Select(step => step.Clone()).ToList()
        };

    private static StepDefinition WriteFileStep(string id, string path, string content) =>
        new()
        {
            Id = id,
            Type = RuleTypes.WriteFile,
            Params = new JsonObject
            {
                ["path"] = path,
                ["content"] = content,
                ["mode"] = "append",
                ["createDirectory"] = true
            },
            OnError = OnErrorPolicies.Stop
        };

    private static string[] CompressPhases(IReadOnlyList<IdleTickTraceSnapshot> trace)
    {
        List<string> phases = [];
        foreach (IdleTickTraceSnapshot tick in trace)
        {
            if (phases.Count == 0 || phases[^1] != tick.CanonicalPhase)
            {
                phases.Add(tick.CanonicalPhase);
            }
        }
        return phases.ToArray();
    }

    private static void WriteIdleTraceArtifact(string fileName, ApplicationIdleResult result)
    {
        string evidenceDirectory = Path.Combine(FindProjectRoot(), "evidence");
        Directory.CreateDirectory(evidenceDirectory);
        JsonObject document = new()
        {
            ["schema"] = "customtrigger.rc-m2d.idle-trace.v1",
            ["generatedAt"] = DateTimeOffset.Now.ToString("O"),
            ["timer"] = "System.Threading.Timer",
            ["idleProbe"] = "scripted input supplied to application timer test",
            ["publishPath"] = "RuleExecutionService.RuleExecuted",
            ["canonicalSequence"] = result.CompressedCanonicalSequence,
            ["ticks"] = new JsonArray(result.Trace.Select(tick =>
            {
                JsonNode? completedAt = tick.DispatchCompletedAt is null
                    ? null
                    : JsonValue.Create(tick.DispatchCompletedAt.Value.ToString("O"));
                return (JsonNode)new JsonObject
                {
                    ["sequence"] = tick.Sequence,
                    ["timestamp"] = tick.Timestamp.ToString("O"),
                    ["observedIdleSeconds"] = tick.IdleTime.TotalSeconds,
                    ["previousPhase"] = tick.PreviousPhase,
                    ["canonicalPhase"] = tick.CanonicalPhase,
                    ["canonicalTransition"] = tick.CanonicalTransition,
                    ["dispatchQueued"] = tick.DispatchQueued,
                    ["eventType"] = RuleTypes.Idle,
                    ["matchedRules"] = new JsonArray(tick.Dispatches.Select(dispatch =>
                        (JsonNode)new JsonObject
                        {
                            ["ruleId"] = dispatch.RuleId,
                            ["ruleName"] = dispatch.RuleName,
                            ["result"] = dispatch.Result,
                            ["skippedReason"] = dispatch.SkippedReason,
                            ["failedSteps"] = new JsonArray(dispatch.FailedSteps
                                .Select(step => (JsonNode)JsonValue.Create(step)!).ToArray())
                        }).ToArray()),
                    ["dispatchError"] = tick.DispatchError,
                    ["dispatchCompletedAt"] = completedAt
                };
            }).ToArray())
        };
        AtomicJsonStore.WriteUtf8NoBom(Path.Combine(evidenceDirectory, fileName),
            document.ToJsonString(JsonDefaults.Options) + Environment.NewLine);
    }

    private sealed record ApplicationIdleResult(
        IReadOnlyList<RunRecord> Records,
        IReadOnlyList<IdleTickTraceSnapshot> Trace,
        string CompressedCanonicalSequence);

    private sealed class NoOpMuteController : ISystemMuteController
    {
        public void SetMuted(bool muted)
        {
        }

        public bool IsMuted() => false;
    }
}
