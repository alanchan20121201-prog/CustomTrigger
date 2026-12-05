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

public sealed class TriggerStateDocument
{
    public int Version { get; set; } = 1;
    public Dictionary<string, TriggerRuntimeState> Rules { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);
}

public sealed class TriggerStateStore
{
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
}
