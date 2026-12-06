using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Channels;

namespace CustomTrigger.Triggers;

internal sealed class IdlePhaseMachine
{
    private readonly object _gate = new();
    private string _phase;

    public IdlePhaseMachine(string initialPhase = "active")
    {
        _phase = Normalize(initialPhase);
    }

    public string CurrentPhase
    {
        get
        {
            lock (_gate)
            {
                return _phase;
            }
        }
    }

    public IdlePhaseTransition Observe(TimeSpan idleTime)
    {
        string next = idleTime >= TimeSpan.FromMinutes(IdleTriggerPolicy.ContinuousThresholdMinutes)
            ? "idle"
            : "active";
        lock (_gate)
        {
            string previous = _phase;
            _phase = next;
            return new IdlePhaseTransition(previous, next,
                !string.Equals(previous, next, StringComparison.Ordinal),
                idleTime);
        }
    }

    public void Reset(string phase)
    {
        lock (_gate)
        {
            _phase = Normalize(phase);
        }
    }

    private static string Normalize(string phase) =>
        string.Equals(phase, "idle", StringComparison.OrdinalIgnoreCase) ? "idle" : "active";
}

internal readonly record struct IdlePhaseTransition(
    string PreviousPhase,
    string Phase,
    bool Changed,
    TimeSpan IdleTime);

internal sealed class IdleDispatchWork(IdleTickTrace trace, TaskCompletionSource? completion)
{
    public IdleTickTrace Trace { get; } = trace;
    public TaskCompletionSource? Completion { get; } = completion;
}

internal sealed class IdleDispatchPump : IDisposable
{
    private readonly Channel<IdleDispatchWork> _channel =
        Channel.CreateUnbounded<IdleDispatchWork>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    private readonly Func<IdleTickTrace, Task> _dispatch;
    private readonly Action<string> _logError;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Task _worker;
    private bool _disposed;

    public IdleDispatchPump(Func<IdleTickTrace, Task> dispatch, Action<string> logError)
    {
        _dispatch = dispatch;
        _logError = logError;
        _worker = Task.Run(ProcessAsync);
    }

    public bool TryEnqueue(IdleDispatchWork work) => _channel.Writer.TryWrite(work);

    private async Task ProcessAsync()
    {
        await foreach (IdleDispatchWork work in
                       _channel.Reader.ReadAllAsync(_shutdown.Token).ConfigureAwait(false))
        {
            try
            {
                await _dispatch(work.Trace).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
            {
                work.Trace.SetDispatchError("idle dispatch canceled during shutdown");
                work.Completion?.TrySetCanceled(_shutdown.Token);
                break;
            }
            catch (Exception exception)
            {
                string message = $"{exception.GetType().Name}: {exception.Message}";
                work.Trace.SetDispatchError(message);
                Log(message);
                work.Completion?.TrySetException(exception);
                continue;
            }
            work.Completion?.TrySetResult();
        }
    }

    public void Log(string message)
    {
        try
        {
            _logError(message);
        }
        catch
        {
            // Logging must never terminate the dispatch pump.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _channel.Writer.TryComplete();
        _shutdown.Cancel();
        _shutdown.Dispose();
    }
}

internal sealed class IdleTraceSink
{
    private readonly ConcurrentQueue<IdleTickTrace> _ticks = new();
    private long _sequence;

    public IdleTickTrace Begin(TimeSpan idleTime, IdlePhaseTransition transition)
    {
        IdleTickTrace trace = new(
            Interlocked.Increment(ref _sequence),
            DateTimeOffset.Now,
            idleTime,
            transition);
        _ticks.Enqueue(trace);
        return trace;
    }

    public IReadOnlyList<IdleTickTraceSnapshot> Snapshot() =>
        _ticks.Select(trace => trace.Snapshot()).ToList();
}

internal sealed class IdleTickTrace
{
    private readonly object _gate = new();
    private readonly List<IdleRuleDispatchTrace> _dispatches = [];
    private bool _dispatchQueued;
    private string? _dispatchError;
    private DateTimeOffset? _dispatchCompletedAt;

    public IdleTickTrace(long sequence, DateTimeOffset timestamp, TimeSpan idleTime,
        IdlePhaseTransition transition)
    {
        Sequence = sequence;
        Timestamp = timestamp;
        IdleTime = idleTime;
        PreviousPhase = transition.PreviousPhase;
        CanonicalPhase = transition.Phase;
        CanonicalTransition = transition.Changed;
    }

    public long Sequence { get; }
    public DateTimeOffset Timestamp { get; }
    public TimeSpan IdleTime { get; }
    public string PreviousPhase { get; }
    public string CanonicalPhase { get; }
    public bool CanonicalTransition { get; }

    public void SetQueued(bool queued)
    {
        lock (_gate)
        {
            _dispatchQueued = queued;
        }
    }

    public void AddDispatches(IEnumerable<IdleRuleDispatchTrace> dispatches)
    {
        lock (_gate)
        {
            _dispatches.AddRange(dispatches);
            _dispatchCompletedAt = DateTimeOffset.Now;
        }
    }

    public void SetDispatchError(string message)
    {
        lock (_gate)
        {
            _dispatchError = message;
            _dispatchCompletedAt = DateTimeOffset.Now;
        }
    }

    public IdleTickTraceSnapshot Snapshot()
    {
        lock (_gate)
        {
            return new IdleTickTraceSnapshot(
                Sequence,
                Timestamp,
                IdleTime,
                PreviousPhase,
                CanonicalPhase,
                CanonicalTransition,
                _dispatchQueued,
                _dispatches.ToList(),
                _dispatchError,
                _dispatchCompletedAt);
        }
    }
}

internal sealed record IdleRuleDispatchTrace(
    string EventType,
    string RuleId,
    string RuleName,
    string Result,
    string? SkippedReason,
    IReadOnlyList<string> FailedSteps);

internal sealed record IdleTickTraceSnapshot(
    long Sequence,
    DateTimeOffset Timestamp,
    TimeSpan IdleTime,
    string PreviousPhase,
    string CanonicalPhase,
    bool CanonicalTransition,
    bool DispatchQueued,
    IReadOnlyList<IdleRuleDispatchTrace> Dispatches,
    string? DispatchError,
    DateTimeOffset? DispatchCompletedAt);

internal static class IdleDispatchErrors
{
    public static void TraceError(string message) =>
        Trace.TraceError($"CustomTrigger idle dispatch: {message}");
}
