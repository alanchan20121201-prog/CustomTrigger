using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Infrastructure;
using CustomTrigger.Models;
using Microsoft.Win32;

namespace CustomTrigger.Triggers;

public sealed class EnvironmentTriggerWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly TriggerRouter _router;
    private readonly TriggerStateStore _stateStore;
    private readonly IEnvironmentStateProbe _environment;
    private readonly System.Threading.Timer _bootTimer;
    private readonly System.Threading.Timer _idleTimer;
    private readonly System.Threading.Timer _powerTimer;
    private readonly SemaphoreSlim _bootGate = new(1, 1);
    private readonly SemaphoreSlim _idleGate = new(1, 1);
    private readonly SemaphoreSlim _powerGate = new(1, 1);
    private DateTimeOffset _startedAt;
    private bool _started;
    private bool _disposed;
    private bool _sessionLockProbePending;
    private long _transitionSequence;

    public EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore)
        : this(rulesProvider, router, stateStore, new WindowsEnvironmentStateProbe())
    {
    }

    internal EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore, IEnvironmentStateProbe environment)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _stateStore = stateStore;
        _environment = environment;
        _bootTimer = new Timer(_ => _ = TickBootAsync(), null, Timeout.Infinite, Timeout.Infinite);
        _idleTimer = new Timer(_ => _ = TickIdleAsync(), null, Timeout.Infinite, Timeout.Infinite);
        _powerTimer = new Timer(_ => _ = TickPowerAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _startedAt = _environment.Now;
        InitializeState();
        SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
        SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
        _bootTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _idleTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        _powerTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
    }

    public void Refresh()
    {
        InitializeState();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;
        SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
        _bootTimer.Dispose();
        _idleTimer.Dispose();
        _powerTimer.Dispose();
        _bootGate.Dispose();
        _idleGate.Dispose();
        _powerGate.Dispose();
    }

    private async Task TickBootAsync()
    {
        if (!await _bootGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            string bootId = _environment.BootId;
            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Enabled && rule.Trigger.Type == RuleTypes.Boot))
            {
                if (_stateStore.Get(rule.Id).LastBootId == bootId)
                {
                    continue;
                }
                int delay = GetInt(rule.Trigger.Params, "delaySeconds", 30);
                if (DateTimeOffset.Now - _startedAt < TimeSpan.FromSeconds(delay))
                {
                    continue;
                }
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Boot,
                    Source = RuleTypes.Boot,
                    DeduplicationKey = bootId,
                    TargetRuleId = rule.Id
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            _bootGate.Release();
        }
    }

    private async Task TickIdleAsync()
    {
        await ObserveIdleTimeAsync().ConfigureAwait(false);
    }

    internal async Task ObserveIdleTimeAsync()
    {
        if (!await _idleGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            TimeSpan idle = _environment.IdleTime;
            List<Rule> idleRules = _rulesProvider()
                .Where(rule => rule.Enabled && rule.Trigger.Type == RuleTypes.Idle)
                .ToList();
            foreach (IGrouping<int, Rule> group in idleRules.GroupBy(rule =>
                         IdleTriggerPolicy.ThresholdFor(rule, idleRules)))
            {
                int threshold = group.Key;
                string phase = idle >= TimeSpan.FromMinutes(threshold) ? "idle" : "active";
                if (string.Equals(_stateStore.IdlePhase(threshold), phase,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                await DispatchIdleAsync(threshold, phase).ConfigureAwait(false);
            }
            if (_sessionLockProbePending)
            {
                await ObserveCurrentSessionLockStateAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _idleGate.Release();
        }
    }

    private async Task TickPowerAsync()
    {
        if (!await _powerGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            string source = _environment.PowerSource;
            if (string.Equals(_stateStore.PowerSource, source, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            await DispatchPowerAsync(source).ConfigureAwait(false);
        }
        finally
        {
            _powerGate.Release();
        }
    }

    private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        string? state = e.Reason switch
        {
            SessionSwitchReason.SessionLock => "locked",
            SessionSwitchReason.SessionUnlock => "unlocked",
            _ => null
        };
        if (state is null)
        {
            return;
        }
        _ = DispatchSessionAsync(state);
    }

    private async Task DispatchSessionAsync(string state)
    {
        await _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.SessionLock,
            Source = RuleTypes.SessionLock,
            DeduplicationKey =
                $"session|{state}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject { ["state"] = state }
        }).ConfigureAwait(false);
    }

    private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _ = TickPowerAsync();
        }
    }

    private void InitializeState()
    {
        TimeSpan idle = _environment.IdleTime;
        List<Rule> idleRules = _rulesProvider()
            .Where(rule => rule.Trigger.Type == RuleTypes.Idle)
            .ToList();
        foreach (int threshold in idleRules
                     .Select(rule => IdleTriggerPolicy.ThresholdFor(rule, idleRules))
                     .Distinct())
        {
            string phase = idle >= TimeSpan.FromMinutes(threshold) ? "idle" : "active";
            _stateStore.InitializeIdlePhase(threshold, phase);
            foreach (Rule rule in idleRules.Where(rule =>
                         IdleTriggerPolicy.ThresholdFor(rule, idleRules) == threshold))
            {
                _stateStore.Update(rule.Id, state => state.IdlePhase = phase);
            }
        }
        string lockState = _environment.SessionLockState;
        if (TriggerStateStore.IsKnownSessionLockState(lockState))
        {
            _sessionLockProbePending = false;
            _stateStore.InitializeSessionLockState(lockState);
            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Trigger.Type == RuleTypes.SessionLock))
            {
                _stateStore.Update(rule.Id, state => state.LastLockState = lockState);
            }
        }
        else
        {
            _sessionLockProbePending = true;
        }
        string powerSource = _environment.PowerSource;
        _stateStore.InitializePowerSource(powerSource);
        foreach (Rule rule in _rulesProvider().Where(rule =>
                     rule.Trigger.Type == RuleTypes.PowerSource))
        {
            _stateStore.Update(rule.Id, state => state.LastPowerSource = powerSource);
        }
    }

    internal Task ObserveSessionStateAsync(string state) => DispatchSessionAsync(state);

    internal async Task ObserveCurrentSessionLockStateAsync()
    {
        string state = _environment.SessionLockState;
        if (!TriggerStateStore.IsKnownSessionLockState(state))
        {
            return;
        }
        _sessionLockProbePending = false;
        await DispatchSessionAsync(state).ConfigureAwait(false);
    }

    internal Task ObservePowerSourceAsync(string source) => DispatchPowerAsync(source);

    internal Task ObserveIdlePhaseAsync(int threshold, string phase) =>
        DispatchIdleAsync(threshold, phase);

    private Task DispatchIdleAsync(int threshold, string phase) =>
        _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Idle,
            Source = RuleTypes.Idle,
            DeduplicationKey =
                $"idle|{threshold}|{phase}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject
            {
                ["phase"] = phase,
                ["thresholdMinutes"] = threshold
            }
        });

    private Task DispatchPowerAsync(string source) =>
        _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.PowerSource,
            Source = RuleTypes.PowerSource,
            DeduplicationKey =
                $"power|{source}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject { ["source"] = source }
        });

    private static int GetInt(JsonObject parameters, string key, int fallback)
    {
        try
        {
            return parameters[key]?.GetValue<int>() ?? fallback;
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return int.TryParse(parameters[key]?.ToString(), out int parsed) ? parsed : fallback;
        }
    }
}
