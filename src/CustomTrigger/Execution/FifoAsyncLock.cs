namespace CustomTrigger.Execution;

public sealed class FifoAsyncLock : IDisposable
{
    private readonly object _gate = new();
    private readonly Queue<TaskCompletionSource<bool>> _waiters = new();
    private bool _held;
    private bool _disposed;

    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        Task waiter;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_held)
            {
                _held = true;
                return;
            }
            TaskCompletionSource<bool> completion =
                new(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Enqueue(completion);
            waiter = completion.Task;
        }
        await waiter.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public void Release()
    {
        TaskCompletionSource<bool>? next = null;
        lock (_gate)
        {
            if (_disposed || !_held)
            {
                return;
            }
            if (_waiters.Count > 0)
            {
                next = _waiters.Dequeue();
            }
            else
            {
                _held = false;
            }
        }
        next?.TrySetResult(true);
    }

    public void Dispose()
    {
        TaskCompletionSource<bool>[] pending;
        lock (_gate)
        {
            _disposed = true;
            pending = _waiters.ToArray();
            _waiters.Clear();
            _held = false;
        }
        foreach (TaskCompletionSource<bool> completion in pending)
        {
            completion.TrySetCanceled();
        }
    }
}
