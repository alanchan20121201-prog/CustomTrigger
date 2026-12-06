using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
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
    private readonly TriggerStateStore? _stateStore;
    private readonly EnvironmentTriggerWatcher? _environment;
    private readonly ProcessWatcher? _processes;
    private readonly FolderChangeWatcher? _folders;
    private readonly AudioDeviceWatcher? _audio;
    private readonly IDisposable? _testHooks;
    private readonly CheckpointRecoveryService? _recovery;
    private readonly RuleExecutionService _executionService;
    private readonly SettingsModel? _settings;
    private bool _started;
    private bool _disposed;

    public TriggerCoordinator(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        RuleExecutionService executionService, RunLogStore logStore, AppPaths? paths = null,
        SettingsModel? settings = null, ClockProvider? clock = null)
        : this(rulesProvider, router, executionService, logStore, paths, settings, clock,
            idleSecondsProbe: null, idleInterval: null, idlePhaseMachine: null, idleTrace: null)
    {
    }

    internal TriggerCoordinator(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        RuleExecutionService executionService, RunLogStore logStore, AppPaths? paths,
        SettingsModel? settings, ClockProvider? clock,
        Func<TimeSpan>? idleSecondsProbe, TimeSpan? idleInterval,
        IdlePhaseMachine? idlePhaseMachine, IdleTraceSink? idleTrace)
    {
        _rulesProvider = rulesProvider;
        _usb = new UsbDeviceWatcher(router);
        _wifi = new WifiWatcher(router);
        _foreground = new AppForegroundWatcher(router);
        _executionService = executionService;
        _settings = settings;
        if (paths is not null)
        {
            _stateStore = new TriggerStateStore(paths);
            _time = new TimeWatcher(rulesProvider, router, executionService, logStore,
                _stateStore, clock);
            _environment = idleSecondsProbe is null
                ? new EnvironmentTriggerWatcher(rulesProvider, router, _stateStore)
                : new EnvironmentTriggerWatcher(rulesProvider, router, _stateStore,
                    idleSecondsProbe, idleInterval ?? TimeSpan.FromSeconds(5),
                    idlePhaseMachine ?? new IdlePhaseMachine(),
                    idleTrace ?? new IdleTraceSink());
            _processes = new ProcessWatcher(router);
            _folders = new FolderChangeWatcher(rulesProvider, router);
            _audio = new AudioDeviceWatcher(rulesProvider, router, _stateStore);
            _testHooks = TestHookRuntime.TryStart(paths, router);
            _recovery = new CheckpointRecoveryService(new RunCheckpointStore(paths));
        }
        else
        {
            _time = new TimeWatcher(rulesProvider, router, executionService, logStore);
        }
        _hotkeys = new HotkeyManager(router);
    }

    public WifiWatcher Wifi => _wifi;
    public HotkeyManager Hotkeys => _hotkeys;
    public TriggerStateStore? State => _stateStore;
    internal EnvironmentTriggerWatcher? Environment => _environment;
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
        _processes?.Start();
        _environment?.Start();
        _folders?.Start();
        _audio?.Start();
        _time.Start();
        _hotkeys.Start();
        _hotkeys.SyncRules(_rulesProvider());
        if (_recovery is not null)
        {
            foreach (Task<RunRecord> recovery in _recovery.StartRecovery(_rulesProvider(),
                         _executionService, _settings?.ResumeWaitingOnStart ?? true))
            {
                _ = ObserveRecoveryAsync(recovery);
            }
        }
    }

    public void RefreshHotkeys()
    {
        _hotkeys.SyncRules(_rulesProvider());
        _environment?.Refresh();
        _folders?.Refresh();
        _stateStore?.Remove(_rulesProvider().Select(rule => rule.Id));
    }

    private static async Task ObserveRecoveryAsync(Task<RunRecord> task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _testHooks?.Dispose();
        _hotkeys.Dispose();
        _time.Dispose();
        _audio?.Dispose();
        _folders?.Dispose();
        _environment?.Dispose();
        _processes?.Dispose();
        _foreground.Dispose();
        _wifi.Dispose();
        _usb.Dispose();
    }
}
