using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using System.Windows;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using CustomTrigger.Services;
using CustomTrigger.Triggers;
using CustomTrigger.UI;

namespace CustomTrigger;

public sealed class AppController : IDisposable
{
    private readonly object _ruleLock = new();
    private readonly RuleRepository _repository;
    private readonly SettingsRepository _settingsRepository;
    private readonly RuleExecutionService _executionService;
    private readonly TriggerCoordinator _triggers;
    private readonly List<Rule> _rules;
    private readonly ConcurrentDictionary<string, string> _hotkeyConflicts = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _runSelectionLock = new();
    private string? _selectedRunId;
    private bool _disposed;

    public AppController(AppPaths paths, RulesDocument document, SettingsModel settings,
        RuleRepository repository, SettingsRepository settingsRepository, RuleExecutionService executionService,
        TriggerCoordinator triggers, TrayIconService tray)
    {
        Paths = paths;
        Settings = settings;
        _rules = document.Rules;
        _repository = repository;
        _settingsRepository = settingsRepository;
        _executionService = executionService;
        _triggers = triggers;
        Tray = tray;

        _executionService.RuleExecuted += ExecutionService_RuleExecuted;
        _executionService.RuleStarted += ExecutionService_RuleStarted;
        _triggers.HotkeyConflictDetected += Triggers_HotkeyConflictDetected;
        _triggers.WifiStateChanged += Triggers_WifiStateChanged;
        _triggers.UsbStatusChanged += Triggers_UsbStatusChanged;
        Tray.PauseToggleRequested += Tray_PauseToggleRequested;
        Tray.UnmuteRequested += Tray_UnmuteRequested;
        Tray.CancelAllRequested += Tray_CancelAllRequested;
        Tray.CancelCurrentRequested += Tray_CancelCurrentRequested;
        Tray.ExitRequested += Tray_ExitRequested;
        SyncRunTargets();
    }

    public AppPaths Paths { get; }
    public SettingsModel Settings { get; private set; }
    public RuleExecutionService ExecutionService => _executionService;
    public RunLogStore LogStore { get; private set; } = null!;
    public TrayIconService Tray { get; }
    public TriggerCoordinator Triggers => _triggers;
    public IReadOnlyList<Rule> Rules
    {
        get
        {
            lock (_ruleLock)
            {
                return _rules.ToList();
            }
        }
    }

    public IReadOnlyList<Rule> RulesSnapshot()
    {
        lock (_ruleLock)
        {
            return _rules.Select(rule => rule.Clone()).ToList();
        }
    }

    public bool IsPaused { get; private set; }
    public bool IsExiting { get; private set; }
    public string StatusMessage { get; private set; } = "正在監聽觸發器";
    public event EventHandler? RulesChanged;
    public event EventHandler? RunsChanged;
    public event EventHandler? PauseChanged;
    public event EventHandler? ExitRequested;

    public string? GetHotkeyConflict(string ruleId) =>
        _hotkeyConflicts.TryGetValue(ruleId, out string? message) ? message : null;

    public void Initialize(RunLogStore logStore)
    {
        LogStore = logStore;
        _triggers.Start();
        RefreshTrayState();
    }

    public Rule? FindRule(string id)
    {
        lock (_ruleLock)
        {
            return _rules.FirstOrDefault(rule => rule.Id == id)?.Clone();
        }
    }

    public void AddRule(Rule rule)
    {
        lock (_ruleLock)
        {
            _rules.Add(rule);
            SaveRulesLocked();
        }
        AfterRulesChanged();
    }

    public void UpdateRule(Rule updated, bool enable)
    {
        updated.UpdatedAt = DateTimeOffset.Now;
        updated.Enabled = enable;
        if (enable && updated.ExpiredAt is not null &&
            updated.Trigger.Type == RuleTypes.Time &&
            PrivacyMasker.GetString(updated.Trigger.Params, "mode") == "once")
        {
            updated.ExpiredAt = null;
        }
        lock (_ruleLock)
        {
            int index = _rules.FindIndex(rule => rule.Id == updated.Id);
            if (index < 0)
            {
                _rules.Add(updated);
            }
            else
            {
                updated.CreatedAt = _rules[index].CreatedAt;
                _rules[index] = updated;
            }
            SaveRulesLocked();
        }
        AfterRulesChanged();
        SetStatus(enable ? "捷徑已儲存並啟用。" : "捷徑已儲存。");
    }

    public void DeleteRule(string id)
    {
        lock (_ruleLock)
        {
            _rules.RemoveAll(rule => rule.Id == id);
            SaveRulesLocked();
        }
        AfterRulesChanged();
        SetStatus("捷徑已刪除；既有執行歷史仍保留。");
    }

    public void SetRuleEnabled(string id, bool enabled)
    {
        lock (_ruleLock)
        {
            Rule? rule = _rules.FirstOrDefault(item => item.Id == id);
            if (rule is null)
            {
                return;
            }
            rule.Enabled = enabled;
            if (enabled && rule.Trigger.Type == RuleTypes.Time &&
                PrivacyMasker.GetString(rule.Trigger.Params, "mode") == "once")
            {
                rule.ExpiredAt = null;
                rule.Trigger.Params["date"] = "";
            }
            rule.UpdatedAt = DateTimeOffset.Now;
            SaveRulesLocked();
        }
        AfterRulesChanged();
        SetStatus(enabled ? "捷徑已啟用。" : "捷徑已停用；之後的觸發不會執行它。");
    }

    public async Task<RunRecord> ExecuteManualAsync(Rule rule)
    {
        RunRecord record = await _executionService.ExecuteManualAsync(rule);
        SetStatus(record.Result is RunResults.Ok
            ? "立即執行完成。"
            : $"立即執行結果：{ResultLabel(record.Result)}。請查看執行歷史。");
        return record;
    }

    public IReadOnlyList<ActiveRunInfo> ActiveRunsSnapshot() =>
        _executionService.ActiveRunsSnapshot();

    public string? SelectedRunId
    {
        get
        {
            lock (_runSelectionLock)
            {
                return _selectedRunId;
            }
        }
    }

    public void SelectRun(string runId)
    {
        if (ActiveRunsSnapshot().Any(run => run.RunId == runId))
        {
            lock (_runSelectionLock)
            {
                _selectedRunId = runId;
            }
            SyncRunTargets();
        }
    }

    public bool CancelRun(string runId) => _executionService.CancelRun(runId);

    public bool CancelSelectedRun()
    {
        string? runId = SelectedRunId ?? ActiveRunsSnapshot().FirstOrDefault()?.RunId;
        return runId is not null && CancelRun(runId);
    }

    public bool CanUseHotkey(string combination, string? excludingRuleId)
    {
        return _triggers.Hotkeys.CanRegister(combination, excludingRuleId);
    }

    public void SaveSettings(SettingsModel updated)
    {
        Settings.StartWithWindows = updated.StartWithWindows;
        Settings.MinimizeToTray = updated.MinimizeToTray;
        Settings.ResumeWaitingOnStart = updated.ResumeWaitingOnStart;
        Settings.ConfirmLock = updated.ConfirmLock;
        Settings.ConfirmMute = updated.ConfirmMute;
        Settings.LogLevel = updated.LogLevel;
        Settings.LogTimestamp = updated.LogTimestamp;
        Settings.LogRetentionDays = updated.LogRetentionDays;
        Settings.HistoryLimit = updated.HistoryLimit;
        _settingsRepository.Save(Settings);
        try
        {
            StartupManager.Apply(Settings.StartWithWindows);
        }
        catch (UnauthorizedAccessException)
        {
            SetStatus("設定已儲存，但無法更新開機自啟項目。");
        }
        RefreshTrayState();
        SetStatus("設定已儲存。");
    }

    public void ReplaceLogStore(RunLogStore store) => LogStore = store;

    public void SetPaused(bool paused)
    {
        if (IsPaused == paused)
        {
            return;
        }
        IsPaused = paused;
        Tray.SetPaused(paused);
        RefreshTrayState();
        SetStatus(paused ? "所有自動觸發已暫停。" : "所有自動觸發已恢復。");
        PauseChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetStatus(string message)
    {
        StatusMessage = message;
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RequestExit()
    {
        if (IsExiting)
        {
            return;
        }
        int waiting = _executionService.WaitingRunCount;
        if (waiting > 0 && Application.Current is not null)
        {
            MessageBoxResult answer = MessageBox.Show(
                $"有 {waiting} 輪在等待，結束後下次啟動時續跑。要結束嗎？",
                "結束 CustomTrigger", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }
        IsExiting = true;
        try
        {
            LogStore.AppendShutdown("tray_exit");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Logging failure must not leave the process resident after the user chooses End.
        }
        _triggers.Dispose();

        Action requestShutdown = () => ExitRequested?.Invoke(this, EventArgs.Empty);
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false } dispatcher)
        {
            dispatcher.BeginInvoke(requestShutdown);
        }
        else
        {
            requestShutdown();
        }
    }

    public void RefreshTrayState()
    {
        if (IsPaused)
        {
            Tray.SetState(TrayState.Paused);
            return;
        }
        bool anyEnabled;
        lock (_ruleLock)
        {
            anyEnabled = _rules.Any(rule => rule.Enabled);
        }
        Tray.SetState(anyEnabled ? TrayState.Running : TrayState.Stopped);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _executionService.RuleExecuted -= ExecutionService_RuleExecuted;
        _executionService.RuleStarted -= ExecutionService_RuleStarted;
        Tray.PauseToggleRequested -= Tray_PauseToggleRequested;
        Tray.UnmuteRequested -= Tray_UnmuteRequested;
        Tray.CancelAllRequested -= Tray_CancelAllRequested;
        Tray.CancelCurrentRequested -= Tray_CancelCurrentRequested;
        Tray.ExitRequested -= Tray_ExitRequested;
        _triggers.Dispose();
    }

    private void AfterRulesChanged()
    {
        _hotkeyConflicts.Clear();
        _triggers.RefreshHotkeys();
        RefreshTrayState();
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ExecutionService_RuleExecuted(object? sender, RuleExecutedEventArgs e)
    {
        if (e.Record.Steps.Any(step => step.ErrorCode == "invalid_rule"))
        {
            return;
        }

        lock (_ruleLock)
        {
            Rule? rule = _rules.FirstOrDefault(item => item.Id == e.RuleId);
            if (rule is null)
            {
                return;
            }
            rule.LastRunAt = e.At;
            rule.LastResult = e.Result;
            if (rule.Trigger.Type == RuleTypes.Time &&
                PrivacyMasker.GetString(rule.Trigger.Params, "mode") == "once" &&
                e.Record.Result is RunResults.Ok or RunResults.Partial or RunResults.Failed or
                    RunResults.Stopped)
            {
                rule.Enabled = false;
                rule.ExpiredAt = e.At;
            }
            SaveRulesLocked();
        }

        lock (_runSelectionLock)
        {
            if (_selectedRunId == e.Record.RunId)
            {
                _selectedRunId = null;
            }
        }
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            SyncRunTargets();
            RulesChanged?.Invoke(this, EventArgs.Empty);
            RunsChanged?.Invoke(this, EventArgs.Empty);
            Tray.SetState(IsPaused ? TrayState.Paused :
                Rules.Any(item => item.Enabled) ? TrayState.Running : TrayState.Stopped);
        });
    }

    private void Triggers_HotkeyConflictDetected(object? sender, HotkeyConflict e)
    {
        _hotkeyConflicts[e.RuleId] = e.Combination;
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            SetStatus($"快捷鍵 {e.Combination} 已被其他程式或 Windows 佔用；捷徑「{e.RuleName}」不會由該鍵觸發。");
        });
    }

    private void Triggers_WifiStateChanged(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            WifiWatcher wifi = _triggers.Wifi;
            string suffix = wifi.IsDegraded ? "（僅連線狀態；讀不到 SSID）" : "";
            SetStatus($"{wifi.SupportState}{suffix}");
        });
    }

    private void Triggers_UsbStatusChanged(object? sender, string message)
    {
        Application.Current?.Dispatcher.InvokeAsync(() => SetStatus(message));
    }

    private void Tray_PauseToggleRequested(object? sender, EventArgs e) => SetPaused(!IsPaused);

    private void Tray_ExitRequested(object? sender, EventArgs e) => RequestExit();

    private void Tray_UnmuteRequested(object? sender, EventArgs e)
    {
        try
        {
            var muteController = new Actions.CoreAudioMuteController();
            muteController.SetMuted(false);
            muteController.Dispose();
            SetStatus("已取消系統輸出靜音。");
        }
        catch (Exception exception) when (exception is InvalidOperationException or
                                              System.Runtime.InteropServices.COMException)
        {
            Tray.ShowNotification("無法取消靜音", "Windows 目前沒有可控制的預設輸出裝置。");
        }
    }

    private void Tray_CancelAllRequested(object? sender, EventArgs e)
    {
        int cancelled = _executionService.CancelAllRuns();
        SetStatus(cancelled == 0 ? "目前沒有可取消的執行。" : $"已取消 {cancelled} 輪執行。");
    }

    private void Tray_CancelCurrentRequested(object? sender, EventArgs e)
    {
        bool cancelled = CancelSelectedRun();
        SetStatus(cancelled ? "取消本轮已开始" : "目前没有可取消的本轮");
    }

    private void ExecutionService_RuleStarted(object? sender, RuleStartedEventArgs e)
    {
        lock (_runSelectionLock)
        {
            _selectedRunId = e.RunId;
        }
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            SyncRunTargets();
            RulesChanged?.Invoke(this, EventArgs.Empty);
            RunsChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    private void SyncRunTargets()
    {
        IReadOnlyList<ActiveRunInfo> runs = ActiveRunsSnapshot();
        string? selected;
        lock (_runSelectionLock)
        {
            if (_selectedRunId is null ||
                !runs.Any(run => run.RunId == _selectedRunId))
            {
                _selectedRunId = runs.FirstOrDefault()?.RunId;
            }
            selected = _selectedRunId;
        }
        Tray.UpdateActiveRuns(runs, selected);
    }

    private void SaveRulesLocked()
    {
        _repository.Save(new RulesDocument { SchemaVersion = 3, Version = 3, Rules = _rules });
    }

    private static string ResultLabel(string result) => result switch
    {
        RunResults.Ok => "成功",
        RunResults.Partial => "部分完成",
        RunResults.Failed => "失敗",
        RunResults.Skipped => "已略過",
        RunResults.Stopped => "已停止",
        RunResults.Cancelled => "已取消",
        RunResults.Missed => "錯過",
        RunResults.Interrupted => "已中斷",
        _ => result
    };
}
