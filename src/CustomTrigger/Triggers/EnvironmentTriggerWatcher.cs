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
    private readonly IdlePhaseMachine _idlePhaseMachine;
    private readonly IdleTraceSink _idleTrace;
    private readonly IdleDispatchPump _idleDispatch;
    private readonly TimeSpan _idleInterval;
    private readonly System.Threading.Timer _bootTimer;
    private readonly System.Threading.Timer _idleTimer;
    private readonly System.Threading.Timer _sessionLockTimer;
    private readonly System.Threading.Timer _powerTimer;
    private readonly SemaphoreSlim _bootGate = new(1, 1);
    private readonly SemaphoreSlim _powerGate = new(1, 1);
    private DateTimeOffset _startedAt;
    private bool _started;
    private bool _disposed;
    private long _transitionSequence;

    public EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore)
        : this(rulesProvider, router, stateStore, new WindowsEnvironmentStateProbe(),
            TimeSpan.FromSeconds(5), new IdlePhaseMachine(), new IdleTraceSink())
    {
    }

    internal EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore, IEnvironmentStateProbe environment)
        : this(rulesProvider, router, stateStore, environment, TimeSpan.FromSeconds(5),
            new IdlePhaseMachine(), new IdleTraceSink())
    {
    }

    internal EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore, Func<TimeSpan> idleSecondsProbe,
        TimeSpan idleInterval, IdlePhaseMachine phaseMachine, IdleTraceSink trace)
        : this(rulesProvider, router, stateStore,
            new WindowsEnvironmentStateProbe(idleSecondsProbe, new SessionLockProbe()),
            idleInterval, phaseMachine, trace)
    {
    }

    internal EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore, IEnvironmentStateProbe environment, TimeSpan idleInterval,
        IdlePhaseMachine phaseMachine, IdleTraceSink trace)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _stateStore = stateStore;
        _environment = environment;
        _idlePhaseMachine = phaseMachine;
        _idleTrace = trace;
        _idleInterval = idleInterval;
        _idleDispatch = new IdleDispatchPump(DispatchIdleObservationAsync,
            IdleDispatchErrors.TraceError);
        _bootTimer = new Timer(_ => _ = TickBootAsync(), null, Timeout.Infinite, Timeout.Infinite);
        _idleTimer = new Timer(_ => TickIdle(), null, Timeout.Infinite, Timeout.Infinite);
        _sessionLockTimer = new Timer(_ => TickSessionLock(), null, Timeout.Infinite,
            Timeout.Infinite);
        _powerTimer = new Timer(_ => _ = TickPowerAsync(), null, Timeout.Infinite,
            Timeout.Infinite);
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
        _idleTimer.Change(_idleInterval, _idleInterval);
        _sessionLockTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        _powerTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
    }

    public void Refresh()
    {
        InitializeState();
    }

    public string CanonicalIdlePhase => _idlePhaseMachine.CurrentPhase;

    internal IReadOnlyList<IdleTickTraceSnapshot> IdleTraceSnapshot() => _idleTrace.Snapshot();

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
        _sessionLockTimer.Dispose();
        _powerTimer.Dispose();
        _idleDispatch.Dispose();
        _bootGate.Dispose();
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
                    TargetRuleId = rule.Id,
                    Data = new JsonObject
                    {
                        ["bootAt"] = DateTimeOffset.Now
                            .AddMilliseconds(-Environment.TickCount64)
                            .ToString("O")
                    }
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            _bootGate.Release();
        }
    }

    private void TickIdle()
    {
        try
        {
            ObserveIdleTime(completion: null);
        }
        catch (Exception exception)
        {
            IdleDispatchErrors.TraceError(
                $"observation failed; the next timer tick will retry: {exception}");
        }
    }

    internal async Task ObserveIdleTimeAsync()
    {
        TaskCompletionSource completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        ObserveIdleTime(completion);
        await completion.Task.ConfigureAwait(false);
    }

    private void ObserveIdleTime(TaskCompletionSource? completion)
    {
        TimeSpan idleTime = _environment.IdleTime;
        IdlePhaseTransition transition = _idlePhaseMachine.Observe(idleTime);
        IdleTickTrace trace = _idleTrace.Begin(idleTime, transition);
        IdleDispatchWork work = new(trace, completion);
        bool queued = _idleDispatch.TryEnqueue(work);
        trace.SetQueued(queued);
        if (!queued)
        {
            const string message = "idle observation could not be queued";
            trace.SetDispatchError(message);
            _idleDispatch.Log(message);
            completion?.TrySetException(new InvalidOperationException(message));
        }
    }

    private async Task DispatchIdleObservationAsync(IdleTickTrace trace)
    {
        try
        {
            _stateStore.AdvanceCanonicalIdlePhase(trace.CanonicalPhase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _idleDispatch.Log($"canonical state persistence failed: {exception.Message}");
        }

        IReadOnlyList<RunRecord> records = await _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Idle,
            Source = RuleTypes.Idle,
            DeduplicationKey =
                $"idle|{trace.Sequence}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject
            {
                ["phase"] = trace.CanonicalPhase,
                ["canonicalPhase"] = trace.CanonicalPhase,
                ["canonicalTransition"] = trace.CanonicalTransition,
                ["idleSeconds"] = trace.IdleTime.TotalSeconds
            }
        }).ConfigureAwait(false);

        IdleRuleDispatchTrace[] dispatches = records.Select(record =>
            new IdleRuleDispatchTrace(
                RuleTypes.Idle,
                record.RuleId,
                record.RuleName,
                record.Result,
                record.SkippedReason,
                record.Steps
                    .Where(step => step.Result is StepResults.Failed or StepResults.Timeout)
                    .Select(step => $"{step.Id}:{step.ErrorCode ?? step.Result}")
                    .ToList())).ToArray();
        trace.AddDispatches(dispatches);

        string[] failures = records
            .Where(record => record.Result != RunResults.Ok)
            .Select(record =>
                $"{record.RuleId}:{record.Result}:{record.SkippedReason ?? "failed"}")
            .ToArray();
        if (failures.Length > 0)
        {
            string message = string.Join("; ", failures);
            trace.SetDispatchError(message);
            _idleDispatch.Log(message);
        }
    }

    private void TickSessionLock()
    {
        SessionLockObservation observation = _environment.ObserveSessionLock();
        if (!TriggerStateStore.IsKnownSessionLockState(observation.State))
        {
            return;
        }
        _ = DispatchObservedSessionStateAsync(observation.State);
    }

    private async Task DispatchObservedSessionStateAsync(string state)
    {
        try
        {
            await DispatchSessionAsync(state).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            IdleDispatchErrors.TraceError(
                $"session lock dispatch failed; the next probe will retry: {exception}");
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
        _ = DispatchObservedSessionStateAsync(state);
    }

    private Task DispatchSessionAsync(string state) =>
        _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.SessionLock,
            Source = RuleTypes.SessionLock,
            DeduplicationKey =
                $"session|{state}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject { ["state"] = state, ["available"] = true }
        });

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
        string canonicalPhase =
            idle >= TimeSpan.FromMinutes(IdleTriggerPolicy.ContinuousThresholdMinutes)
                ? "idle"
                : "active";
        _idlePhaseMachine.Reset(canonicalPhase);
        _stateStore.InitializeCanonicalIdlePhase(canonicalPhase);

        List<Rule> idleRules = _rulesProvider()
            .Where(rule => rule.Trigger.Type == RuleTypes.Idle)
            .ToList();
        foreach (int threshold in idleRules
                     .Select(IdleTriggerPolicy.ThresholdFor)
                     .Distinct())
        {
            string phase = idle >= TimeSpan.FromMinutes(threshold) ? "idle" : "active";
            _stateStore.InitializeIdlePhase(threshold, phase);
            foreach (Rule rule in idleRules.Where(rule =>
                         IdleTriggerPolicy.ThresholdFor(rule) == threshold))
            {
                _stateStore.Update(rule.Id, state => state.IdlePhase = phase);
            }
        }

        SessionLockObservation lockObservation = _environment.ObserveSessionLock();
        if (TriggerStateStore.IsKnownSessionLockState(lockObservation.State))
        {
            _stateStore.InitializeSessionLockState(lockObservation.State);
            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Trigger.Type == RuleTypes.SessionLock))
            {
                _stateStore.Update(rule.Id,
                    state => state.LastLockState = lockObservation.State);
            }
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
        SessionLockObservation observation = _environment.ObserveSessionLock();
        if (!TriggerStateStore.IsKnownSessionLockState(observation.State))
        {
            return;
        }
        await DispatchSessionAsync(observation.State).ConfigureAwait(false);
    }

    internal Task ObservePowerSourceAsync(string source) => DispatchPowerAsync(source);

    internal Task ObserveIdlePhaseAsync(int threshold, string phase) =>
        _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.Idle,
            Source = RuleTypes.Idle,
            DeduplicationKey =
                $"idle|{threshold}|{phase}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = new JsonObject
            {
                ["phase"] = phase,
                ["canonicalPhase"] = phase,
                ["canonicalTransition"] = true,
                ["idleSeconds"] =
                    (string.Equals(phase, "idle", StringComparison.OrdinalIgnoreCase)
                        ? TimeSpan.FromMinutes(threshold)
                        : TimeSpan.Zero).TotalSeconds
            }
        });

    private Task DispatchPowerAsync(string source)
    {
        JsonObject data = new() { ["source"] = source };
        if (TryReadBatteryPercent(out double percent))
        {
            data["percent"] = JsonValue.Create(percent);
            data["hasPercent"] = true;
        }
        else
        {
            data["percent"] = JsonValue.Create(0);
            data["hasPercent"] = false;
        }
        return _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.PowerSource,
            Source = RuleTypes.PowerSource,
            DeduplicationKey =
                $"power|{source}|{Interlocked.Increment(ref _transitionSequence)}",
            Data = data
        });
    }

    private static bool TryReadBatteryPercent(out double percent)
    {
        percent = 0;
        try
        {
            System.Windows.Forms.PowerStatus status =
                System.Windows.Forms.SystemInformation.PowerStatus;
            if (status.BatteryChargeStatus == System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
            {
                return false;
            }
            float value = status.BatteryLifePercent;
            if (value is < 0 or > 1)
            {
                return false;
            }
            percent = Math.Round(value * 100);
            return true;
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                              or PlatformNotSupportedException)
        {
            return false;
        }
    }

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
