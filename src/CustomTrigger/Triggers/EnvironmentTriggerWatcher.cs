using System.Runtime.InteropServices;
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
    private readonly System.Threading.Timer _bootTimer;
    private readonly System.Threading.Timer _idleTimer;
    private readonly System.Threading.Timer _powerTimer;
    private readonly SemaphoreSlim _bootGate = new(1, 1);
    private readonly SemaphoreSlim _idleGate = new(1, 1);
    private readonly SemaphoreSlim _powerGate = new(1, 1);
    private DateTimeOffset _startedAt;
    private bool _started;
    private bool _disposed;

    public EnvironmentTriggerWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router,
        TriggerStateStore stateStore)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _stateStore = stateStore;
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
        _startedAt = DateTimeOffset.Now;
        InitializeIdleState();
        InitializePowerState();
        SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
        SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
        _bootTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _idleTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
        _powerTimer.Change(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));
    }

    public void Refresh()
    {
        // Timers read the provider on every tick, so rule edits are adopted without re-subscribing.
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
            string bootId = CurrentBootId();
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
        if (!await _idleGate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            TimeSpan idle = GetIdleTime();
            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Enabled && rule.Trigger.Type == RuleTypes.Idle))
            {
                int threshold = Math.Clamp(GetInt(rule.Trigger.Params, "thresholdMinutes", 10), 1, 120);
                string phase = idle >= TimeSpan.FromMinutes(threshold) ? "idle" : "active";
                TriggerRuntimeState state = _stateStore.Get(rule.Id);
                if (string.Equals(state.IdlePhase, phase, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.Idle,
                    Source = RuleTypes.Idle,
                    DeduplicationKey = $"{rule.Id}|{phase}|{DateTimeOffset.UtcNow:O}",
                    TargetRuleId = rule.Id,
                    Data = new JsonObject
                    {
                        ["phase"] = phase,
                        ["thresholdMinutes"] = threshold
                    }
                }).ConfigureAwait(false);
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
            string source = CurrentPowerSource();
            foreach (Rule rule in _rulesProvider().Where(rule =>
                         rule.Enabled && rule.Trigger.Type == RuleTypes.PowerSource))
            {
                if (string.Equals(_stateStore.Get(rule.Id).LastPowerSource, source,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                await _router.DispatchAsync(new TriggerEvent
                {
                    TriggerType = RuleTypes.PowerSource,
                    Source = RuleTypes.PowerSource,
                    DeduplicationKey = $"{rule.Id}|{source}|{DateTimeOffset.UtcNow:O}",
                    TargetRuleId = rule.Id,
                    Data = new JsonObject { ["source"] = source }
                }).ConfigureAwait(false);
            }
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
        foreach (Rule rule in _rulesProvider().Where(rule =>
                     rule.Enabled && rule.Trigger.Type == RuleTypes.SessionLock))
        {
            if (string.Equals(_stateStore.Get(rule.Id).LastLockState, state,
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            await _router.DispatchAsync(new TriggerEvent
            {
                TriggerType = RuleTypes.SessionLock,
                Source = RuleTypes.SessionLock,
                DeduplicationKey = $"{rule.Id}|{state}|{DateTimeOffset.UtcNow:O}",
                TargetRuleId = rule.Id,
                Data = new JsonObject { ["state"] = state }
            }).ConfigureAwait(false);
        }
    }

    private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            _ = TickPowerAsync();
        }
    }

    private void InitializeIdleState()
    {
        TimeSpan idle = GetIdleTime();
        foreach (Rule rule in _rulesProvider().Where(rule =>
                     rule.Trigger.Type == RuleTypes.Idle))
        {
            int threshold = Math.Clamp(GetInt(rule.Trigger.Params, "thresholdMinutes", 10), 1, 120);
            string phase = idle >= TimeSpan.FromMinutes(threshold) ? "idle" : "active";
            _stateStore.Update(rule.Id, state => state.IdlePhase = phase);
        }
    }

    private void InitializePowerState()
    {
        string source = CurrentPowerSource();
        foreach (Rule rule in _rulesProvider().Where(rule =>
                     rule.Trigger.Type == RuleTypes.PowerSource))
        {
            _stateStore.Update(rule.Id, state => state.LastPowerSource = source);
        }
    }

    private static string CurrentPowerSource() =>
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
        System.Windows.Forms.PowerLineStatus.Online ? "ac" : "battery";

    private static TimeSpan GetIdleTime()
    {
        LastInputInfo info = new() { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }
        ulong tickCount = GetTickCount64();
        uint idleMilliseconds = unchecked((uint)tickCount - info.Time);
        return TimeSpan.FromMilliseconds(idleMilliseconds);
    }

    private static string CurrentBootId()
    {
        DateTimeOffset boot = DateTimeOffset.UtcNow.AddMilliseconds(-(double)GetTickCount64());
        return new DateTimeOffset(boot.Year, boot.Month, boot.Day, boot.Hour, boot.Minute, 0,
            TimeSpan.Zero).ToString("yyyy-MM-ddTHH:mmZ");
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();
}
