using System.Diagnostics;
using System.Text.Json.Nodes;
using CustomTrigger.Execution;
using CustomTrigger.Models;

namespace CustomTrigger.Triggers;

public sealed class ProcessWatcher : IDisposable
{
    private readonly TriggerRouter _router;
    private readonly System.Threading.Timer _timer;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Dictionary<string, HashSet<string>> _known = new(StringComparer.OrdinalIgnoreCase);
    private bool _started;

    public ProcessWatcher(TriggerRouter router)
    {
        _router = router;
        _timer = new Timer(_ => _ = PollAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_started)
        {
            return;
        }
        _started = true;
        _known = Snapshot();
        _timer.Change(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        _timer.Dispose();
        _gate.Dispose();
    }

    private async Task PollAsync()
    {
        if (!await _gate.WaitAsync(0).ConfigureAwait(false))
        {
            return;
        }
        try
        {
            Dictionary<string, HashSet<string>> current = Snapshot();
            HashSet<string> names = new(_known.Keys, StringComparer.OrdinalIgnoreCase);
            names.UnionWith(current.Keys);
            foreach (string name in names)
            {
                HashSet<string> previous = _known.GetValueOrDefault(name) ?? [];
                HashSet<string> now = current.GetValueOrDefault(name) ?? [];
                string? added = now.Except(previous, StringComparer.Ordinal).FirstOrDefault();
                if (added is not null)
                {
                    await DispatchAsync(RuleTypes.ProcessStart, name, ParsePid(added))
                        .ConfigureAwait(false);
                }
                string? removed = previous.Except(now, StringComparer.Ordinal).FirstOrDefault();
                if (removed is not null)
                {
                    await DispatchAsync(RuleTypes.ProcessStop, name, ParsePid(removed))
                        .ConfigureAwait(false);
                }
            }
            _known = current;
        }
        finally
        {
            _gate.Release();
        }
    }

    private Task DispatchAsync(string type, string name, int? pid) =>
        _router.DispatchAsync(new TriggerEvent
        {
            TriggerType = type,
            Source = type,
            DeduplicationKey = $"{name}|{pid}|{DateTimeOffset.UtcNow.Ticks}",
            Data = new JsonObject
            {
                ["processName"] = name,
                ["pid"] = pid,
                ["hasPid"] = pid is not null
            }
        });

    private static int? ParsePid(string identity)
    {
        int separator = identity.IndexOf('|');
        return separator > 0 && int.TryParse(identity[..separator], out int pid) ? pid : null;
    }

    private static Dictionary<string, HashSet<string>> Snapshot()
    {
        Dictionary<string, HashSet<string>> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (Process process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId)
                {
                    continue;
                }
                string name = process.ProcessName + ".exe";
                string identity = $"{process.Id}|{process.StartTime.ToUniversalTime().Ticks}";
                if (!result.TryGetValue(name, out HashSet<string>? identities))
                {
                    identities = new HashSet<string>(StringComparer.Ordinal);
                    result[name] = identities;
                }
                identities.Add(identity);
            }
            catch (Exception exception) when (exception is InvalidOperationException
                                                  or System.ComponentModel.Win32Exception
                                                  or NotSupportedException)
            {
            }
            finally
            {
                process.Dispose();
            }
        }
        return result;
    }
}
