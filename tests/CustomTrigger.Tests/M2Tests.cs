using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;
using WpfButton = System.Windows.Controls.Button;
using WpfMenuItem = System.Windows.Controls.MenuItem;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static async Task TestM2SchemaAndTriggerValidationAsync()
    {
        string root = FindProjectRoot();
        RulesDocument document = RuleRepository.CreateDefaultDocument();
        Equal(3, document.SchemaVersion);
        Equal(13, RuleTypes.TriggerTypes.Length);
        Equal(8, RuleTypes.TriggerTypes.Except(
            [RuleTypes.Usb, RuleTypes.Wifi, RuleTypes.Time, RuleTypes.App, RuleTypes.Hotkey]).Count());
        Rule cloneSource = MinimalRule("r_expired_clone");
        cloneSource.ExpiredAt = DateTimeOffset.Parse("2026-12-31T18:00:00+08:00");
        Equal(cloneSource.ExpiredAt, cloneSource.Clone().ExpiredAt);

        string rules = JsonSerializer.Serialize(document, JsonDefaults.Options);
        using JsonDocument parsed = JsonDocument.Parse(rules);
        Equal(3, parsed.RootElement.GetProperty("schemaVersion").GetInt32());

        Rule process = MinimalRule("r_process");
        process.Trigger = Trigger(RuleTypes.ProcessStart,
            new JsonObject { ["processName"] = "notepad.exe" }, 60);
        True(RuleValidator.Validate(process).IsValid, "processStart trigger should validate.");
        Rule boot = MinimalRule("r_boot");
        boot.Trigger = Trigger(RuleTypes.Boot, new JsonObject { ["delaySeconds"] = 30 }, 0);
        True(RuleValidator.Validate(boot).IsValid, "boot trigger should validate.");
        Rule idle = MinimalRule("r_idle");
        idle.Trigger = Trigger(RuleTypes.Idle,
            new JsonObject { ["mode"] = "start", ["thresholdMinutes"] = 10 }, 60);
        True(RuleValidator.Validate(idle).IsValid, "idle trigger should validate.");
        Rule session = MinimalRule("r_session");
        session.Trigger = Trigger(RuleTypes.SessionLock, new JsonObject { ["mode"] = "lock" }, 60);
        True(RuleValidator.Validate(session).IsValid, "sessionLock trigger should validate.");
        Rule audio = MinimalRule("r_audio");
        audio.Trigger = Trigger(RuleTypes.AudioDevice,
            new JsonObject { ["mode"] = "connect" }, 60);
        True(RuleValidator.Validate(audio).IsValid, "audioDevice trigger should validate.");
        Rule power = MinimalRule("r_power_source");
        power.Trigger = Trigger(RuleTypes.PowerSource, new JsonObject { ["mode"] = "battery" }, 60);
        True(RuleValidator.Validate(power).IsValid, "powerSource trigger should validate.");

        using TestArea folderArea = new("m2-folder-validation");
        Rule folder = MinimalRule("r_folder");
        folder.Trigger = Trigger(RuleTypes.FolderChange, new JsonObject
        {
            ["path"] = folderArea.Paths.DataDirectory,
            ["filter"] = "*.*",
            ["includeSubdirectories"] = false,
            ["events"] = new JsonArray("created", "changed", "deleted", "renamed")
        }, 30);
        True(RuleValidator.Validate(folder).IsValid, "folderChange trigger should validate.");
        Rule fourthFolder = folder.Clone();
        fourthFolder.Id = "r_folder_4";
        True(!RuleValidator.Validate(fourthFolder,
            siblingRules: [folder, folder.Clone(), folder.Clone()]).IsValid,
            "The fourth enabled folder trigger must be rejected.");

        Rule weekly = MinimalRule("r_weekly");
        weekly.Trigger = Trigger(RuleTypes.Time, new JsonObject
        {
            ["mode"] = "weekly",
            ["time"] = "18:00",
            ["weekdays"] = new JsonArray(5)
        }, 0);
        True(RuleValidator.Validate(weekly).IsValid, "weekly time trigger should validate.");
        Rule once = MinimalRule("r_once");
        once.Trigger = Trigger(RuleTypes.Time, new JsonObject
        {
            ["mode"] = "once",
            ["time"] = "18:00",
            ["date"] = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd")
        }, 0);
        True(RuleValidator.Validate(once).IsValid, "once time trigger should validate.");

        Rule unknown = MinimalRule("r_unknown_m2");
        unknown.Trigger.Type = "futureTrigger";
        ValidationResult unknownResult = RuleValidator.Validate(unknown);
        True(!unknownResult.IsValid, "Unknown trigger types must be rejected.");
        True(unknownResult.Errors.Any(error => error.Contains("含新版觸發器", StringComparison.Ordinal)),
            "Unknown trigger must use the M1.5 read-only state.");

        string editor = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        foreach (string type in RuleTypes.TriggerTypes.Skip(5))
        {
            True(editor.Contains($"RuleTypes.{TriggerConstantName(type)}", StringComparison.Ordinal),
                $"Editor does not expose {type}.");
        }
        True(editor.Contains("第 1 列", StringComparison.Ordinal),
            "Trigger row UIA name must include its row.");
        True(editor.Contains("AutomationLiveSetting.Polite", StringComparison.Ordinal),
            "Trigger validation/search errors must be a live region.");
        await Task.CompletedTask;
    }

    private static Task TestM2PersistenceAsync()
    {
        using TestArea area = new("m2-persistence");
        TriggerStateStore state = new(area.Paths);
        state.Update("r_one", value =>
        {
            value.LastTimeKey = "time:2026-12-31T18:00";
            value.IdlePhase = "idle";
            value.LastBootId = "2026-12-31T10:00Z";
            value.LastPowerSource = "battery";
        });
        string statePath = area.Paths.TriggersStateFile;
        True(File.Exists(statePath), "data/state/triggers.json must exist.");
        True(!Directory.EnumerateFiles(area.Paths.StateDirectory, "*.tmp",
            SearchOption.AllDirectories).Any(), "Trigger state must use rename, not leave .tmp files.");
        TriggerStateStore reloaded = new(area.Paths);
        Equal("time:2026-12-31T18:00", reloaded.Get("r_one").LastTimeKey);
        reloaded.Remove(["r_two"]);
        Equal(0, reloaded.Snapshot().Count);

        Rule rule = MinimalRule("r_checkpoint");
        RunCheckpointStore checkpoints = new(area.Paths);
        RunCheckpoint checkpoint = new()
        {
            RunId = "run_m2_checkpoint",
            RuleId = rule.Id,
            RuleName = rule.Name,
            RuleHash = RuleHash.Compute(rule),
            State = "waiting",
            Stack = [new CheckpointFrame { SequenceKind = "root", Index = 0, Remaining = 1 }],
            WaitingBlockId = "wait",
            DueAtUtc = DateTimeOffset.UtcNow.AddMinutes(1),
            StartedAt = DateTimeOffset.Now,
            TriggerType = RuleTypes.Usb,
            Source = RuleTypes.Usb
        };
        checkpoints.Save(checkpoint);
        True(checkpoints.TryLoad(checkpoint.RunId, out RunCheckpoint? loaded), "Checkpoint must load.");
        Equal("wait", loaded!.WaitingBlockId);
        Equal("root", loaded.Stack.Single().SequenceKind);
        True(!Directory.EnumerateFiles(area.Paths.RunsDirectory, "*.tmp").Any(),
            "Checkpoint write must not leave .tmp files.");

        Rule volatileChange = rule.Clone();
        volatileChange.LastRunAt = DateTimeOffset.Now;
        volatileChange.LastResult = RunResults.Ok;
        volatileChange.ExpiredAt = DateTimeOffset.Now;
        Equal(RuleHash.Compute(rule), RuleHash.Compute(volatileChange));
        volatileChange.Name = "Changed";
        True(RuleHash.Compute(rule) != RuleHash.Compute(volatileChange),
            "Rule hash must include the immutable rule content.");

        File.WriteAllText(checkpoints.PathFor("run_truncated"), "{ \"runId\":");
        True(!checkpoints.TryLoad("run_truncated", out _),
            "A truncated checkpoint must fail closed.");
        True(Directory.EnumerateFiles(area.Paths.RunsDirectory, "*.corrupt-*").Any(),
            "A corrupt checkpoint must be quarantined.");
        return Task.CompletedTask;
    }

    private static async Task TestM2RecoveryMatrixAsync()
    {
        using TestArea area = new("m2-recovery");
        area.Settings.MaxParallelRunning = 3;
        Rule rule = MinimalRule("r_resume");
        rule.Steps = [NotifyStep("after_wait")];
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        RunCheckpointStore store = new(area.Paths);
        CheckpointRecoveryService recovery = new(store);

        RunCheckpoint waiting = RecoveryCheckpoint(rule, "run_waiting", "waiting");
        waiting.DueAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        waiting.Stack = [new CheckpointFrame
        {
            SequenceKind = "root",
            Index = -1,
            Remaining = 1
        }];
        store.Save(waiting);
        Task<RunRecord>[] waitingTasks = recovery.StartRecovery([rule], execution, true).ToArray();
        Equal(1, waitingTasks.Length);
        RunRecord resumed = await waitingTasks[0];
        Equal(RunResults.Ok, resumed.Result);
        Equal(1, resumed.ResumeCount);
        True(!File.Exists(store.PathFor(waiting.RunId)),
            "Completed resumed run checkpoint must be deleted.");

        foreach (string state in new[] { "queued", "running", "inAction", "prompting" })
        {
            RunCheckpoint checkpoint = RecoveryCheckpoint(rule, $"run_{state}", state);
            store.Save(checkpoint);
            recovery.StartRecovery([rule], execution, true);
            RunRecord interrupted = area.LogStore.ReadRecent(20)
                .Single(record => record.RunId == checkpoint.RunId);
            Equal(RunResults.Interrupted, interrupted.Result);
            Equal(0, interrupted.Steps.Count);
        }

        RunCheckpoint disabled = RecoveryCheckpoint(rule, "run_disabled", "waiting");
        store.Save(disabled);
        recovery.StartRecovery([rule], execution, resumeWaitingOnStart: false);
        Equal(RunResults.Interrupted,
            area.LogStore.ReadRecent(20).Single(record => record.RunId == disabled.RunId).Result);

        RunCheckpoint changed = RecoveryCheckpoint(rule, "run_changed", "waiting");
        changed.RuleHash = "sha256:changed";
        store.Save(changed);
        recovery.StartRecovery([rule], execution, true);
        Equal("rule_changed", area.LogStore.ReadRecent(20)
            .Single(record => record.RunId == changed.RunId).SkippedReason);
    }

    private static async Task TestM2ConcurrencyAndFifoAsync()
    {
        using TestArea area = new("m2-concurrency");
        area.Settings.MaxParallelRunning = 3;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int active = 0;
        int maximum = 0;
        ScriptedActionRunner runner = new(async (_, token) =>
        {
            int current = Interlocked.Increment(ref active);
            UpdateMaximum(ref maximum, current);
            try
            {
                await release.Task.WaitAsync(token);
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService execution = NewPathExecution(area, runner);
        Rule[] rules =
        [
            MinimalRule("r_parallel_1"),
            MinimalRule("r_parallel_2"),
            MinimalRule("r_parallel_3")
        ];
        TriggerRouter router = new(() => rules, execution);
        Task<IReadOnlyList<RunRecord>> dispatch = router.DispatchAsync(TestEvent(RuleTypes.Usb));
        for (int attempt = 0; attempt < 100 && Volatile.Read(ref active) < 3; attempt++)
        {
            await Task.Delay(10);
        }
        Equal(3, Volatile.Read(ref active));
        release.TrySetResult();
        IReadOnlyList<RunRecord> results = await dispatch;
        Equal(3, results.Count);
        True(results.All(record => record.Result == RunResults.Ok), "All three runs must complete.");
        Equal(3, maximum);

        using TestArea fifoArea = new("m2-fifo");
        int fifoActive = 0;
        int fifoMaximum = 0;
        ScriptedActionRunner fifoRunner = new(async (_, _) =>
        {
            int current = Interlocked.Increment(ref fifoActive);
            UpdateMaximum(ref fifoMaximum, current);
            await Task.Delay(40);
            Interlocked.Decrement(ref fifoActive);
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService fifoExecution = NewPathExecution(fifoArea, fifoRunner);
        Rule lockA = MinimalRule("r_lock_a");
        lockA.Steps = [new StepDefinition
        {
            Id = "lock_a",
            Type = RuleTypes.LockScreen,
            Params = new JsonObject()
        }];
        Rule lockB = lockA.Clone();
        lockB.Id = "r_lock_b";
        TriggerRouter fifoRouter = new(() => [lockA, lockB], fifoExecution);
        await fifoRouter.DispatchAsync(TestEvent(RuleTypes.Usb));
        Equal(1, fifoMaximum);
    }

    private static async Task TestM2TriggerStateMachinesAsync()
    {
        using TestArea area = new("m2-trigger-state");
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        TriggerStateStore state = new(area.Paths);
        Rule[] triggerRules = TriggerRules();
        triggerRules.Single(rule => rule.Id == "r_folder").Trigger.Params["path"] =
            area.Paths.DataDirectory;
        TriggerRouter router = new(() => triggerRules, execution, stateStore: state);

        await router.DispatchAsync(ProcessEvent(RuleTypes.ProcessStart, "notepad.exe"));
        await router.DispatchAsync(ProcessEvent(RuleTypes.ProcessStop, "notepad.exe"));
        await router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Boot,
            Source = RuleTypes.Boot,
            DeduplicationKey = "boot-a",
            TargetRuleId = "r_boot"
        });
        await router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Boot,
            Source = RuleTypes.Boot,
            DeduplicationKey = "boot-a",
            TargetRuleId = "r_boot"
        });
        await router.DispatchAsync(StateEvent(RuleTypes.Idle, "r_idle", "phase", "idle"));
        await router.DispatchAsync(StateEvent(RuleTypes.Idle, "r_idle", "phase", "active"));
        await router.DispatchAsync(StateEvent(RuleTypes.SessionLock, "r_session", "state", "locked"));
        await router.DispatchAsync(StateEvent(RuleTypes.SessionLock, "r_session", "state", "unlocked"));
        await router.DispatchAsync(StateEvent(RuleTypes.AudioDevice, "r_audio", "transition", "connect",
            ("deviceId", "audio-a")));
        await router.DispatchAsync(StateEvent(RuleTypes.AudioDevice, "r_audio", "transition", "disconnect",
            ("deviceId", "audio-a")));
        await router.DispatchAsync(StateEvent(RuleTypes.PowerSource, "r_power_source", "source", "battery"));
        await router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.FolderChange,
            Source = RuleTypes.FolderChange,
            DeduplicationKey = "folder-a",
            TargetRuleId = "r_folder",
            Data = new JsonObject
            {
                ["path"] = area.Paths.DataDirectory,
                ["event"] = "created"
            }
        });

        IReadOnlyList<RunRecord> records = area.LogStore.ReadRecent(50)
            .Where(record => record.Result == RunResults.Ok).ToList();
        True(records.Any(record => record.Trigger == RuleTypes.ProcessStart),
            "Process start transition was not routed.");
        True(records.Any(record => record.Trigger == RuleTypes.ProcessStop),
            "Process stop transition was not routed.");
        Equal(1, records.Count(record => record.Trigger == RuleTypes.Boot));
        True(records.Any(record => record.Trigger == RuleTypes.Idle &&
                                   record.Result == RunResults.Ok),
            "Idle phase transition was not routed.");
        True(records.Any(record => record.Trigger == RuleTypes.SessionLock),
            "Session lock transition was not routed.");
        True(records.Any(record => record.Trigger == RuleTypes.AudioDevice),
            "Audio device transition was not routed.");
        True(records.Any(record => record.Trigger == RuleTypes.PowerSource),
            "Power source transition was not routed.");
        True(records.Any(record => record.Trigger == RuleTypes.FolderChange),
            "Folder transition was not routed.");

        DateTimeOffset now = DateTimeOffset.Now;
        Rule weekly = MinimalRule("r_weekly_live");
        weekly.Trigger = Trigger(RuleTypes.Time, new JsonObject
        {
            ["mode"] = "weekly",
            ["time"] = now.ToString("HH:mm"),
            ["weekdays"] = new JsonArray((int)now.DayOfWeek)
        }, 0);
        weekly.Steps = [NotifyStep("weekly_live")];
        TriggerStateStore weeklyState = new(area.Paths);
        ClockProvider clock = new(null);
        TriggerRouter timeRouter = new(() => [weekly], execution, stateStore: weeklyState);
        TimeWatcher time = new(() => [weekly], timeRouter, execution, area.LogStore,
            weeklyState, clock);
        time.Start();
        for (int attempt = 0; attempt < 60; attempt++)
        {
            if (area.LogStore.ReadRecent(100).Any(record => record.RuleId == weekly.Id))
            {
                break;
            }
            await Task.Delay(50);
        }
        time.Dispose();
        Equal(1, area.LogStore.ReadRecent(100).Count(record => record.RuleId == weekly.Id));
    }

    private static async Task TestM2PairedTriggerTransitionsAsync()
    {
        using TestArea area = new("m2-paired-transitions");
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        TriggerStateStore state = new(area.Paths);
        Rule idleStart = RuleWithTrigger("r_idle_start", RuleTypes.Idle,
            new JsonObject { ["mode"] = "start", ["thresholdMinutes"] = 10 }, 0);
        Rule idleEnd = RuleWithTrigger("r_idle_end", RuleTypes.Idle,
            new JsonObject { ["mode"] = "end", ["thresholdMinutes"] = 10 }, 0);
        Rule lockRule = RuleWithTrigger("r_lock_rule", RuleTypes.SessionLock,
            new JsonObject { ["mode"] = "lock" }, 0);
        Rule unlockRule = RuleWithTrigger("r_unlock_rule", RuleTypes.SessionLock,
            new JsonObject { ["mode"] = "unlock" }, 0);
        Rule acRule = RuleWithTrigger("r_power_ac", RuleTypes.PowerSource,
            new JsonObject { ["mode"] = "ac" }, 0);
        Rule batteryRule = RuleWithTrigger("r_power_battery", RuleTypes.PowerSource,
            new JsonObject { ["mode"] = "battery" }, 0);
        Rule[] rules = [idleStart, idleEnd, lockRule, unlockRule, acRule, batteryRule];
        TriggerRouter router = new(() => rules, execution, stateStore: state);
        FakeEnvironmentStateProbe probe = new()
        {
            Idle = TimeSpan.Zero,
            Power = "ac",
            Lock = "locked"
        };
        using EnvironmentTriggerWatcher watcher =
            new(() => rules, router, state, probe);
        watcher.Start();

        Equal("locked", state.SessionLockState);
        Equal("locked", state.Get(lockRule.Id).LastLockState);
        Equal("locked", state.Get(unlockRule.Id).LastLockState);
        Equal(0, area.LogStore.ReadRecent(100).Count);

        await watcher.ObserveSessionStateAsync("unlocked");
        await watcher.ObserveSessionStateAsync("locked");
        await watcher.ObserveSessionStateAsync("locked");
        await watcher.ObserveIdlePhaseAsync(10, "idle");
        await watcher.ObserveIdlePhaseAsync(10, "active");
        await watcher.ObserveIdlePhaseAsync(10, "idle");
        await watcher.ObservePowerSourceAsync("battery");
        await watcher.ObservePowerSourceAsync("ac");

        IReadOnlyList<RunRecord> records = area.LogStore.ReadRecent(100);
        Equal(1, records.Count(record => record.RuleId == unlockRule.Id));
        Equal(1, records.Count(record => record.RuleId == lockRule.Id));
        Equal(2, records.Count(record => record.RuleId == idleStart.Id));
        Equal(1, records.Count(record => record.RuleId == idleEnd.Id));
        Equal(1, records.Count(record => record.RuleId == batteryRule.Id));
        Equal(1, records.Count(record => record.RuleId == acRule.Id));
        True(records.All(record => record.Result == RunResults.Ok),
            "Every paired transition should execute its matching rule.");
        Equal("idle", state.IdlePhase(10));
        Equal("ac", state.PowerSource);
        Equal("locked", state.SessionLockState);
    }

    private static async Task TestM2IdleWatcherSegmentsAsync()
    {
        using TestArea area = new("m2-v051-watcher");
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        TriggerStateStore state = new(area.Paths);
        Rule idleStart = RuleWithTrigger("r_v051_idle_start", RuleTypes.Idle,
            new JsonObject { ["mode"] = "start", ["thresholdMinutes"] = 1 }, 0);
        Rule idleEnd = RuleWithTrigger("r_v051_idle_end", RuleTypes.Idle,
            new JsonObject { ["mode"] = "end" }, 0);
        Rule[] rules = [idleStart, idleEnd];
        TriggerRouter router = new(() => rules, execution, stateStore: state);
        MutableEnvironmentStateProbe probe = new();
        using EnvironmentTriggerWatcher watcher = new(() => rules, router, state, probe);
        watcher.Start();

        Equal("active", state.IdlePhase(1));
        probe.IdleTime = TimeSpan.FromSeconds(66);
        await watcher.ObserveIdleTimeAsync();
        Equal("idle", state.IdlePhase(1));
        Equal(1, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == idleStart.Id && record.Result == RunResults.Ok));
        Equal(0, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == idleEnd.Id));

        probe.IdleTime = TimeSpan.FromSeconds(6);
        await watcher.ObserveIdleTimeAsync();
        Equal("active", state.IdlePhase(1));
        Equal(1, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == idleEnd.Id && record.Result == RunResults.Ok));

        probe.IdleTime = TimeSpan.FromSeconds(66);
        await watcher.ObserveIdleTimeAsync();
        Equal("idle", state.IdlePhase(1));
        Equal(2, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == idleStart.Id && record.Result == RunResults.Ok));
        Console.WriteLine(
            "      V-051 watcher sequence: idle-start=1, idle-end=1, idle-start=2; " +
            "canonical: active -> idle -> active -> idle");

        using TestArea endOnlyArea = new("m2-v051-end-only");
        RuleExecutionService endOnlyExecution =
            NewPathExecution(endOnlyArea, ImmediateRunner());
        TriggerStateStore endOnlyState = new(endOnlyArea.Paths);
        Rule endOnly = RuleWithTrigger("r_v051_end_only", RuleTypes.Idle,
            new JsonObject { ["mode"] = "end" }, 0);
        Rule[] endOnlyRules = [endOnly];
        TriggerRouter endOnlyRouter =
            new(() => endOnlyRules, endOnlyExecution, stateStore: endOnlyState);
        MutableEnvironmentStateProbe endOnlyProbe = new();
        using EnvironmentTriggerWatcher endOnlyWatcher =
            new(() => endOnlyRules, endOnlyRouter, endOnlyState, endOnlyProbe);
        endOnlyWatcher.Start();

        endOnlyProbe.IdleTime = TimeSpan.FromSeconds(66);
        await endOnlyWatcher.ObserveIdleTimeAsync();
        Equal("idle", endOnlyState.IdlePhase(1));
        Equal(0, endOnlyArea.LogStore.ReadRecent(20).Count);
        endOnlyProbe.IdleTime = TimeSpan.FromSeconds(6);
        await endOnlyWatcher.ObserveIdleTimeAsync();
        Equal("active", endOnlyState.IdlePhase(1));
        Equal(1, endOnlyArea.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == endOnly.Id && record.Result == RunResults.Ok));
        Console.WriteLine(
            "      V-051 thresholdless end-only: canonical idle/active advanced " +
            "without a start rule; idle-end action executed once");
    }

    private static async Task TestM2LockProbeUnknownRetryAsync()
    {
        int closeCalls = 0;
        SessionLockProbe successProbe = new(
            () => new DesktopOpenObservation(new IntPtr(42), 0),
            _ =>
            {
                closeCalls++;
                return true;
            });
        SessionLockObservation success = successProbe.Probe();
        Equal("unlocked", success.State);
        Equal(1, closeCalls);

        SessionLockProbe accessDeniedProbe = new(
            () => new DesktopOpenObservation(IntPtr.Zero, 5),
            _ => false);
        Equal("locked", accessDeniedProbe.Probe().State);

        SessionLockProbe unknownProbe = new(
            () => new DesktopOpenObservation(IntPtr.Zero, 87),
            _ => false);
        SessionLockObservation unknown = unknownProbe.Probe();
        Equal("unknown", unknown.State);
        Equal(87, unknown.ErrorCode);

        using TestArea area = new("m2-d-m2-06-lock-retry");
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        TriggerStateStore state = new(area.Paths);
        Rule lockRule = RuleWithTrigger("r_dm206_lock", RuleTypes.SessionLock,
            new JsonObject { ["mode"] = "lock" }, 0);
        Rule unlockRule = RuleWithTrigger("r_dm206_unlock", RuleTypes.SessionLock,
            new JsonObject { ["mode"] = "unlock" }, 0);
        Rule[] rules = [lockRule, unlockRule];
        TriggerRouter router = new(() => rules, execution, stateStore: state);
        MutableEnvironmentStateProbe sequencedProbe = new() { SessionLockState = "unknown" };
        using EnvironmentTriggerWatcher watcher =
            new(() => rules, router, state, sequencedProbe);

        watcher.Start();
        Equal("unlocked", state.SessionLockState);
        Equal(0, area.LogStore.ReadRecent(20).Count);
        int initialProbeCalls = sequencedProbe.LockProbeCalls;

        await watcher.ObserveCurrentSessionLockStateAsync();
        Equal("unlocked", state.SessionLockState);
        Equal(0, area.LogStore.ReadRecent(20).Count);
        Equal(initialProbeCalls + 1, sequencedProbe.LockProbeCalls);

        await watcher.ObserveSessionStateAsync("locked");
        Equal("locked", state.SessionLockState);
        sequencedProbe.SessionLockState = "unknown";
        await watcher.ObserveCurrentSessionLockStateAsync();
        Equal("locked", state.SessionLockState);
        Equal(0, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == unlockRule.Id));
        sequencedProbe.SessionLockState = "unlocked";
        await watcher.ObserveCurrentSessionLockStateAsync();
        Equal(1, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == lockRule.Id && record.Result == RunResults.Ok));
        Equal(1, area.LogStore.ReadRecent(20).Count(record =>
            record.RuleId == unlockRule.Id && record.Result == RunResults.Ok));
        Equal("unlocked", state.SessionLockState);
        Console.WriteLine(
            "      D-M2-06 mapping: handle=unlocked, error 5=locked, error 87=unknown; " +
            "unknown retried without action; lock/unlock actions=1/1");
    }

    private static async Task TestM2LimitsCancellationAndExpiryAsync()
    {
        using TestArea area = new("m2-limits");
        area.Settings.BlockLimit = 2;
        RuleExecutionService blockLimited = NewPathExecution(area, ImmediateRunner());
        Rule tooMany = MinimalRule("r_block_limit");
        tooMany.Steps = [NotifyStep("a"), NotifyStep("b"), NotifyStep("c")];
        RunRecord blocked = await blockLimited.ExecuteAsync(tooMany, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Stopped, blocked.Result);
        Equal("block_limit", blocked.SkippedReason);

        using TestArea loopArea = new("m2-loop-limit");
        loopArea.Settings.BlockLimit = 50;
        int loopActions = 0;
        ScriptedActionRunner loopRunner = new((_, _) =>
        {
            Interlocked.Increment(ref loopActions);
            return Task.FromResult(ActionExecutionResult.Ok());
        });
        RuleExecutionService loopLimited = NewPathExecution(loopArea, loopRunner);
        Rule loopRule = MinimalRule("r_loop_limit");
        loopRule.Steps =
        [
            new StepDefinition
            {
                Id = "repeat_100",
                Type = RuleTypes.Repeat,
                Params = new JsonObject { ["count"] = 100 },
                Body = [NotifyStep("loop_body")]
            }
        ];
        RunRecord loopStopped = await loopLimited.ExecuteAsync(loopRule,
            TestEvent(RuleTypes.Usb));
        Equal(RunResults.Stopped, loopStopped.Result);
        Equal("block_limit", loopStopped.SkippedReason);
        Equal(50, loopStopped.ExecutedBlocks);
        Equal(49, loopActions);

        Rule resumedLoopRule = MinimalRule("r_resumed_loop_limit");
        resumedLoopRule.Steps = [NotifyStep("after_resume")];
        RunCheckpoint resumedCheckpoint = RecoveryCheckpoint(
            resumedLoopRule, "run_resumed_loop_limit", "waiting");
        resumedCheckpoint.ExecutedBlocks = 50;
        resumedCheckpoint.DueAtUtc = DateTimeOffset.UtcNow.AddSeconds(-1);
        resumedCheckpoint.Stack =
        [
            new CheckpointFrame
            {
                SequenceKind = "root",
                Index = -1,
                Remaining = 1
            }
        ];
        RunCheckpointStore resumedStore = new(loopArea.Paths);
        resumedStore.Save(resumedCheckpoint);
        RunRecord resumedLoop = await loopLimited.ResumeFromCheckpointAsync(
            resumedLoopRule, resumedCheckpoint);
        Equal(RunResults.Stopped, resumedLoop.Result);
        Equal("block_limit", resumedLoop.SkippedReason);
        Equal(50, resumedLoop.ExecutedBlocks);
        Equal(49, loopActions);

        using TestArea runArea = new("m2-run-limit");
        runArea.Settings.RunLimitMinutes = 0;
        DateTimeOffset start = DateTimeOffset.Now;
        int nowCalls = 0;
        RuleExecutionService runLimited = NewPathExecution(runArea, ImmediateRunner(),
            () => start.AddMilliseconds(Interlocked.Increment(ref nowCalls)));
        RunRecord timeLimited = await runLimited.ExecuteAsync(MinimalRule("r_run_limit"),
            TestEvent(RuleTypes.Usb));
        Equal(RunResults.Stopped, timeLimited.Result);
        Equal("run_limit", timeLimited.SkippedReason);

        using TestArea cancelArea = new("m2-cancel");
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedActionRunner cancelRunner = new(async (_, token) =>
        {
            running.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService cancelExecution = NewPathExecution(cancelArea, cancelRunner);
        Rule cancellable = MinimalRule("r_cancel");
        Task<RunRecord> cancelTask = cancelExecution.ExecuteAsync(cancellable,
            TestEvent(RuleTypes.Usb));
        await running.Task.WaitAsync(TimeSpan.FromSeconds(2));
        string runId = cancelExecution.ActiveRunId(cancellable.Id) ??
                       throw new InvalidOperationException("Active run id was not exposed.");
        True(cancelExecution.CancelRun(runId), "CancelRun must cancel the active run.");
        Equal(RunResults.Cancelled, (await cancelTask).Result);

        Rule once = MinimalRule("r_once_expired");
        once.Trigger = Trigger(RuleTypes.Time, new JsonObject
        {
            ["mode"] = "once",
            ["time"] = "18:00",
            ["date"] = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd")
        }, 0);
        once.Enabled = false;
        once.ExpiredAt = DateTimeOffset.Now;
        once.Steps = [NotifyStep("once_body")];
        using TestArea repositoryArea = new("m2-expiry-repository");
        RuleRepository repository = new(repositoryArea.Paths);
        RulesDocument document = RuleRepository.CreateDefaultDocument();
        document.Rules.Add(once);
        repository.Save(document);
        Rule loaded = repository.Load().Document.Rules.Single();
        True(loaded.ExpiredAt is not null, "expiredAt must round-trip through rules.json.");
        DateTimeOffset? before = loaded.ExpiredAt;
        loaded.Name = "Volatile";
        loaded.LastResult = RunResults.Ok;
        True(before == loaded.ExpiredAt, "expiredAt must not be synthesized during reads.");
    }

    private static async Task TestM2UiAndReleaseContractsAsync()
    {
        string root = FindProjectRoot();
        string editor = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "RuleEditorWindow.xaml.cs"));
        string main = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger",
            "MainWindow.xaml.cs"));
        foreach (string text in new[]
                 {
                     "程式名稱", "延遲秒數（0 到 600）", "開始閒置", "鎖定", "連接",
                     "接上 AC", "資料夾路徑", "每天", "每週", "一次", "日期（YYYY-MM-DD）"
                 })
        {
            True(editor.Contains(text, StringComparison.Ordinal), $"Missing trigger UI text: {text}");
        }
        True(editor.Contains("OpenFolderDialog", StringComparison.Ordinal),
            "Folder trigger must expose a folder picker.");
        True(editor.Contains("SaveButton.IsEnabled = HasSelectedTrigger && result.IsValid",
                StringComparison.Ordinal),
            "Trigger validation errors must disable save.");
        True(main.Contains("已過期", StringComparison.Ordinal),
            "Expired one-time rules must show the expired card state.");
        True(main.Contains("取消本輪", StringComparison.Ordinal),
            "Rule card must expose cancel current run.");

        string hooks = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger", "Triggers",
            "TestHookRuntime.cs"));
        True(hooks.Contains("#if DEBUG", StringComparison.Ordinal) &&
             hooks.Contains("TestEventPoller", StringComparison.Ordinal),
            "Test event hooks must be Debug-only.");
        True(typeof(TestHookRuntime).GetNestedType("TestEventPoller",
                BindingFlags.NonPublic) is null,
            "The Release assembly must not contain the local event-injection poller.");
        foreach (string watch in new[]
                 {
                     "ProcessWatcher.cs", "EnvironmentTriggerWatcher.cs", "AudioDeviceWatcher.cs",
                     "FolderChangeWatcher.cs"
                 })
        {
            True(File.Exists(Path.Combine(root, "src", "CustomTrigger", "Triggers", watch)),
                $"Missing trigger component {watch}.");
        }
        await Task.CompletedTask;
    }

    private static async Task TestM2ReleaseIsolationAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests",
            "m2-release-isolation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string clockFile = Path.Combine(root, "clock.txt");
            string configFile = Path.Combine(root, "test-config.json");
            await File.WriteAllTextAsync(clockFile, "2031-01-01T10:00:00+08:00");
            await File.WriteAllTextAsync(configFile, """{"blockLimit":1}""");
            AppPaths paths = AppPaths.FromArgs(
            [
                "--test-clock-file", clockFile,
                "--test-config", configFile,
                "--test-hooks",
                "--test-unknown-control", "ignored",
                "--expand-blocks", "b1,b2",
                "--smoke-test",
                "--tray-exit-smoke-test",
                "--old-rule-smoke-test",
                "--drag-acceptance-test",
                "--empty-state-smoke-test"
            ], root);
#if DEBUG
            Equal(Path.GetFullPath(clockFile), paths.TestClockFile);
            True(paths.TestHooksEnabled, "Debug builds must retain local test hooks.");
            True(paths.IsSmokeTest, "Debug builds must retain smoke modes.");
#else
            Equal<string?>(null, paths.TestClockFile);
            Equal<string?>(null, paths.TestConfigFile);
            True(!paths.TestHooksEnabled, "Release must ignore --test-hooks.");
            True(!paths.IsSmokeTest && !paths.IsTrayExitSmokeTest &&
                 !paths.IsOldRuleSmokeTest && !paths.IsDragAcceptanceTest &&
                 !paths.IsEmptyStateSmokeTest,
                "Release must ignore every smoke-test control.");
            Equal(0, paths.EditorExpandedBlockIds.Count);
            ClockProvider clock = new(paths.TestClockFile);
            True(clock.Now.Year != 2031,
                "A 2031 test clock must not affect Release scheduling.");
            SettingsModel isolatedSettings = new();
            TestHookRuntime.ApplyConfig(paths, isolatedSettings);
            Equal(5000, isolatedSettings.BlockLimit);
            True(typeof(TestHookRuntime).GetNestedType("TestEventPoller",
                    BindingFlags.NonPublic) is null,
                "Release must not contain the event-injection poller.");
            Rule weekly = MinimalRule("r_release_2031");
            weekly.Trigger = Trigger(RuleTypes.Time, new JsonObject
            {
                ["mode"] = "weekly",
                ["time"] = "10:00",
                ["weekdays"] = new JsonArray((int)DayOfWeek.Wednesday)
            }, 0);
            using TestArea area = new("m2-release-clock");
            RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
            TriggerStateStore state = new(area.Paths);
            TriggerRouter router = new(() => [weekly], execution, stateStore: state);
            using TimeWatcher watcher = new(() => [weekly], router, execution,
                area.LogStore, state, clock);
            watcher.Start();
            await Task.Delay(500);
            Equal(0, area.LogStore.ReadRecent(10).Count(record =>
                record.RuleId == weekly.Id));
#endif
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Task TestM2RunStartCancellationRoutingAsync()
    {
        using TestArea area = new("m2-run-start-cancel");
        Rule ruleA = MinimalRule("r_cancel_card_tray");
        Rule ruleB = MinimalRule("r_cancel_history");
        Rule ruleC = MinimalRule("r_cancel_all");
        RulesDocument document = RuleRepository.CreateDefaultDocument();
        document.Rules.AddRange([ruleA.Clone(), ruleB.Clone(), ruleC.Clone()]);
        SemaphoreSlim entered = new(0);
        ScriptedActionRunner runner = new(async (_, token) =>
        {
            entered.Release();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService execution = NewPathExecution(area, runner);
        TrayIconService tray = new();
        TriggerRouter router = new(() => document.Rules, execution);
        TriggerCoordinator triggers = new(() => document.Rules, router, execution,
            area.LogStore);
        AppController controller = new(area.Paths, document, area.Settings,
            new RuleRepository(area.Paths), new SettingsRepository(area.Paths),
            execution, triggers, tray);
        controller.ReplaceLogStore(area.LogStore);
        try
        {
            EnsureTestApplication();
            RunOnSta(() =>
            {
                using AppController ownedController = controller;
                using TrayIconService ownedTray = tray;
                MainWindow main = new(controller);
                HistoryWindow history = new(controller);
                Task<RunRecord> cardRun = StartCancellationRun(
                    execution, ruleA, "card-tray");
                True(entered.Wait(TimeSpan.FromSeconds(2)),
                    "The first cancellable action did not start.");
                main.Refresh();
                history.RefreshForTests();
                ScrollableCard card = main.RuleCardsSnapshot.Single(item =>
                    item.Tag as string == ruleA.Id);
                WpfMenuItem? cancelMenu = card.ContextMenu.Items.OfType<WpfMenuItem>()
                    .FirstOrDefault(item => item.Header?.ToString() == "取消本輪");
                True(cancelMenu is not null,
                    "A run-start refresh must add the card cancel-this-run command.");
                controller.SelectRun(execution.ActiveRunId(ruleA.Id) ??
                    throw new InvalidOperationException("Active card run id is missing."));
                True(tray.CancelCurrentLabel == "取消本輪" &&
                     tray.CancelAllLabel != tray.CancelCurrentLabel &&
                     tray.CancelCurrentEnabled && tray.CancelAllEnabled,
                    "The tray must expose distinct current-run and cancel-all commands.");
                tray.ActivateCancelCurrentForSmokeTest();
                RunRecord cancelledCard = cardRun.GetAwaiter().GetResult();
                Equal(RunResults.Cancelled, cancelledCard.Result);

                Task<RunRecord> historyRun = StartCancellationRun(
                    execution, ruleB, "history");
                True(entered.Wait(TimeSpan.FromSeconds(2)),
                    "The history-cancellable action did not start.");
                main.Refresh();
                history.RefreshForTests();
                Equal(1, history.CancellableActiveRunCount);
                WpfButton historyCancel = history.ActiveCancelButtons.Single();
                historyCancel.RaiseEvent(new System.Windows.RoutedEventArgs(WpfButton.ClickEvent));
                RunRecord cancelledHistory = historyRun.GetAwaiter().GetResult();
                Equal(RunResults.Cancelled, cancelledHistory.Result);

                Task<RunRecord> allRun = StartCancellationRun(
                    execution, ruleC, "all");
                True(entered.Wait(TimeSpan.FromSeconds(2)),
                    "The cancel-all action did not start.");
                main.Refresh();
                history.RefreshForTests();
                controller.SelectRun(execution.ActiveRunId(ruleC.Id) ??
                    throw new InvalidOperationException("Active cancel-all run id is missing."));
                tray.ActivateCancelAllForSmokeTest();
                RunRecord cancelledAll = allRun.GetAwaiter().GetResult();
                Equal(RunResults.Cancelled, cancelledAll.Result);
            });
        }
        finally
        {
            controller.ExecutionService.CancelAllRuns();
            controller.Dispose();
            tray.Dispose();
            entered.Dispose();
        }
        return Task.CompletedTask;
    }

    private static Task<RunRecord> StartCancellationRun(RuleExecutionService execution,
        Rule rule, string key) =>
        Task.Run(async () => await execution.ExecuteAsync(rule,
            new TriggerEvent
            {
                TriggerType = RuleTypes.Usb,
                Source = "headless-command-routing",
                DeduplicationKey = key
            }));

    private static async Task TestM2FolderDebounceAsync()
    {
        using TestArea area = new("m2-folder-watch");
        RuleExecutionService execution = NewPathExecution(area, ImmediateRunner());
        Rule folder = MinimalRule("r_folder_debounce");
        folder.Trigger = Trigger(RuleTypes.FolderChange, new JsonObject
        {
            ["path"] = area.Paths.DataDirectory,
            ["filter"] = "*.*",
            ["includeSubdirectories"] = false,
            ["events"] = new JsonArray("created", "changed", "deleted", "renamed")
        }, 30);
        folder.Steps = [NotifyStep("folder_body")];
        TriggerRouter router = new(() => [folder], execution);
        using FolderChangeWatcher watcher = new(() => [folder], router);
        watcher.Start();
        await Task.Delay(250);
        string target = Path.Combine(area.Paths.DataDirectory, "debounce.txt");
        await File.WriteAllTextAsync(target, "one");
        await File.AppendAllTextAsync(target, "two");
        await File.WriteAllTextAsync(target + ".new", "three");
        int runs = 0;
        for (int attempt = 0; attempt < 60; attempt++)
        {
            await Task.Delay(100);
            runs = area.LogStore.ReadRecent(20).Count(record =>
                record.RuleId == folder.Id && record.Result == RunResults.Ok);
            if (runs > 0)
            {
                break;
            }
        }
        Equal(1, runs);
    }

    private static RuleExecutionService NewPathExecution(TestArea area, IStepActionRunner runner,
        Func<DateTimeOffset>? now = null) =>
        new(runner, new AllowConfirmationService(), area.LogStore, area.Settings,
            paths: area.Paths, nowProvider: now)
        {
            StepInterval = TimeSpan.Zero,
            StepTimeout = TimeSpan.FromSeconds(2),
            ConfirmationTimeout = TimeSpan.FromMilliseconds(150)
        };

    private static TriggerDefinition Trigger(string type, JsonObject parameters, int cooldown) => new()
    {
        Type = type,
        Params = parameters,
        CooldownSeconds = cooldown
    };

    private static Rule[] TriggerRules() =>
    [
        RuleWithTrigger("r_process_start", RuleTypes.ProcessStart,
            new JsonObject { ["processName"] = "notepad.exe" }, 60),
        RuleWithTrigger("r_process_stop", RuleTypes.ProcessStop,
            new JsonObject { ["processName"] = "notepad.exe" }, 60),
        RuleWithTrigger("r_boot", RuleTypes.Boot, new JsonObject { ["delaySeconds"] = 0 }, 0),
        RuleWithTrigger("r_idle", RuleTypes.Idle,
            new JsonObject { ["mode"] = "start", ["thresholdMinutes"] = 10 }, 60),
        RuleWithTrigger("r_session", RuleTypes.SessionLock,
            new JsonObject { ["mode"] = "lock" }, 60),
        RuleWithTrigger("r_audio", RuleTypes.AudioDevice,
            new JsonObject { ["mode"] = "connect" }, 60),
        RuleWithTrigger("r_power_source", RuleTypes.PowerSource,
            new JsonObject { ["mode"] = "battery" }, 60),
        RuleWithTrigger("r_folder", RuleTypes.FolderChange, new JsonObject
        {
            ["path"] = Path.Combine(Path.GetTempPath(), "CustomTrigger.Tests"),
            ["filter"] = "*.*",
            ["events"] = new JsonArray("created")
        }, 30)
    ];

    private static Rule RuleWithTrigger(string id, string type, JsonObject parameters, int cooldown)
    {
        Rule rule = MinimalRule(id);
        rule.Trigger = Trigger(type, parameters, cooldown);
        return rule;
    }

    private static TriggerEvent ProcessEvent(string type, string process) => new()
    {
        TriggerType = type,
        Source = type,
        DeduplicationKey = process,
        Data = new JsonObject { ["processName"] = process }
    };

    private static TriggerEvent StateEvent(string type, string ruleId, string key, string value,
        params (string Key, string Value)[] extra)
    {
        JsonObject data = new() { [key] = value };
        foreach ((string extraKey, string extraValue) in extra)
        {
            data[extraKey] = extraValue;
        }
        return new TriggerEvent
        {
            TriggerType = type,
            Source = type,
            TargetRuleId = ruleId,
            DeduplicationKey = $"{ruleId}|{value}|{Guid.NewGuid():N}",
            Data = data
        };
    }

    private static RunCheckpoint RecoveryCheckpoint(Rule rule, string runId, string state) => new()
    {
        RunId = runId,
        RuleId = rule.Id,
        RuleName = rule.Name,
        RuleHash = RuleHash.Compute(rule),
        State = state,
        Stack = [new CheckpointFrame { SequenceKind = "root", Index = 0, Remaining = 1 }],
        WaitingBlockId = "wait",
        DueAtUtc = DateTimeOffset.UtcNow.AddMinutes(1),
        StartedAt = DateTimeOffset.Now,
        TriggerType = RuleTypes.Usb,
        Source = RuleTypes.Usb
    };

    private sealed class FakeEnvironmentStateProbe : IEnvironmentStateProbe
    {
        public DateTimeOffset Now { get; init; } =
            new(2026, 12, 6, 12, 0, 0, TimeSpan.FromHours(8));
        public TimeSpan Idle { get; init; } = TimeSpan.Zero;
        public string Power { get; init; } = "ac";
        public string Lock { get; init; } = "unlocked";
        public string BootId { get; init; } = "2026-12-06T03:00Z";
        public TimeSpan IdleTime => Idle;
        public string PowerSource => Power;
        public SessionLockObservation ObserveSessionLock() =>
            new(Lock, $"fake state={Lock}", IntPtr.Zero, 0, CloseSucceeded: false);
    }

    private sealed class MutableEnvironmentStateProbe : IEnvironmentStateProbe
    {
        public DateTimeOffset Now { get; set; } =
            new(2026, 12, 6, 12, 0, 0, TimeSpan.FromHours(8));
        public TimeSpan IdleTime { get; set; } = TimeSpan.Zero;
        public string PowerSource { get; set; } = "ac";
        public string SessionLockState { get; set; } = "unlocked";
        public int LockProbeCalls { get; private set; }
        public string BootId { get; set; } = "2026-12-06T03:00Z";
        public SessionLockObservation ObserveSessionLock()
        {
            LockProbeCalls++;
            return new SessionLockObservation(SessionLockState,
                $"fake state={SessionLockState}", IntPtr.Zero, 0, CloseSucceeded: false);
        }
    }

    private static string TriggerConstantName(string type) => type switch
    {
        RuleTypes.ProcessStart => "ProcessStart",
        RuleTypes.ProcessStop => "ProcessStop",
        RuleTypes.Boot => "Boot",
        RuleTypes.Idle => "Idle",
        RuleTypes.SessionLock => "SessionLock",
        RuleTypes.AudioDevice => "AudioDevice",
        RuleTypes.PowerSource => "PowerSource",
        RuleTypes.FolderChange => "FolderChange",
        _ => ""
    };
}
