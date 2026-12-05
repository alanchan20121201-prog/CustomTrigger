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

        using TestArea runArea = new("m2-run-limit");
        runArea.Settings.RunLimitMinutes = 1;
        DateTimeOffset start = DateTimeOffset.Now;
        int nowCalls = 0;
        RuleExecutionService runLimited = NewPathExecution(runArea, ImmediateRunner(),
            () => Interlocked.Increment(ref nowCalls) <= 2 ? start : start.AddMinutes(2));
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
