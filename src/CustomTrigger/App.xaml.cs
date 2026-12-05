using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Interop;
using CustomTrigger.Actions;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;

namespace CustomTrigger;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexPrefix = @"Local\CustomTrigger.1.1.0";
    private const string ShowMainWindowEventPrefix =
        @"Local\CustomTrigger.ShowMainWindow.1.1.0";
    private const int RestoreWindowCommand = 9;

    private EventWaitHandle? _showMainWindowEvent;
    private bool _createdShowMainWindowEvent;
    private RegisteredWaitHandle? _showMainWindowWait;
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private AppController? _controller;
    private MainWindow? _mainWindow;
    private RuleEditorWindow? _dragAcceptanceEditor;
    private string? _dragAcceptanceLogPath;
    private TrayIconService? _tray;
    private CoreAudioMuteController? _muteController;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Any(argument => argument.Equals("--version", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(AttachParentProcess);
            Console.Out.WriteLine("CustomTrigger 1.1.0");
            Shutdown(0);
            return;
        }
        string? captureDirectory = ArgumentValue(e.Args, "--capture");
        if (!string.IsNullOrWhiteSpace(captureDirectory))
        {
            string buildCommit = ArgumentValue(e.Args, "--capture-commit") ??
                                 "local-development";
            try
            {
                VisualCaptureService.Capture(captureDirectory, buildCommit);
                File.WriteAllText(Path.Combine(Path.GetFullPath(captureDirectory),
                        "capture-ok.txt"),
                    $"mode=offscreen-render-target-bitmap{Environment.NewLine}" +
                    $"buildCommit={buildCommit}{Environment.NewLine}",
                    new System.Text.UTF8Encoding(false));
                Shutdown(0);
            }
            catch (Exception exception)
            {
                Directory.CreateDirectory(Path.GetFullPath(captureDirectory));
                File.WriteAllText(Path.Combine(Path.GetFullPath(captureDirectory),
                        "capture-failed.txt"),
                    exception + Environment.NewLine,
                    new System.Text.UTF8Encoding(false));
                Shutdown(1);
            }
            return;
        }

        bool trayExitSmoke = e.Args.Any(argument =>
            argument.Equals("--tray-exit-smoke-test", StringComparison.OrdinalIgnoreCase));
        bool oldRuleSmoke = e.Args.Any(argument =>
            argument.Equals("--old-rule-smoke-test", StringComparison.OrdinalIgnoreCase));
        bool dragAcceptance = e.Args.Any(argument =>
            argument.Equals("--drag-acceptance-test", StringComparison.OrdinalIgnoreCase));
        bool emptyStateSmoke = e.Args.Any(argument =>
            argument.Equals("--empty-state-smoke-test", StringComparison.OrdinalIgnoreCase));
        AppPaths paths;
        try
        {
            paths = AppPaths.FromArgs(e.Args, AppContext.BaseDirectory);
            paths.EnsureDirectories();
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                "CustomTrigger 無法啟動，無法建立資料目錄。\n\n" + exception.Message,
                "啟動失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        string instanceScope = InstanceScope(paths.DataDirectory);
        string mutexName = trayExitSmoke
            ? $@"Local\CustomTrigger.TrayExitSmoke.{Environment.ProcessId}.{instanceScope}"
            : oldRuleSmoke
                ? $@"Local\CustomTrigger.OldRuleSmoke.{Environment.ProcessId}.{instanceScope}"
                : dragAcceptance
                    ? $@"Local\CustomTrigger.DragAcceptance.{Environment.ProcessId}.{instanceScope}"
                    : emptyStateSmoke
                        ? $@"Local\CustomTrigger.EmptyStateSmoke.{Environment.ProcessId}.{instanceScope}"
                        : $"{SingleInstanceMutexPrefix}.{instanceScope}";
        string showMainWindowEventName = dragAcceptance
            ? $@"Local\CustomTrigger.ShowDragAcceptance.{Environment.ProcessId}.{instanceScope}"
            : $"{ShowMainWindowEventPrefix}.{instanceScope}";

        try
        {
            _showMainWindowEvent = new EventWaitHandle(
                initialState: false,
                EventResetMode.AutoReset,
                showMainWindowEventName,
                out _createdShowMainWindowEvent);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            _showMainWindowEvent = null;
        }

        _singleInstanceMutex = new Mutex(
            initiallyOwned: true,
            mutexName,
            out _ownsMutex);
        if (!_ownsMutex)
        {
            if (_createdShowMainWindowEvent || !TrySignalExistingInstance())
            {
                MessageBox.Show("CustomTrigger 已經在執行。請從系統匣圖示開啟主視窗。",
                    "CustomTrigger", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown(0);
            return;
        }

        try
        {
            RuleRepository ruleRepository = new(paths);
            SettingsRepository settingsRepository = new(paths);
            RuleLoadResult rulesResult = ruleRepository.Load();
            SettingsLoadResult settingsResult = settingsRepository.Load();
            TestHookRuntime.ApplyConfig(paths, settingsResult.Settings);

            RunLogStore logStore = new(paths, settingsResult.Settings);
            ClockProvider clock = new(paths.TestClockFile);
            TriggerStateStore triggerState = new(paths);
            _muteController = new CoreAudioMuteController();
            _tray = new TrayIconService();
            DefaultStepActionRunner actionRunner = new(_tray, _muteController);
            ConfirmationService confirmationService = new();
            UserPromptService promptService = new();
            RuleExecutionService executionService = new(actionRunner, confirmationService, logStore,
                settingsResult.Settings, promptService, paths, () => clock.Now);

            AppController? controller = null;
            TriggerRouter router = new(() => controller?.RulesSnapshot() ?? [], executionService,
                () => controller?.IsPaused == true, triggerState);
            TriggerCoordinator triggerCoordinator = new(() => controller?.RulesSnapshot() ?? [], router,
                executionService, logStore, paths, settingsResult.Settings, clock);
            controller = new AppController(paths, rulesResult.Document, settingsResult.Settings,
                ruleRepository, settingsRepository, executionService, triggerCoordinator, _tray);
            _controller = controller;
            controller.Initialize(logStore);

            _tray.OpenRequested += Tray_OpenRequested;
            controller.ExitRequested += Controller_ExitRequested;

            _mainWindow = new MainWindow(controller);
            MainWindow = _mainWindow;
            _mainWindow.Show();
            StartShowMainWindowListener();
            controller.SetStatus("正在監聽觸發器。關閉視窗會縮到系統匣；從系統匣「結束」才會停止。");
            if (!paths.IsOldRuleSmokeTest)
            {
                ShowLoadNotices(paths, rulesResult, settingsResult);
            }

            if (paths.IsOldRuleSmokeTest)
            {
                _ = RunOldRuleSmokeTestAsync(paths, rulesResult);
            }
            else if (paths.IsSmokeTest)
            {
                _ = RunSmokeTestAsync(paths);
            }
            else if (paths.IsTrayExitSmokeTest)
            {
                _ = RunTrayExitSmokeTestAsync(paths);
            }
            else if (paths.IsDragAcceptanceTest)
            {
                _ = RunDragAcceptanceTestAsync(paths);
            }
            else if (paths.IsEmptyStateSmokeTest)
            {
                _ = RunEmptyStateSmokeTestAsync(paths, rulesResult);
            }
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                "CustomTrigger 無法啟動。請確認程式旁的 data 資料夾可寫入。\n\n" + exception.Message,
                "啟動失敗", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showMainWindowWait?.Unregister(null);
        _showMainWindowWait = null;
        _showMainWindowEvent?.Dispose();
        _showMainWindowEvent = null;
        _controller?.Dispose();
        _tray?.Dispose();
        _muteController?.Dispose();
        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private void StartShowMainWindowListener()
    {
        if (_showMainWindowEvent is null)
        {
            return;
        }

        _showMainWindowWait = ThreadPool.RegisterWaitForSingleObject(
            _showMainWindowEvent,
            (_, timedOut) =>
            {
                if (!timedOut)
                {
                    Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                }
            },
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    private bool TrySignalExistingInstance()
    {
        if (_showMainWindowEvent is null)
        {
            return false;
        }

        try
        {
            return _showMainWindowEvent.Set();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException
                                              or ObjectDisposedException)
        {
            return false;
        }
    }

    private async Task RunSmokeTestAsync(AppPaths paths)
    {
        try
        {
            await Task.Delay(1200);
            if (_mainWindow is null || !_mainWindow.IsVisible || _mainWindow.WindowState == WindowState.Minimized)
            {
                throw new InvalidOperationException("主視窗未在 smoke test 時顯示。");
            }
            if (_controller is null)
            {
                throw new InvalidOperationException("AppController 尚未建立。");
            }
            Rule editorRule = new()
            {
                Id = "r_smoke",
                Name = "UI Smoke",
                Trigger = new Models.TriggerDefinition
                {
                    Type = Models.RuleTypes.Usb,
                    Params = new System.Text.Json.Nodes.JsonObject
                    {
                        ["volumeLabel"] = "",
                        ["driveLetter"] = ""
                    }
                },
                Steps =
                [
                    new Models.StepDefinition
                    {
                        Id = "s_smoke",
                        Type = Models.RuleTypes.Notify,
                        Params = new System.Text.Json.Nodes.JsonObject
                        {
                            ["title"] = "Smoke",
                            ["body"] = "No side effects"
                        }
                    }
                ]
            };
            Window[] windows =
            [
                new RuleEditorWindow(_controller, editorRule),
                new SettingsWindow(_controller),
                new HistoryWindow(_controller),
                new AboutWindow()
            ];
            foreach (Window window in windows)
            {
                window.Owner = _mainWindow;
                window.Show();
                window.UpdateLayout();
                window.Close();
            }
            string marker = Path.Combine(paths.DataDirectory, "smoke-ok.txt");
            AtomicJsonStore.WriteUtf8NoBom(marker,
                $"WPF main/editor/settings/history/about smoke passed at {DateTimeOffset.Now:O}{Environment.NewLine}");
            Shutdown(0);
        }
        catch (Exception exception)
        {
            string marker = Path.Combine(paths.DataDirectory, "smoke-failed.txt");
            AtomicJsonStore.WriteUtf8NoBom(marker, exception.ToString() + Environment.NewLine);
            Shutdown(2);
        }
    }

    private async Task RunEmptyStateSmokeTestAsync(AppPaths paths, RuleLoadResult loadResult)
    {
        try
        {
            await Task.Delay(700);
            if (_controller is null || _mainWindow is null || !_mainWindow.IsVisible)
            {
                throw new InvalidOperationException("The main window was not ready for the empty-state smoke test.");
            }

            int startupWindowCount = Windows.Count;
            bool autoEditorOpened = Windows.OfType<RuleEditorWindow>().Any();
            if (loadResult.Document.Rules.Count != 0 || _controller.Rules.Count != 0)
            {
                throw new InvalidOperationException("A fresh data directory must contain zero rules.");
            }
            if (!_mainWindow.IsFunctionalEmptyState)
            {
                throw new InvalidOperationException("The functional empty state is not visible.");
            }
            if (autoEditorOpened)
            {
                throw new InvalidOperationException("An editor opened automatically on first launch.");
            }
            if (startupWindowCount != 1)
            {
                throw new InvalidOperationException("First launch opened an unexpected guide or secondary window.");
            }

            Rule blank = TemplateFactory.NewBlankRule();
            RuleEditorWindow editor = new(_controller, blank);
            editor.Show();
            editor.UpdateLayout();
            bool blankHintBeforeTrigger = editor.IsBlankCanvasHintVisible;
            bool saveBeforeTrigger = editor.IsSaveEnabled;
            bool testBeforeTrigger = editor.IsTestEnabled;
            bool addBeforeTrigger = editor.IsBottomAddRowEnabled;
            bool blankState = !editor.HasSelectedTrigger &&
                              editor.IsBlankCanvas &&
                              blankHintBeforeTrigger &&
                              !addBeforeTrigger &&
                              !saveBeforeTrigger &&
                              !testBeforeTrigger;
            if (!blankState)
            {
                throw new InvalidOperationException("The blank editor did not start with save/run/add gating.");
            }

            editor.SelectTriggerForSmoke(RuleTypes.Usb);
            editor.UpdateLayout();
            bool hintHiddenAfterTrigger = !editor.IsBlankCanvasHintVisible;
            bool addAfterTrigger = editor.IsBottomAddRowEnabled;
            bool saveAfterTrigger = editor.IsSaveEnabled;
            bool testAfterTrigger = editor.IsTestEnabled;
            bool triggerSelectedState = editor.HasSelectedTrigger &&
                                        hintHiddenAfterTrigger &&
                                        addAfterTrigger &&
                                        saveAfterTrigger &&
                                        testAfterTrigger;
            if (!triggerSelectedState)
            {
                throw new InvalidOperationException("Selecting a trigger did not enable the editor controls.");
            }
            editor.Close();

            Rule temporary = TemplateFactory.CloneTemplate("wifi");
            temporary.Enabled = false;
            _controller.AddRule(temporary);
            _mainWindow.Refresh();
            bool ruleVisible = !_mainWindow.IsFunctionalEmptyState &&
                               _controller.Rules.Count == 1;
            _controller.DeleteRule(temporary.Id);
            _mainWindow.Refresh();
            bool emptyAfterDelete = _mainWindow.IsFunctionalEmptyState &&
                                    _controller.Rules.Count == 0;
            RuleLoadResult reloaded = new RuleRepository(paths).Load();
            bool emptyAfterRestart = reloaded.Document.Rules.Count == 0;
            if (!ruleVisible || !emptyAfterDelete || !emptyAfterRestart)
            {
                throw new InvalidOperationException(
                    "Deleting the final rule did not restore the persisted functional empty state.");
            }

            JsonObject evidence = new()
            {
                ["timestamp"] = DateTimeOffset.Now.ToString("O"),
                ["freshRuleCount"] = loadResult.Document.Rules.Count,
                ["startupWindowCount"] = startupWindowCount,
                ["autoEditorOpened"] = autoEditorOpened,
                ["functionalEmptyState"] = _mainWindow.IsFunctionalEmptyState,
                ["existingTemplateEntryCount"] = _mainWindow.ExistingTemplateEntryCount,
                ["blankTriggerSelected"] = blank.Trigger.Type.Length == 0,
                ["blankBlockCount"] = blank.Blocks.Count,
                ["blankHintVisible"] = blankHintBeforeTrigger,
                ["saveEnabledBeforeTrigger"] = saveBeforeTrigger,
                ["testEnabledBeforeTrigger"] = testBeforeTrigger,
                ["addEnabledBeforeTrigger"] = addBeforeTrigger,
                ["saveEnabledAfterTrigger"] = saveAfterTrigger,
                ["testEnabledAfterTrigger"] = testAfterTrigger,
                ["addEnabledAfterTrigger"] = addAfterTrigger,
                ["deletingLastRuleRestoredEmpty"] = emptyAfterDelete,
                ["emptyAfterReload"] = emptyAfterRestart,
                ["ruleVisibleBeforeDelete"] = ruleVisible
            };
            AtomicJsonStore.WriteUtf8NoBom(Path.Combine(paths.DataDirectory,
                    "m15-empty-state-smoke.json"),
                evidence.ToJsonString(JsonDefaults.Options) + Environment.NewLine);
            Shutdown(0);
        }
        catch (Exception exception)
        {
            AtomicJsonStore.WriteUtf8NoBom(Path.Combine(paths.DataDirectory,
                    "m15-empty-state-smoke-failed.txt"),
                exception + Environment.NewLine);
            Shutdown(3);
        }
    }

    private async Task RunTrayExitSmokeTestAsync(AppPaths paths)
    {
        try
        {
            await Task.Delay(800);
            if (_controller is null || _controller.Triggers.Hotkeys.RegisteredCount == 0)
            {
                throw new InvalidOperationException("The smoke hotkey was not registered before End.");
            }
            if (_tray is null)
            {
                throw new InvalidOperationException("The tray icon was not created before End.");
            }

            string marker = Path.Combine(paths.DataDirectory, "tray-exit-clicked.txt");
            AtomicJsonStore.WriteUtf8NoBom(marker, $"{DateTimeOffset.Now:O}{Environment.NewLine}");
            _tray.ActivateExitForSmokeTest();
        }
        catch (Exception exception)
        {
            string marker = Path.Combine(paths.DataDirectory, "tray-exit-smoke-failed.txt");
            AtomicJsonStore.WriteUtf8NoBom(marker, exception + Environment.NewLine);
            Shutdown(3);
        }
    }

    private async Task RunDragAcceptanceTestAsync(AppPaths paths)
    {
        try
        {
            await Task.Delay(500);
            if (_controller is null || _mainWindow is null)
            {
                throw new InvalidOperationException("Drag acceptance host was not initialized.");
            }

            Rule rule = new()
            {
                Id = "r_drag_acceptance",
                Name = "Drag acceptance",
                Enabled = true,
                Trigger = new TriggerDefinition
                {
                    Type = RuleTypes.Hotkey,
                    Params = new JsonObject { ["combination"] = "Ctrl+Alt+D" }
                },
                Steps =
                [
                    new StepDefinition
                    {
                        Id = "drag_first",
                        Type = RuleTypes.Notify,
                        Params = new JsonObject
                        {
                            ["title"] = "First block",
                            ["body"] = "payload-first"
                        }
                    },
                    new StepDefinition
                    {
                        Id = "drag_second",
                        Type = RuleTypes.Wait,
                        Params = new JsonObject { ["seconds"] = 2 }
                    },
                    new StepDefinition
                    {
                        Id = "drag_container",
                        Type = RuleTypes.Repeat,
                        Params = new JsonObject { ["count"] = 2 }
                    }
                ]
            };

            _dragAcceptanceLogPath = Path.Combine(paths.DataDirectory, "drag-acceptance.jsonl");
            AtomicJsonStore.WriteUtf8NoBom(_dragAcceptanceLogPath, "");
            _mainWindow.Hide();

            _dragAcceptanceEditor = new RuleEditorWindow(_controller, rule)
            {
                Title = "CustomTrigger drag acceptance",
                WindowStartupLocation = WindowStartupLocation.CenterScreen
            };
            _dragAcceptanceEditor.DragTrace += DragAcceptanceEditor_DragTrace;
            _dragAcceptanceEditor.Closed += (_, _) => Shutdown(0);
            _dragAcceptanceEditor.Show();
            WriteDragAcceptanceLog("ready");
        }
        catch (Exception exception)
        {
            AtomicJsonStore.WriteUtf8NoBom(Path.Combine(paths.DataDirectory,
                    "drag-acceptance-failed.txt"),
                exception + Environment.NewLine);
            Shutdown(3);
        }
    }

    private void DragAcceptanceEditor_DragTrace(object? sender, BlockDragTrace trace)
    {
        WriteDragAcceptanceLog(trace.Event, trace.SourceId, trace.Target, trace.Detail);
    }

    private void WriteDragAcceptanceLog(string eventName, string? sourceId = null,
        Editing.BlockDropTarget? target = null, string? detail = null)
    {
        if (_dragAcceptanceLogPath is null || _dragAcceptanceEditor is null)
        {
            return;
        }

        JsonObject entry = new()
        {
            ["timestamp"] = DateTimeOffset.Now.ToString("O"),
            ["event"] = eventName,
            ["source"] = sourceId,
            ["detail"] = detail,
            ["blocks"] = JsonNode.Parse(JsonSerializer.Serialize(
                _dragAcceptanceEditor.DraftRule.Blocks))
        };
        if (target is not null)
        {
            entry["target"] = new JsonObject
            {
                ["parentBlockId"] = target.Address.ParentBlockId,
                ["kind"] = target.Address.Kind.ToString(),
                ["branchIndex"] = target.Address.BranchIndex,
                ["index"] = target.Index
            };
        }
        File.AppendAllText(_dragAcceptanceLogPath,
            entry.ToJsonString() + Environment.NewLine,
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private async Task RunOldRuleSmokeTestAsync(AppPaths paths, RuleLoadResult loadResult)
    {
        try
        {
            await Task.Delay(600);
            if (_controller is null || _mainWindow is null)
            {
                throw new InvalidOperationException("App was not initialized.");
            }
            Rule source = _controller.Rules.FirstOrDefault() ??
                          throw new InvalidOperationException("Old rule was not loaded.");
            RuleEditorWindow editor = new(_controller, source)
            {
                Owner = _mainWindow
            };
            editor.Show();
            editor.UpdateLayout();
            bool edited = editor.SmokeInsertAndMove();
            Rule draft = editor.DraftRule;
            editor.Close();
            if (!edited)
            {
                throw new InvalidOperationException("Block editor did not apply the smoke edit.");
            }
            _controller.UpdateRule(draft, enable: true);
            RunRecord run = await _controller.ExecuteManualAsync(draft);
            JsonObject marker = new()
            {
                ["migrated"] = loadResult.Migrated,
                ["backup"] = loadResult.MigrationBackupPath,
                ["ruleId"] = run.RuleId,
                ["blocks"] = Editing.BlockEditorModel.CountBlocks(draft.Blocks),
                ["runResult"] = run.Result,
                ["runId"] = run.RunId,
                ["schemaVersion"] = 3
            };
            AtomicJsonStore.WriteUtf8NoBom(Path.Combine(paths.DataDirectory,
                    "m1-old-rule-smoke.json"),
                marker.ToJsonString(JsonDefaults.Options) + Environment.NewLine);
            Shutdown(run.Result is RunResults.Ok or RunResults.Partial ? 0 : 2);
        }
        catch (Exception exception)
        {
            AtomicJsonStore.WriteUtf8NoBom(Path.Combine(paths.DataDirectory,
                    "m1-old-rule-smoke-failed.txt"),
                exception + Environment.NewLine);
            Shutdown(3);
        }
    }

    private void Tray_OpenRequested(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(new Action(ShowMainWindow));
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }
        _mainWindow.Activate();

        IntPtr handle = new WindowInteropHelper(_mainWindow).Handle;
        if (handle != IntPtr.Zero)
        {
            ShowWindow(handle, RestoreWindowCommand);
            SetForegroundWindow(handle);
        }
    }

    private void Controller_ExitRequested(object? sender, EventArgs e)
    {
        _mainWindow?.AllowClose();
        _mainWindow?.Close();
        Dispatcher.BeginInvoke(new Action(() => Shutdown(0)));
    }

    private void ShowLoadNotices(AppPaths paths, RuleLoadResult rules, SettingsLoadResult settings)
    {
        List<string> notices = [];
        if (rules.Notice is not null)
        {
            notices.Add($"{rules.Notice.FileName} 損毀，已改名為 {rules.Notice.BackupPath}，" +
                        (rules.Notice.UsedLastGoodBackup ? "並從上一份有效備份恢復。" : "並建立空設定。"));
        }
        if (rules.Migrated)
        {
            notices.Add($"已將舊版規則無損遷移為 schemaVersion 3。原檔備份：{rules.MigrationBackupPath}");
        }
        if (settings.Notice is not null)
        {
            notices.Add($"settings.json 損毀，已改名為 {settings.Notice.BackupPath} 並重建預設設定。");
        }
        if (notices.Count > 0)
        {
            string message = string.Join(Environment.NewLine + Environment.NewLine, notices) +
                             Environment.NewLine + Environment.NewLine + "資料位置：" + paths.DataDirectory;
            MessageBox.Show(_mainWindow, message, "資料恢復通知", MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
    }

    private const uint AttachParentProcess = 0xFFFFFFFF;

    private static string? ArgumentValue(string[] arguments, string name)
    {
        for (int index = 0; index < arguments.Length - 1; index++)
        {
            if (arguments[index].Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return arguments[index + 1];
            }
        }
        return null;
    }

    internal static string InstanceScope(string dataDirectory)
    {
        string normalized = Path.GetFullPath(dataDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .ToUpperInvariant();
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr windowHandle, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr windowHandle);
}
