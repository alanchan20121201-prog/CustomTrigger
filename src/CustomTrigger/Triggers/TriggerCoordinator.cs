using CustomTrigger.Execution;
using CustomTrigger.Models;
using CustomTrigger.Services;

namespace CustomTrigger.Triggers;

public sealed class TriggerCoordinator : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly UsbDeviceWatcher _usb;
    private readonly WifiWatcher _wifi;
    private readonly AppForegroundWatcher _foreground;
    private readonly TimeWatcher _time;
    private readonly HotkeyManager _hotkeys;
    private bool _started;
    private bool _disposed;

    public TriggerCoordinator(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        RuleExecutionService executionService, RunLogStore logStore)
    {
        _rulesProvider = rulesProvider;
        _usb = new UsbDeviceWatcher(router);
        _wifi = new WifiWatcher(router);
        _foreground = new AppForegroundWatcher(router);
        _time = new TimeWatcher(rulesProvider, router, executionService, logStore);
        _hotkeys = new HotkeyManager(router);
    }

    public WifiWatcher Wifi => _wifi;
    public HotkeyManager Hotkeys => _hotkeys;
    public event EventHandler<string>? UsbStatusChanged
    {
        add => _usb.StatusChanged += value;
        remove => _usb.StatusChanged -= value;
    }

    public event EventHandler? WifiStateChanged
    {
        add => _wifi.StateChanged += value;
        remove => _wifi.StateChanged -= value;
    }

    public event EventHandler<HotkeyConflict>? HotkeyConflictDetected
    {
        add => _hotkeys.ConflictDetected += value;
        remove => _hotkeys.ConflictDetected -= value;
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _usb.Start();
        _wifi.Start();
        _foreground.Start();
        _time.Start();
        _hotkeys.Start();
        _hotkeys.SyncRules(_rulesProvider());
    }

    public void RefreshHotkeys() => _hotkeys.SyncRules(_rulesProvider());

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _hotkeys.Dispose();
        _time.Dispose();
        _foreground.Dispose();
        _wifi.Dispose();
        _usb.Dispose();
    }
}
