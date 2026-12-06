using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

public sealed class FolderChangeWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<Rule>> _rulesProvider;
    private readonly TriggerRouter _router;
    private readonly Dictionary<string, FolderSubscription> _subscriptions =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly System.Threading.Timer _retryTimer;
    private bool _disposed;

    public FolderChangeWatcher(Func<IReadOnlyList<Rule>> rulesProvider, TriggerRouter router)
    {
        _rulesProvider = rulesProvider;
        _router = router;
        _retryTimer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        Refresh();
        _retryTimer.Change(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
    }

    public void Refresh()
    {
        if (_disposed)
        {
            return;
        }
        List<Rule> rules = _rulesProvider().Where(rule =>
                rule.Enabled && rule.Trigger.Type == RuleTypes.FolderChange)
            .Take(3)
            .ToList();
        HashSet<string> active = new(rules.Select(rule => rule.Id), StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (string stale in _subscriptions.Keys.Where(id => !active.Contains(id)).ToArray())
            {
                _subscriptions[stale].Dispose();
                _subscriptions.Remove(stale);
            }
            foreach (Rule rule in rules)
            {
                string path = ReadString(rule.Trigger.Params, "path");
                if (!Directory.Exists(path))
                {
                    if (_subscriptions.Remove(rule.Id, out FolderSubscription? missing))
                    {
                        missing.Dispose();
                    }
                    if (!_missingNotified.Add(rule.Id))
                    {
                        continue;
                    }
                    _ = _router.DispatchAsync(SkippedEvent(rule, "path_not_found",
                        $"{rule.Id}|path_not_found|{DateTimeOffset.UtcNow:O}"));
                    continue;
                }
                _missingNotified.Remove(rule.Id);
                if (_subscriptions.TryGetValue(rule.Id, out FolderSubscription? current) &&
                    current.Matches(rule))
                {
                    continue;
                }
                if (current is not null)
                {
                    current.Dispose();
                }
                _subscriptions[rule.Id] = FolderSubscription.Create(rule, OnChanged, OnOverflow);
            }
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _retryTimer.Dispose();
        lock (_gate)
        {
            foreach (FolderSubscription subscription in _subscriptions.Values)
            {
                subscription.Dispose();
            }
            _subscriptions.Clear();
        }
    }

    private void OnChanged(Rule rule, string change, string path, string oldPath)
    {
        FolderSubscription? subscription;
        lock (_gate)
        {
            _subscriptions.TryGetValue(rule.Id, out subscription);
        }
        if (subscription is null || !subscription.TryDebounce(change))
        {
            return;
        }
        _ = _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = RuleTypes.FolderChange,
            Source = RuleTypes.FolderChange,
            DeduplicationKey = $"{rule.Id}|{change}|{DateTimeOffset.UtcNow:O}",
            TargetRuleId = rule.Id,
            Data = new JsonObject
            {
                ["path"] = ReadString(rule.Trigger.Params, "path"),
                ["changedPath"] = path,
                ["oldPath"] = oldPath,
                ["event"] = change
            }
        });
    }

    private void OnOverflow(Rule rule)
    {
        _ = _router.DispatchAsync(SkippedEvent(rule, "buffer_overflow",
            $"{rule.Id}|buffer_overflow|{DateTimeOffset.UtcNow:O}"));
    }

    private static TriggerEvent SkippedEvent(Rule rule, string reason, string key) => new()
    {
        TriggerType = RuleTypes.FolderChange,
        Source = RuleTypes.FolderChange,
        DeduplicationKey = key,
        TargetRuleId = rule.Id,
        IsSkipped = true,
        SkipReason = reason,
        Data = new JsonObject
        {
            ["path"] = ReadString(rule.Trigger.Params, "path"),
            ["event"] = "created"
        }
    };

    private HashSet<string> _missingNotified = new(StringComparer.OrdinalIgnoreCase);

    private static string ReadString(JsonObject parameters, string key)
    {
        try
        {
            return parameters[key]?.GetValue<string>() ?? "";
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException)
        {
            return parameters[key]?.ToString() ?? "";
        }
    }

    private sealed class FolderSubscription : IDisposable
    {
        private readonly Rule _rule;
        private readonly FileSystemWatcher _watcher;
        private readonly Action<Rule, string, string, string> _changed;
        private readonly Action<Rule> _overflow;
        private readonly object _debounceGate = new();
        private readonly HashSet<string> _selectedEvents;
        private DateTimeOffset _lastWindowStart = DateTimeOffset.MinValue;
        private string _windowEvent = "";

        private FolderSubscription(Rule rule, Action<Rule, string, string, string> changed,
            Action<Rule> overflow)
        {
            _rule = rule;
            _changed = changed;
            _overflow = overflow;
            _selectedEvents = ReadEvents(rule.Trigger.Params);
            _watcher = new FileSystemWatcher(ReadString(rule.Trigger.Params, "path"))
            {
                Filter = string.IsNullOrWhiteSpace(ReadString(rule.Trigger.Params, "filter"))
                    ? "*.*"
                    : ReadString(rule.Trigger.Params, "filter"),
                IncludeSubdirectories = rule.Trigger.Params["includeSubdirectories"]?.GetValue<bool>() == true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                               NotifyFilters.LastWrite | NotifyFilters.Size
            };
            _watcher.Created += (_, args) => Emit("created", args.FullPath, "");
            _watcher.Changed += (_, args) => Emit("changed", args.FullPath, "");
            _watcher.Deleted += (_, args) => Emit("deleted", args.FullPath, "");
            _watcher.Renamed += (_, args) => Emit("renamed", args.FullPath, args.OldFullPath);
            _watcher.Error += (_, _) => _overflow(_rule);
            _watcher.EnableRaisingEvents = true;
        }

        public static FolderSubscription Create(Rule rule,
            Action<Rule, string, string, string> changed,
            Action<Rule> overflow) => new(rule.Clone(), changed, overflow);

        public bool Matches(Rule rule) =>
            string.Equals(ReadString(_rule.Trigger.Params, "path"),
                ReadString(rule.Trigger.Params, "path"), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(_watcher.Filter, ReadString(rule.Trigger.Params, "filter"),
                StringComparison.OrdinalIgnoreCase) &&
            _watcher.IncludeSubdirectories ==
            (rule.Trigger.Params["includeSubdirectories"]?.GetValue<bool>() == true) &&
            _selectedEvents.SetEquals(ReadEvents(rule.Trigger.Params));

        public bool TryDebounce(string change)
        {
            lock (_debounceGate)
            {
                DateTimeOffset now = DateTimeOffset.Now;
                if (now - _lastWindowStart < TimeSpan.FromSeconds(5))
                {
                    return false;
                }
                _lastWindowStart = now;
                _windowEvent = change;
                return true;
            }
        }

        public void Dispose() => _watcher.Dispose();

        private void Emit(string change, string fullPath, string oldFullPath)
        {
            if (_selectedEvents.Contains(change))
            {
                _changed(_rule, change, fullPath, oldFullPath);
            }
        }

        private static HashSet<string> ReadEvents(JsonObject parameters) =>
            parameters["events"] is JsonArray events
                ? new HashSet<string>(events.Select(node => node?.ToString() ?? ""),
                    StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(["created", "changed", "deleted", "renamed"],
                    StringComparer.OrdinalIgnoreCase);
    }
}
