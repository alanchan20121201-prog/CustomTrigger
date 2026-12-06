using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomTrigger.Actions;
using CustomTrigger.Editing;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;

namespace CustomTrigger.Tests;

internal static partial class Program
{
    private static int _passed;
    private static int _failed;
    private static int _deferredForeground;
    private static string? _testFilter;
    private static readonly List<string> Failures = [];

    [STAThread]
    private static async Task<int> Main()
    {
        bool headless = Environment.GetCommandLineArgs()
            .Any(argument => argument.Equals("--headless", StringComparison.OrdinalIgnoreCase));
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        string[] arguments = Environment.GetCommandLineArgs();
        int filterIndex = Array.FindIndex(arguments, argument =>
            argument.Equals("--only", StringComparison.OrdinalIgnoreCase));
        if (filterIndex >= 0 && filterIndex + 1 < arguments.Length)
        {
            _testFilter = arguments[filterIndex + 1];
        }
        int captureAudit = Array.FindIndex(arguments, argument =>
            argument.Equals("--verify-rc7-captures", StringComparison.OrdinalIgnoreCase));
        if (captureAudit < 0)
        {
            captureAudit = Array.FindIndex(arguments, argument =>
                argument.Equals("--verify-rc8-captures", StringComparison.OrdinalIgnoreCase));
        }
        if (captureAudit >= 0)
        {
            if (captureAudit + 1 >= arguments.Length)
            {
                Console.WriteLine("FAIL  packaged capture audit requires a directory.");
                return 1;
            }
            try
            {
                int count = VerifyRc7CaptureDirectory(arguments[captureAudit + 1]);
                Console.WriteLine(
                    $"PASS  packaged captures: {count} images, zero stray insertion lines");
                return 0;
            }
            catch (Exception exception)
            {
                Console.WriteLine("FAIL  RC7 packaged captures: " + exception.Message);
                return 1;
            }
        }
        int lockProbeIndex = Array.FindIndex(arguments, argument =>
            argument.Equals("--session-lock-probe", StringComparison.OrdinalIgnoreCase));
        if (lockProbeIndex >= 0)
        {
            if (lockProbeIndex + 1 >= arguments.Length)
            {
                Console.WriteLine("FAIL  --session-lock-probe requires an output path.");
                return 1;
            }
            return RunSessionLockProbe(arguments[lockProbeIndex + 1],
                arguments.Any(argument => argument.Equals("--lock-workstation",
                    StringComparison.OrdinalIgnoreCase)));
        }
        await RunAsync("version metadata", TestVersionMetadataAsync);
        await RunAsync("rules v1 actions migration", TestRulesMigrationAsync);
        await RunAsync("corrupt rules backup recovery", TestCorruptRecoveryAsync);
        await RunAsync("settings migration and defaults", TestSettingsMigrationAsync);
        await RunAsync("atomic UTF-8 v2 writes", TestAtomicWriteAsync);
        await RunAsync("privacy masking", TestPrivacyAsync);
        await RunAsync("argument boundary without shell", TestArgumentsAsync);
        await RunAsync("validation and ordering", TestValidationAsync);
        await RunAsync("manual execution uses rule trigger type", TestManualExecutionUsesRuleTriggerAsync);
        await RunAsync("stop / continue / first failure", TestFailurePoliciesAsync);
        await RunAsync("15-second contract timeout path", TestTimeoutAsync);
        await RunAsync("single-flight busy", TestSingleFlightAsync);
        await RunAsync("global action serialization", TestGlobalSerializationAsync);
        await RunAsync("time missed without catch-up", TestMissedAsync);
        await RunAsync("time once per day persisted across restart", TestTimeRunPersistenceAsync);
        await RunAsync("timestamp toggle in log", TestTimestampToggleAsync);
        await RunAsync("JSONL rotation at 5 MB", TestLogRotationAsync);
        await RunAsync("router cooldown and busy", TestRouterBusyAsync);
        await RunAsync("hotkey canonical matching", TestHotkeyRouterAsync);
        await RunAsync("tray End command routing", TestTrayEndCommandAsync);
        await RunAsync("template count and requirements", TestTemplatesAsync);
        await RunAsync("M15 semantic tokens and 10-block layout", TestM15TokensAndLayoutAsync);
        await RunAsync("M15 collapsed-by-default and expansion memory", TestM15CollapseAsync);
        await RunAsync("M15 insertion positions and ordering", TestM15InsertionAsync);
        await RunAsync("M15 plus-panel search and templates", TestM15PlusPanelAsync);
        await RunAsync("M15-A31 trigger parameter chip contract", TestM15A31Async);
        await RunAsync("M15-A39 to A43 typography and numeric columns", TestM15A39ToA43Async);
        await RunAsync("M15-A32 to A38 adaptive block geometry", TestM15A32ToA38Async);
        await RunAsync("M15-A44 to A45 keyboard movement and undo", TestM15A44ToA45Async);
        await RunAsync("M15-A46 non-virtualized UIA and scrolling", TestM15A46Async);
        await RunAsync("M15-A47 to A57 polish and microinteractions", TestM15A47ToA57Async);
        await RunAsync("M15 accessibility names and responsive layout", TestM15AccessibilityAsync);
        await RunAsync("M15 history row/filter model", TestM15HistoryAsync);
        await RunAsync("M15 headless window construction", TestM15HeadlessWindowConstructionAsync);
        await RunAsync("M15-A01 fresh data functional empty state", TestM15A01Async);
        await RunAsync("M15-A21 delete last rule returns to empty state", TestM15A21Async);
        await RunAsync("M15-A25 blank editor guidance", TestM15A25Async);
        await RunAsync("M15 regression save/run gating before trigger", TestM15GatingAsync);
        await RunAsync("RC4 22-item design remediation", TestRc4AuditContractsAsync);
        await RunAsync("RC5 visual, event-routing, and UIA contracts", TestRc5AuditContractsAsync);
        await RunAsync("RC7 insertion-marker and focus lifecycle", TestRc7InsertionMarkerLifecycleAsync);
        await RunAsync("RC7 eight-capture stray-line regression", TestRc7OffscreenCaptureRegressionAsync);
        await RunAsync("RC8 instance isolation and deterministic expansion", TestRc8InstanceStateIsolationAsync);
        await RunAsync("RC8 deferred expansion and marker layout", TestRc8DeferredExpansionAndLayoutAsync);
        await RunAsync("RC9 row, hit-target, field, tooltip, and token contracts", TestRc9LayoutAndAccessibilityAsync);
        await RunAsync("RC9 depth-five insertion, reveal, and focus recovery", TestRc9DepthAndFocusAsync);
        await RunAsync("RC9 16-DIP outer-frame child indentation", TestRc9OuterFrameIndentAsync);
        await RunAsync("RC10 A32 measured chip width and overflow", TestRc10A32ChipWidthAsync);
        await RunAsync("RC10 A45 five-level focus and container events", TestRc10FocusAndContainerEventsAsync);
        await RunAsync("RC10 A46 rule-card peers and keyboard navigation", TestRc10MainRuleCardsAsync);
        await RunAsync("RC11 A46 production rule-list peer", TestRc11MainRuleCardPeerProductionAsync);
        await RunAsync("RC12 D-M15-04 overflow title-slot isolation", TestRc12OverflowTitleSlotAsync);
        await RunAsync("RC13 selected frame and category stripe", TestRc13SelectedFrameAndStripeAsync);
        if (headless)
        {
            Console.WriteLine("SKIP  M1 WPF smoke (--headless: foreground UI tests are deferred)");
            _deferredForeground++;
        }
        else
        {
            await RunAsync("M1 empty-state WPF smoke", TestM15UiSmokeAsync);
        }
        await RunAsync("built EXE RT_MANIFEST PerMonitorV2", TestBuiltExeManifestAsync);
        await RunAsync("no network/telemetry source paths", TestNoNetworkCodeAsync);
        await RunAsync("V-001 drag insertion", TestV001Async);
        await RunAsync("V-002 drag into container", TestV002Async);
        await RunAsync("V-003 nesting limit", TestV003Async);
        await RunAsync("V-004 drag-out delete and cancel", TestV004Async);
        await RunAsync("V-005 duplicate block", TestV005Async);
        await RunAsync("V-006 keyboard editor model", TestV006Async);
        await RunAsync("V-007 inline parameter summary", TestV007Async);
        await RunAsync("V-008 validation location", TestV008Async);
        await RunAsync("V-009 undo and redo", TestV009Async);
        await RunAsync("V-010 invalid trigger drop", TestV010Async);
        await RunAsync("V-011 block limit", TestV011Async);
        await RunAsync("V-012 palette search and disabled script", TestV012Async);
        await RunAsync("V-013 five runnable templates", TestV013Async);
        await RunAsync("V-014 open folder and file", TestV014Async);
        await RunAsync("V-015 program arguments", TestV015Async);
        await RunAsync("V-016 notification", TestV016Async);
        await RunAsync("V-017 lock confirmation timeout", TestV017Async);
        await RunAsync("V-018 mute restore and unmute", TestV018Async);
        await RunAsync("V-019 file copy modes", TestV019Async);
        await RunAsync("V-020 UTF-8 append", TestV020Async);
        await RunAsync("V-021 clipboard privacy", TestV021Async);
        await RunAsync("V-022 dialog result", TestV022Async);
        await RunAsync("V-023 five-second wait", TestV023Async);
        await RunAsync("V-024 repeat", TestV024Async);
        await RunAsync("V-025 for each context", TestV025Async);
        await RunAsync("V-026 conditional branches", TestV026Async);
        await RunAsync("V-027 menu branches and timeout", TestV027Async);
        await RunAsync("V-028 stopped is not failure", TestV028Async);
        await RunAsync("V-029 skip-current-iteration final semantics", TestV029Async);
        await RunAsync("V-030 terminal action placement", TestV030Async);
        await RunAsync("V-031 v2 to v3 migration", TestV031Async);
        await RunAsync("V-032 migration rollback", TestV032Async);
        await RunAsync("V-033 unknown block safety", TestV033Async);
        await RunAsync("V-056 power confirmation", TestV056Async);
        await RunAsync("V-057 power placement", TestV057Async);
        await RunAsync("V-058 deterministic drag model", TestV058Async);
        await RunAsync("V-059 sensitive log redaction", TestV059Async);
        await RunAsync("M2 schema, eight trigger types, and validation", TestM2SchemaAndTriggerValidationAsync);
        await RunAsync("M2 trigger state and checkpoint persistence", TestM2PersistenceAsync);
        await RunAsync("M2 checkpoint recovery matrix", TestM2RecoveryMatrixAsync);
        await RunAsync("M2 three-run concurrency and FIFO mutex", TestM2ConcurrencyAndFifoAsync);
        await RunAsync("M2 trigger state machines", TestM2TriggerStateMachinesAsync);
        await RunAsync("M2 paired trigger transitions", TestM2PairedTriggerTransitionsAsync);
        await RunAsync("M2 V-051 production idle start-end-start",
            TestM2IdleWatcherSegmentsAsync);
        await RunAsync("M2 V-052 / D-M2-06 OpenInputDesktop mapping and unknown retry",
            TestM2LockProbeUnknownRetryAsync);
        await RunAsync("M2d V-051 application idle lifecycle",
            TestM2dIdleApplicationLifecycleAsync);
        await RunAsync("M2d idle dispatch failure isolation",
            TestM2dIdleDispatchFailureIsolationAsync);
        await RunAsync("M2 run/block limits, cancellation, and expiry", TestM2LimitsCancellationAndExpiryAsync);
        await RunAsync("M2 editor, UIA, and Debug-hook contracts", TestM2UiAndReleaseContractsAsync);
        await RunAsync("M2 Release test-control isolation", TestM2ReleaseIsolationAsync);
        await RunAsync("M2 run-start cancellation routing", TestM2RunStartCancellationRoutingAsync);
        await RunAsync("M2 folder watcher five-second debounce", TestM2FolderDebounceAsync);
        await RunAsync("M3 variables, magic values, and missing-variable errors",
            TestM3VariablesAndMagicAsync);
        await RunAsync("M3 data block pipeline (list to item to notify)", TestM3DataPipelineAsync);
        await RunAsync("M3 type errors stop the block chain", TestM3TypeErrorsAsync);
        await RunAsync("M3 for-each item and index magic values", TestM3LoopMagicAsync);
        await RunAsync("M3 regex to count pipeline", TestM3RegexChainAsync);
        await RunAsync("M3 validation for variables, limits, and regex", TestM3ValidationAsync);
        await RunAsync("M4 script execution with consent", TestM4ScriptExecutionAsync);
        await RunAsync("M4 script without consent is refused", TestM4ScriptRefusalWithoutConsentAsync);
        await RunAsync("M4 ctrule import keeps rules disabled", TestM4ImportDisablesAsync);

        Console.WriteLine();
        Console.WriteLine($"AUTOMATED TESTS: {_passed} passed, {_failed} failed, " +
                          $"{_deferredForeground} deferred foreground");
        foreach (string failure in Failures)
        {
            Console.WriteLine("FAILED: " + failure);
        }
        return _failed == 0 ? 0 : 1;
    }

    private static async Task RunAsync(string name, Func<Task> test)
    {
        if (_testFilter is not null &&
            !name.Contains(_testFilter, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            await test();
            _passed++;
            Console.WriteLine($"PASS  {name}");
        }
        catch (Exception exception)
        {
            _failed++;
            Failures.Add($"{name}: {exception.Message}");
            Console.WriteLine($"FAIL  {name}");
            Console.WriteLine(exception);
            Console.WriteLine("      " + exception.Message.Replace(Environment.NewLine, Environment.NewLine + "      "));
        }
    }

    private static Task TestVersionMetadataAsync()
    {
        string root = FindProjectRoot();
        string projectText = File.ReadAllText(Path.Combine(root, "src", "CustomTrigger", "CustomTrigger.csproj"));
        Equal("net10.0-windows", Extract(projectText, "TargetFramework"));
        Equal("1.3.0", Extract(projectText, "Version"));
        Equal("1.3.0", Extract(projectText, "FileVersion"));
        Equal("1.3.0", Extract(projectText, "AssemblyVersion"));
        Equal("false", Extract(projectText, "PublishTrimmed"));
        Equal("false", Extract(projectText, "PublishSingleFile"));
        True(projectText.Contains("<UseWPF>true</UseWPF>", StringComparison.Ordinal), "UseWPF must be enabled.");
        True(projectText.Contains("<UseWindowsForms>true</UseWindowsForms>", StringComparison.Ordinal),
            "NotifyIcon requires WinForms.");
        return Task.CompletedTask;
    }

    private static int RunSessionLockProbe(string outputPath, bool lockWorkstation)
    {
        string path = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SessionLockProbe probe = new();
        SessionLockObservation before = probe.Probe();
        bool? lockRequestSucceeded = null;
        int lockRequestError = 0;
        SessionLockObservation after = before;
        if (lockWorkstation)
        {
            lockRequestSucceeded = NativeMethods.LockWorkStation();
            lockRequestError = Marshal.GetLastWin32Error();
            Thread.Sleep(4000);
            after = probe.Probe();
        }

        JsonObject document = new()
        {
            ["schema"] = "customtrigger.rc-m2d.session-lock-probe.v1",
            ["timestamp"] = DateTimeOffset.Now.ToString("O"),
            ["method"] = "OpenInputDesktop + GetLastError only",
            ["before"] = LockObservationJson(before),
            ["lockRequestSucceeded"] = lockRequestSucceeded,
            ["lockRequestError"] = lockRequestSucceeded is null ? null : lockRequestError,
            ["after"] = LockObservationJson(after)
        };
        AtomicJsonStore.WriteUtf8NoBom(path,
            document.ToJsonString(JsonDefaults.Options) + Environment.NewLine);
        Console.WriteLine($"BEFORE state={before.State} raw={before.RawResult}");
        if (lockWorkstation)
        {
            Console.WriteLine(
                $"LOCK request={lockRequestSucceeded.ToString()?.ToLowerInvariant()} " +
                $"error={lockRequestError}");
            Console.WriteLine($"AFTER state={after.State} raw={after.RawResult}");
            return after.State == "locked" ? 0 : 2;
        }
        return before.State == "unlocked" ? 0 : 2;
    }

    private static JsonObject LockObservationJson(SessionLockObservation observation) =>
        new()
        {
            ["state"] = observation.State,
            ["rawWin32Result"] = observation.RawResult,
            ["desktopHandle"] = $"0x{observation.DesktopHandle.ToInt64():X16}",
            ["errorCode"] = observation.ErrorCode,
            ["closeSucceeded"] = observation.CloseSucceeded
        };

    private static async Task TestRulesMigrationAsync()
    {
        using TestArea area = new();
        string rulesJson = """
        {
          "version": 1,
          "rules": [
            {
              "id": "r_legacy",
              "name": "Legacy",
              "icon": "usb",
              "enabled": true,
              "trigger": { "type": "usb", "params": {}, "cooldownSeconds": 30 },
              "actions": [
                {
                  "id": "a1",
                  "type": "notify",
                  "params": { "title": "Legacy", "body": "Migrated" },
                  "rollback": "unsupported"
                }
              ]
            }
          ]
        }
        """;
        AtomicJsonStore.WriteUtf8NoBom(area.Paths.RulesFile, rulesJson);
        RuleRepository repository = new(area.Paths);
        RuleLoadResult result = repository.Load();
        True(result.Migrated, "Migration should be reported.");
        Equal(1, result.Document.Rules.Count);
        Equal(1, result.Document.Rules[0].Steps.Count);
        Equal(OnErrorPolicies.Stop, result.Document.Rules[0].Steps[0].OnError);
        Equal(3, result.Document.SchemaVersion);
        True(File.Exists(result.MigrationBackupPath), "Migration backup must exist.");
        JsonObject rewritten = JsonNode.Parse(File.ReadAllText(area.Paths.RulesFile))!.AsObject();
        True(!rewritten["rules"]![0]!.AsObject().ContainsKey("actions"), "actions must be replaced.");
        True(rewritten["rules"]![0]!.AsObject().ContainsKey("blocks"), "blocks must be written.");
        True(!rewritten["rules"]![0]!.AsObject().ContainsKey("steps"), "steps must be replaced.");
        RunRecord run = await NewExecution(area, ImmediateRunner())
            .ExecuteAsync(result.Document.Rules[0], TestEvent(RuleTypes.Usb));
        Equal(RunResults.Ok, run.Result);
    }

    private static Task TestCorruptRecoveryAsync()
    {
        using TestArea area = new();
        RuleRepository repository = new(area.Paths);
        RulesDocument good = RuleRepository.CreateDefaultDocument();
        good.Rules.Add(MinimalRule("r_good"));
        repository.Save(good);
        repository.Save(good);
        File.WriteAllText(area.Paths.RulesFile, "{ definitely not json");

        RuleLoadResult result = repository.Load();
        True(result.Notice is not null, "Corruption notice should be produced.");
        True(result.Notice!.UsedLastGoodBackup, "Last-good backup should be used.");
        Equal("r_good", result.Document.Rules.Single().Id);
        True(Directory.EnumerateFiles(area.Paths.DataDirectory, "rules.json.bak-*").Any(),
            "Corrupt original should be renamed as .bak-time.");
        True(File.Exists(area.Paths.RulesFile), "rules.json should be rebuilt.");
        return Task.CompletedTask;
    }

    private static Task TestSettingsMigrationAsync()
    {
        using TestArea area = new("settings-migration");
        string legacy = """
        {
          "version": 1,
          "startWithWindows": false,
          "minimizeToTray": true,
          "confirmLockAndMute": true,
          "logTimestamp": true
        }
        """;
        AtomicJsonStore.WriteUtf8NoBom(area.Paths.SettingsFile, legacy);
        SettingsLoadResult result = new SettingsRepository(area.Paths).Load();
        True(result.Migrated, "settings v1 migration should be reported.");
        True(result.Settings.ConfirmLock, "confirmLock should migrate true.");
        True(result.Settings.ConfirmMute, "confirmMute should migrate true.");
        True(result.Settings.LogTimestamp, "timestamp default/migration should be true.");
        True(!result.Settings.StartWithWindows, "startWithWindows default must be false.");
        Equal(30, result.Settings.LogRetentionDays);
        Equal(200, result.Settings.HistoryLimit);
        return Task.CompletedTask;
    }

    private static Task TestAtomicWriteAsync()
    {
        using TestArea area = new();
        RuleRepository repository = new(area.Paths);
        RulesDocument document = RuleRepository.CreateDefaultDocument();
        document.Rules.Add(MinimalRule("r_atomic"));
        repository.Save(document);
        byte[] bytes = File.ReadAllBytes(area.Paths.RulesFile);
        True(bytes.Length > 3 && !(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF),
            "JSON must be UTF-8 without BOM.");
        True(!File.Exists(area.Paths.RulesFile + ".tmp"), "Temporary file must be atomically renamed.");
        using JsonDocument json = JsonDocument.Parse(bytes);
        Equal(3, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Equal(3, json.RootElement.GetProperty("version").GetInt32());
        return Task.CompletedTask;
    }

    private static Task TestPrivacyAsync()
    {
        Equal("Com***", PrivacyMasker.MaskSsid("CompanyWiFi"));
        Equal("***", PrivacyMasker.MaskSsid("Wi"));
        Equal("報表", PrivacyMasker.MaskPath(@"D:\專案\2026\報表"));
        Equal("<已遮罩；共 2 個參數>", PrivacyMasker.MaskArguments(2));
        StepDefinition run = new()
        {
            Type = RuleTypes.RunProgram,
            Params = new JsonObject
            {
                ["path"] = @"C:\Secret\Folder\tool.exe",
                ["args"] = "[\"password=abc\",\"token=xyz\"]"
            }
        };
        string summary = PrivacyMasker.BuildStepSummary(run);
        True(summary.Contains("tool.exe", StringComparison.Ordinal), "Executable leaf may be shown.");
        True(!summary.Contains(@"C:\Secret\Folder", StringComparison.Ordinal), "Full path must not leak.");
        True(!summary.Contains("abc", StringComparison.Ordinal) && !summary.Contains("xyz", StringComparison.Ordinal),
            "Arguments must be masked.");
        return Task.CompletedTask;
    }

    private static Task TestArgumentsAsync()
    {
        string[] arguments = ["plain value", "a&b", "x|y", "a>b", "q\"quoted\"", "%PATH%"];
        ProcessStartInfo info = ProgramStartInfoFactory.Create(@"C:\Windows\notepad.exe",
            JsonSerializer.Serialize(arguments), @"C:\Windows");
        True(!info.UseShellExecute, "UseShellExecute must be false.");
        Equal(@"C:\Windows\notepad.exe", info.FileName);
        Equal(6, info.ArgumentList.Count);
        for (int index = 0; index < arguments.Length; index++)
        {
            Equal(arguments[index], info.ArgumentList[index]);
        }
        return Task.CompletedTask;
    }

    private static Task TestValidationAsync()
    {
        Rule rule = MinimalRule("r_validate");
        True(RuleValidator.Validate(rule).IsValid, "Minimal rule should validate.");
        while (rule.Steps.Count <= 100)
        {
            rule.Steps.Add(NotifyStep($"s{rule.Steps.Count + 1}"));
        }
        True(!RuleValidator.Validate(rule).IsValid, "More than 100 blocks must be rejected.");
        while (rule.Steps.Count > 5)
        {
            rule.Steps.RemoveAt(rule.Steps.Count - 1);
        }
        rule.Steps.Insert(0, new StepDefinition
        {
            Id = "lock",
            Type = RuleTypes.LockScreen,
            Params = new JsonObject(),
            OnError = OnErrorPolicies.Stop
        });
        True(RuleValidator.MoveLockStepLast(rule), "Lock step should move.");
        Equal(RuleTypes.LockScreen, rule.Steps[^1].Type);

        Rule wifi = MinimalRule("r_wifi");
        wifi.Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Wifi,
            Params = new JsonObject { ["ssids"] = "" }
        };
        True(!RuleValidator.Validate(wifi).IsValid, "Wi-Fi without SSID must be rejected.");
        wifi.Trigger.Params["ssids"] = "Company";
        True(RuleValidator.Validate(wifi).IsValid, "Wi-Fi with SSID should validate.");

        Rule hotkey = MinimalRule("r_hotkey");
        hotkey.Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Hotkey,
            Params = new JsonObject { ["combination"] = "Ctrl+T" }
        };
        True(!HotkeyGesture.TryParse("Ctrl+T", out _, out _), "Single modifier hotkey must fail.");
        True(HotkeyGesture.TryParse("Ctrl+Alt+T", out HotkeyGesture? gesture, out _) &&
             gesture!.Canonical == "Ctrl+Alt+T", "Valid hotkey must canonicalize.");
        hotkey.Trigger.Params["combination"] = "Alt+Shift+F2";
        True(RuleValidator.Validate(hotkey).IsValid, "Function-key hotkey should validate.");

        Rule time = MinimalRule("r_time");
        time.Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Time,
            Params = new JsonObject
            {
                ["time"] = "20:30",
                ["weekdays"] = new JsonArray()
            }
        };
        True(!RuleValidator.Validate(time).IsValid, "An explicit empty weekday list must be rejected.");

        Rule shell = MinimalRule("r_shell");
        shell.Steps[0] = new StepDefinition
        {
            Id = "s_shell",
            Type = RuleTypes.RunProgram,
            Params = new JsonObject { ["path"] = @"C:\Windows\System32\cmd.exe" }
        };
        True(!RuleValidator.Validate(shell).IsValid, "cmd.exe must be rejected.");
        shell.Steps[0].Params["path"] = "notepad.exe";
        True(!RuleValidator.Validate(shell).IsValid, "Relative executable paths must be rejected.");
        return Task.CompletedTask;
    }

    private static async Task TestFailurePoliciesAsync()
    {
        using TestArea area = new();
        int calls = 0;
        ScriptedActionRunner runner = new((step, _) =>
        {
            calls++;
            return Task.FromResult(step.Id == "s2"
                ? ActionExecutionResult.Failed("path_not_found", "missing")
                : ActionExecutionResult.Ok());
        });
        RuleExecutionService service = NewExecution(area, runner);
        Rule rule = ThreeStepRule("r_stop");
        RunRecord stopResult = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Partial, stopResult.Result);
        Equal(1, stopResult.CompletedSteps);
        Equal(2, stopResult.Steps.Count);
        Equal(2, calls);

        calls = 0;
        Rule continued = ThreeStepRule("r_continue");
        continued.Steps[1].OnError = OnErrorPolicies.Continue;
        RunRecord continueResult = await service.ExecuteAsync(continued, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Partial, continueResult.Result);
        Equal(2, continueResult.CompletedSteps);
        Equal(3, continueResult.Steps.Count);
        Equal(3, calls);

        calls = 0;
        Rule first = ThreeStepRule("r_first");
        first.Steps[0].Id = "s2";
        RunRecord firstFailed = await service.ExecuteAsync(first, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Failed, firstFailed.Result);
        Equal(0, firstFailed.CompletedSteps);
        Equal(1, firstFailed.Steps.Count);
    }

    private static async Task TestManualExecutionUsesRuleTriggerAsync()
    {
        using TestArea area = new();
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        Rule usbRule = MinimalRule("r_manual_usb");

        RunRecord result = await service.ExecuteManualAsync(usbRule);

        Equal(RuleTypes.Usb, result.Trigger);
        Equal("manual", result.Source);
        string logFile = Directory.GetFiles(area.Paths.LogsDirectory, "*.jsonl").Single();
        using JsonDocument logEntry = JsonDocument.Parse(File.ReadLines(logFile).Single());
        Equal(usbRule.Id, logEntry.RootElement.GetProperty("ruleId").GetString());
        Equal(RuleTypes.Usb, logEntry.RootElement.GetProperty("trigger").GetString());
        Equal("manual", logEntry.RootElement.GetProperty("source").GetString());
    }

    private static async Task TestTimeoutAsync()
    {
        using TestArea area = new();
        ScriptedActionRunner runner = new(async (_, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return ActionExecutionResult.Ok();
        });
        Equal(TimeSpan.FromSeconds(15), NewExecution(area, runner).StepTimeout);
        RuleExecutionService service = NewExecution(area, runner, TimeSpan.FromMilliseconds(80));
        Rule rule = MinimalRule("r_timeout");
        RunRecord result = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Time));
        Equal(RunResults.Failed, result.Result);
        Equal("timeout", result.Steps.Single().ErrorCode);
        True(result.Steps.Single().DurationMs >= 60, "Timeout duration should be observed.");
    }

    private static async Task TestSingleFlightAsync()
    {
        using TestArea area = new();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedActionRunner runner = new(async (_, _) =>
        {
            await release.Task;
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService service = NewExecution(area, runner);
        Rule rule = MinimalRule("r_busy");
        Task<RunRecord> first = service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        await Task.Delay(80);
        RunRecord second = await service.ExecuteAsync(rule, TestEvent(RuleTypes.Usb));
        Equal(RunResults.Skipped, second.Result);
        Equal("busy", second.SkippedReason);
        release.SetResult();
        RunRecord firstResult = await first;
        Equal(RunResults.Ok, firstResult.Result);
    }

    private static async Task TestGlobalSerializationAsync()
    {
        using TestArea area = new();
        int active = 0;
        int maxActive = 0;
        ScriptedActionRunner runner = new(async (_, _) =>
        {
            int current = Interlocked.Increment(ref active);
            UpdateMaximum(ref maxActive, current);
            await Task.Delay(80);
            Interlocked.Decrement(ref active);
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService service = NewExecution(area, runner);
        Task<RunRecord> first = service.ExecuteAsync(MinimalRule("r_a"), TestEvent(RuleTypes.Usb));
        Task<RunRecord> second = service.ExecuteAsync(MinimalRule("r_b"), TestEvent(RuleTypes.Wifi));
        await Task.WhenAll(first, second);
        Equal(1, maxActive);
    }

    private static Task TestMissedAsync()
    {
        using TestArea area = new();
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        Rule rule = new()
        {
            Id = "r_missed",
            Name = "Morning",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Time,
                Params = new JsonObject { ["time"] = "07:00" }
            },
            Steps = [NotifyStep()]
        };
        DateTimeOffset discovered = new(2026, 12, 5, 7, 3, 0, TimeSpan.FromHours(8));
        RunRecord record = service.RecordMissed(rule, new DateOnly(2026, 12, 5), "07:00", discovered);
        Equal(RunResults.Missed, record.Result);
        True(record.Late, "Missed record should be marked late.");
        Equal("missed", record.SkippedReason);
        Equal(0, record.Steps.Count);
        True(area.LogStore.HasMissed("r_missed", new DateOnly(2026, 12, 5), "07:00"),
            "Missed event should prevent duplicate missed records.");
        return Task.CompletedTask;
    }

    private static async Task TestTimestampToggleAsync()
    {
        using TestArea area = new();
        area.Settings.LogTimestamp = false;
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        await service.ExecuteAsync(MinimalRule("r_no_ts"), TestEvent(RuleTypes.Usb));
        string logFile = Directory.GetFiles(area.Paths.LogsDirectory, "*.jsonl").Single();
        string line = File.ReadLines(logFile).Last();
        True(!line.Contains("\"ts\"", StringComparison.Ordinal),
            "ts field must be omitted when timestamp logging is disabled.");
    }

    private static async Task TestTimeRunPersistenceAsync()
    {
        using TestArea area = new();
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        Rule rule = new()
        {
            Id = "r_daily",
            Name = "Daily",
            Enabled = true,
            Trigger = new TriggerDefinition
            {
                Type = RuleTypes.Time,
                Params = new JsonObject { ["time"] = "09:15" }
            },
            Steps = [NotifyStep()]
        };
        DateTimeOffset scheduledAt = new(2026, 12, 5, 9, 15, 0, TimeSpan.FromHours(8));
        await service.ExecuteAsync(rule, new TriggerEvent
        {
            TriggerType = RuleTypes.Time,
            Source = RuleTypes.Time,
            DeduplicationKey = "2026-12-05T09:15",
            Data = new JsonObject { ["time"] = "09:15" },
            ScheduledAt = scheduledAt.ToString("O"),
            DiscoveredAt = scheduledAt.AddSeconds(1)
        });
        True(area.LogStore.HasTimeRun("r_daily", new DateOnly(2026, 12, 5), "09:15"),
            "A completed daily run must be detected after a restart.");
        True(!area.LogStore.HasTimeRun("r_daily", new DateOnly(2026, 12, 6), "09:15"),
            "The next day must remain eligible.");
    }

    private static async Task TestLogRotationAsync()
    {
        using TestArea area = new();
        string current = Path.Combine(area.Paths.LogsDirectory, $"{DateTime.Now:yyyy-MM}.jsonl");
        using (FileStream filler = new(current, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            filler.SetLength(5L * 1024 * 1024 + 1);
        }
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        await service.ExecuteAsync(MinimalRule("r_rotate"), TestEvent(RuleTypes.Usb));
        string rotated = Path.Combine(area.Paths.LogsDirectory, "trigger.1.log");
        True(File.Exists(rotated), "The full current JSONL file should rotate to trigger.1.log.");
        True(new FileInfo(rotated).Length > 5L * 1024 * 1024, "Rotated file should retain the full log.");
        string currentLine = File.ReadLines(current).Last();
        using JsonDocument parsed = JsonDocument.Parse(currentLine);
        Equal("r_rotate", parsed.RootElement.GetProperty("ruleId").GetString());
    }

    private static async Task TestRouterBusyAsync()
    {
        using TestArea area = new();
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScriptedActionRunner runner = new(async (_, _) =>
        {
            await release.Task;
            return ActionExecutionResult.Ok();
        });
        RuleExecutionService service = NewExecution(area, runner);
        Rule rule = MinimalRule("r_router");
        rule.Trigger.CooldownSeconds = 1;
        TriggerRouter router = new(() => [rule], service);
        TriggerEvent firstEvent = TestEvent(RuleTypes.Usb, "D|one");
        Task<IReadOnlyList<RunRecord>> first = router.DispatchAsync(firstEvent);
        await Task.Delay(600);
        IReadOnlyList<RunRecord> second = await router.DispatchAsync(TestEvent(RuleTypes.Usb, "D|two"));
        Equal(1, second.Count);
        Equal("busy", second[0].SkippedReason);
        release.SetResult();
        await first;
    }

    private static async Task TestHotkeyRouterAsync()
    {
        using TestArea area = new();
        RuleExecutionService service = NewExecution(area, ImmediateRunner());
        Rule rule = MinimalRule("r_hotkey_router");
        rule.Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Hotkey,
            CooldownSeconds = 1,
            Params = new JsonObject { ["combination"] = "Alt+Ctrl+T" }
        };
        TriggerRouter router = new(() => [rule], service);
        IReadOnlyList<RunRecord> records = await router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Hotkey,
            Source = "hotkey",
            DeduplicationKey = "Ctrl+Alt+T",
            Data = new JsonObject { ["combination"] = "Ctrl+Alt+T" }
        });
        Equal(1, records.Count);
        Equal(RunResults.Ok, records[0].Result);
    }

    private static Task TestTrayEndCommandAsync()
    {
        using TrayIconService tray = new();
        bool exitRequested = false;
        tray.ExitRequested += (_, _) => exitRequested = true;
        tray.ActivateExitForSmokeTest();
        True(exitRequested, "The tray End item must invoke the exit command.");
        return Task.CompletedTask;
    }

    private static Task TestTemplatesAsync()
    {
        Equal(8, TemplateFactory.All.Count);
        Rule usb = TemplateFactory.CloneTemplate("usb");
        Equal(RuleTypes.Usb, usb.Trigger.Type);
        Equal(2, usb.Steps.Count);
        Rule wifi = TemplateFactory.CloneTemplate("wifi");
        True(RuleValidator.Validate(wifi).IsValid, "Wi-Fi template should be immediately runnable.");
        Rule hotkey = TemplateFactory.CloneTemplate("hotkey");
        Equal(RuleTypes.LockScreen, hotkey.Steps.Single().Type);
        Equal("Ctrl+Alt+L", PrivacyMasker.GetString(hotkey.Trigger.Params, "combination"));
        return Task.CompletedTask;
    }

    private static Task TestM15UiSmokeAsync()
    {
        using TestArea area = new("m15-ui-smoke");
        string appPath = Path.Combine(AppContext.BaseDirectory, "CustomTrigger.exe");
        True(File.Exists(appPath), "The real WPF application must be present beside the test executable.");

        ProcessStartInfo startInfo = new(appPath)
        {
            UseShellExecute = false,
            WorkingDirectory = AppContext.BaseDirectory
        };
        startInfo.ArgumentList.Add("--empty-state-smoke-test");
        startInfo.ArgumentList.Add("--config");
        startInfo.ArgumentList.Add(area.Paths.DataDirectory);

        using Process process = Process.Start(startInfo) ??
                                throw new InvalidOperationException("The empty-state smoke process did not start.");
        if (!process.WaitForExit(15000))
        {
            process.Kill(entireProcessTree: true);
            throw new InvalidOperationException("The empty-state smoke process did not exit within 15 seconds.");
        }

        string failurePath = Path.Combine(area.Paths.DataDirectory,
            "m15-empty-state-smoke-failed.txt");
        if (File.Exists(failurePath))
        {
            throw new InvalidOperationException(File.ReadAllText(failurePath).Trim());
        }
        Equal(0, process.ExitCode);

        string markerPath = Path.Combine(area.Paths.DataDirectory, "m15-empty-state-smoke.json");
        True(File.Exists(markerPath), "The WPF empty-state smoke did not write its evidence marker.");
        using JsonDocument evidence = JsonDocument.Parse(File.ReadAllText(markerPath));
        JsonElement root = evidence.RootElement;
        Equal(0, root.GetProperty("freshRuleCount").GetInt32());
        Equal(1, root.GetProperty("startupWindowCount").GetInt32());
        True(!root.GetProperty("autoEditorOpened").GetBoolean(),
            "First launch must not open an editor automatically.");
        True(root.GetProperty("functionalEmptyState").GetBoolean(),
            "The title, explanation, and primary action must be visible.");
        Equal(0, root.GetProperty("existingTemplateEntryCount").GetInt32());
        True(root.GetProperty("blankTriggerSelected").GetBoolean(),
            "New rules must start without a trigger.");
        Equal(0, root.GetProperty("blankBlockCount").GetInt32());
        True(root.GetProperty("blankHintVisible").GetBoolean(),
            "The blank editor must show its one-line hint.");
        True(!root.GetProperty("saveEnabledBeforeTrigger").GetBoolean(),
            "Save must be disabled before trigger selection.");
        True(!root.GetProperty("testEnabledBeforeTrigger").GetBoolean(),
            "Run must be disabled before trigger selection.");
        True(!root.GetProperty("addEnabledBeforeTrigger").GetBoolean(),
            "The bottom add row must be disabled before trigger selection.");
        True(root.GetProperty("saveEnabledAfterTrigger").GetBoolean() &&
             root.GetProperty("testEnabledAfterTrigger").GetBoolean() &&
             root.GetProperty("addEnabledAfterTrigger").GetBoolean(),
            "Selecting a trigger must enable save, run, and add.");
        True(root.GetProperty("deletingLastRuleRestoredEmpty").GetBoolean(),
            "Deleting the final rule must restore the functional empty state.");
        True(root.GetProperty("emptyAfterReload").GetBoolean(),
            "The empty state must survive a repository reload.");
        Console.WriteLine(
            $"      WPF fresh=0; autoEditor=false; templates={root.GetProperty("existingTemplateEntryCount").GetInt32()}; " +
            "gating=false/false/false before and true/true/true after; delete-last restored empty");
        return Task.CompletedTask;
    }

    private static Task TestNoNetworkCodeAsync()
    {
        string root = FindProjectRoot();
        string[] forbidden =
        [
            "System.Net.Http", "HttpClient", "WebRequest", "TcpClient", "UdpClient",
            "WebSocket", "System.Net.Sockets"
        ];
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs",
                     SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbidden)
            {
                True(!text.Contains(token, StringComparison.Ordinal),
                    $"{Path.GetFileName(file)} contains forbidden network token {token}.");
            }
        }
        return Task.CompletedTask;
    }

    private static RuleExecutionService NewExecution(TestArea area, IStepActionRunner runner,
        TimeSpan? timeout = null)
    {
        return new RuleExecutionService(runner, new AllowConfirmationService(), area.LogStore, area.Settings)
        {
            StepInterval = TimeSpan.FromMilliseconds(5),
            StepTimeout = timeout ?? TimeSpan.FromSeconds(15),
            ConfirmationTimeout = TimeSpan.FromMilliseconds(150)
        };
    }

    private static ScriptedActionRunner ImmediateRunner() =>
        new((_, _) => Task.FromResult(ActionExecutionResult.Ok()));

    private static TriggerEvent TestEvent(string type, string key = "test") => new()
    {
        TriggerType = type,
        Source = $"{type}:test",
        DeduplicationKey = key
    };

    private static Rule MinimalRule(string id) => new()
    {
        Id = id,
        Name = id,
        Enabled = true,
        Trigger = new TriggerDefinition
        {
            Type = RuleTypes.Usb,
            CooldownSeconds = 30,
            Params = new JsonObject { ["volumeLabel"] = "", ["driveLetter"] = "" }
        },
        Steps = [NotifyStep()]
    };

    private static Rule ThreeStepRule(string id)
    {
        Rule rule = MinimalRule(id);
        rule.Steps =
        [
            NotifyStep("s1"),
            NotifyStep("s2"),
            NotifyStep("s3")
        ];
        return rule;
    }

    private static StepDefinition NotifyStep(string id = "s1") => new()
    {
        Id = id,
        Type = RuleTypes.Notify,
        Params = new JsonObject { ["title"] = "CustomTrigger", ["body"] = "test" },
        OnError = OnErrorPolicies.Stop
    };

    private static void UpdateMaximum(ref int target, int candidate)
    {
        int current;
        do
        {
            current = Volatile.Read(ref target);
            if (current >= candidate)
            {
                return;
            }
        } while (Interlocked.CompareExchange(ref target, candidate, current) != current);
    }

    private static void True(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    private static string Extract(string text, string name)
    {
        string open = $"<{name}>";
        int start = text.IndexOf(open, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidOperationException($"Missing <{name}>.");
        }
        start += open.Length;
        int end = text.IndexOf($"</{name}>", start, StringComparison.Ordinal);
        return text[start..end];
    }

    private static string FindProjectRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DESIGN.md")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Project root was not found.");
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    private sealed class ScriptedActionRunner(
        Func<StepDefinition, CancellationToken, Task<ActionExecutionResult>> action) : IStepActionRunner
    {
        public Task<ActionExecutionResult> ExecuteAsync(StepDefinition step, CancellationToken cancellationToken) =>
            action(step, cancellationToken);
    }

    private sealed class TestArea : IDisposable
    {
        private static readonly string SuiteRoot = Path.Combine(Path.GetTempPath(),
            "CustomTrigger.Tests", $"{Environment.ProcessId}-{Guid.NewGuid():N}");
        private readonly string _root;

        public TestArea(string name = "test")
        {
            _root = Path.Combine(SuiteRoot, $"{name}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_root);
            Paths = AppPaths.FromArgs([], _root);
            Paths.EnsureDirectories();
            Settings = new SettingsModel();
            LogStore = new RunLogStore(Paths, Settings);
        }

        public AppPaths Paths { get; }
        public SettingsModel Settings { get; }
        public RunLogStore LogStore { get; }

        public void Dispose()
        {
            if (!Directory.Exists(_root))
            {
                return;
            }

            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Delete(_root, recursive: true);
                    return;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    if (attempt >= 19)
                    {
                        throw;
                    }
                    Thread.Sleep(50);
                }
            }
        }
    }
}
