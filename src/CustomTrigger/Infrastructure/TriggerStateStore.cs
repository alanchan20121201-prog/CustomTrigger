using CustomTrigger.Models;

namespace CustomTrigger.Infrastructure;

public sealed class TriggerRuntimeState
{
    public DateTimeOffset? LastFiredAtUtc { get; set; }
    public string? LastTimeKey { get; set; }
    public string? LastBootId { get; set; }
    public string IdlePhase { get; set; } = "active";
    public string LastLockState { get; set; } = "unlocked";
    public string? LastAudioDeviceId { get; set; }
    public string LastPowerSource { get; set; } = "ac";

    public TriggerRuntimeState Clone() => (TriggerRuntimeState)MemberwiseClone();
}

public sealed class EnvironmentTransitionState
{
    public string SessionLockState { get; set; } = "unlocked";
    public string PowerSource { get; set; } = "ac";
    public string CanonicalIdlePhase { get; set; } = "active";
    public Dictionary<string, string> IdlePhasesByThreshold { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public EnvironmentTransitionState Clone() => new()
    {
        SessionLockState = SessionLockState,
        PowerSource = PowerSource,
        CanonicalIdlePhase = CanonicalIdlePhase,
        IdlePhasesByThreshold = new Dictionary<string, string>(
            IdlePhasesByThreshold, StringComparer.OrdinalIgnoreCase)
    };
}

public sealed class TriggerStateDocument
{
    public int Version { get; set; } = 1;
    public Dictionary<string, TriggerRuntimeState> Rules { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
    public EnvironmentTransitionState Transitions { get; set; } = new();
}

public sealed class TriggerStateStore
{
    internal static bool IsKnownSessionLockState(string? state) =>
        string.Equals(state, "locked", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(state, "unlocked", StringComparison.OrdinalIgnoreCase);

    private readonly AppPaths _paths;
    private readonly AtomicJsonStore _store;
    private readonly object _gate = new();
    private TriggerStateDocument _document;

    public TriggerStateStore(AppPaths paths)
    {
        _paths = paths;
        _paths.EnsureDirectories();
        _store = new AtomicJsonStore { BackupsDirectory = paths.BackupsDirectory };
        _document = LoadDocument(paths.TriggersStateFile);
    }

    public TriggerRuntimeState Get(string ruleId)
    {
        lock (_gate)
        {
            if (!_document.Rules.TryGetValue(ruleId, out TriggerRuntimeState? state))
            {
                state = new TriggerRuntimeState();
                _document.Rules[ruleId] = state;
            }
            return state.Clone();
        }
    }

    public IReadOnlyDictionary<string, TriggerRuntimeState> Snapshot()
    {
        lock (_gate)
        {
            return _document.Rules.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(),
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public string SessionLockState
    {
        get
        {
            lock (_gate)
            {
                return _document.Transitions.SessionLockState;
            }
        }
    }

    public string PowerSource
    {
        get
        {
            lock (_gate)
            {
                return _document.Transitions.PowerSource;
            }
        }
    }

    public string CanonicalIdlePhase
    {
        get
        {
            lock (_gate)
            {
                return _document.Transitions.CanonicalIdlePhase;
            }
        }
    }

    public string IdlePhase(int thresholdMinutes)
    {
        lock (_gate)
        {
            return _document.Transitions.IdlePhasesByThreshold.TryGetValue(
                IdleKey(thresholdMinutes), out string? phase)
                ? phase
                : "active";
        }
    }

    public void InitializeIdlePhase(int thresholdMinutes, string phase)
    {
        lock (_gate)
        {
            _document.Transitions.IdlePhasesByThreshold[IdleKey(thresholdMinutes)] = phase;
            SaveLocked();
        }
    }

    public void InitializeCanonicalIdlePhase(string phase)
    {
        lock (_gate)
        {
            _document.Transitions.CanonicalIdlePhase =
                string.Equals(phase, "idle", StringComparison.OrdinalIgnoreCase)
                    ? "idle"
                    : "active";
            SaveLocked();
        }
    }

    public bool AdvanceCanonicalIdlePhase(string phase)
    {
        string normalized = string.Equals(phase, "idle", StringComparison.OrdinalIgnoreCase)
            ? "idle"
            : "active";
        lock (_gate)
        {
            if (string.Equals(_document.Transitions.CanonicalIdlePhase, normalized,
                    StringComparison.Ordinal))
            {
                return false;
            }
            _document.Transitions.CanonicalIdlePhase = normalized;
            SaveLocked();
            return true;
        }
    }

    public void InitializeSessionLockState(string state)
    {
        if (!IsKnownSessionLockState(state))
        {
            return;
        }
        lock (_gate)
        {
            _document.Transitions.SessionLockState = state;
            SaveLocked();
        }
    }

    public void InitializePowerSource(string source)
    {
        lock (_gate)
        {
            _document.Transitions.PowerSource = source;
            SaveLocked();
        }
    }

    public bool AdvanceIdlePhase(int thresholdMinutes, string phase)
    {
        lock (_gate)
        {
            string key = IdleKey(thresholdMinutes);
            string current = _document.Transitions.IdlePhasesByThreshold.TryGetValue(
                key, out string? found) ? found : "active";
            if (string.Equals(current, phase, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            _document.Transitions.IdlePhasesByThreshold[key] = phase;
            SaveLocked();
            return true;
        }
    }

    public bool AdvanceSessionLockState(string state)
    {
        if (!IsKnownSessionLockState(state))
        {
            return false;
        }
        lock (_gate)
        {
            if (string.Equals(_document.Transitions.SessionLockState, state,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            _document.Transitions.SessionLockState = state;
            SaveLocked();
            return true;
        }
    }

    public bool AdvancePowerSource(string source)
    {
        lock (_gate)
        {
            if (string.Equals(_document.Transitions.PowerSource, source,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            _document.Transitions.PowerSource = source;
            SaveLocked();
            return true;
        }
    }

    public void Update(string ruleId, Action<TriggerRuntimeState> update)
    {
        lock (_gate)
        {
            if (!_document.Rules.TryGetValue(ruleId, out TriggerRuntimeState? state))
            {
                state = new TriggerRuntimeState();
                _document.Rules[ruleId] = state;
            }
            update(state);
            SaveLocked();
        }
    }

    public void Set(string ruleId, TriggerRuntimeState state)
    {
        lock (_gate)
        {
            _document.Rules[ruleId] = state.Clone();
            SaveLocked();
        }
    }

    public void Remove(IEnumerable<string> activeRuleIds)
    {
        HashSet<string> active = new(activeRuleIds, StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            string[] removed = _document.Rules.Keys.Where(id => !active.Contains(id)).ToArray();
            if (removed.Length == 0)
            {
                return;
            }
            foreach (string ruleId in removed)
            {
                _document.Rules.Remove(ruleId);
            }
            SaveLocked();
        }
    }

    private TriggerStateDocument LoadDocument(string path)
    {
        if (!File.Exists(path))
        {
            TriggerStateDocument created = new();
            _store.Save(path, created, createBackup: false);
            return created;
        }

        try
        {
            TriggerStateDocument loaded = _store.LoadOrCreate(path,
                () => new TriggerStateDocument(), out _);
            loaded.Rules ??= new(StringComparer.OrdinalIgnoreCase);
            loaded.Transitions ??= new EnvironmentTransitionState();
            loaded.Transitions.IdlePhasesByThreshold ??= new(StringComparer.OrdinalIgnoreCase);
            return loaded;
        }
        catch
        {
            return new TriggerStateDocument();
        }
    }

    private void SaveLocked()
    {
        _document.Version = 1;
        _store.Save(_paths.TriggersStateFile, _document);
    }

    private static string IdleKey(int thresholdMinutes) =>
        thresholdMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
