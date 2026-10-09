namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>
/// A token that cancels itself after a delay, driven by one owned thread.
/// </summary>
/// <remarks>
/// Not <c>CancellationTokenSource(TimeSpan)</c>: its timer callback runs on the thread pool, which the parallel
/// suite saturates, delaying cancellation by seconds. <see cref="Dispose"/> stops and joins the thread before
/// disposing the source, so the thread never touches a disposed source.
/// </remarks>
internal sealed class TimedCancellation : IDisposable
{
    readonly CancellationTokenSource _source = new();
    readonly ManualResetEventSlim _stop = new();
    readonly Thread _thread;
    bool _disposed;
    bool _disposeOnWorker;

    public TimedCancellation(int milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        Token = _source.Token;
        _thread = new Thread(() =>
        {
            if (!_stop.Wait(milliseconds))
                _source.Cancel();
            if (_disposeOnWorker)
                DisposeResources();
        })
        {
            IsBackground = true,
            Name = nameof(TimedCancellation),
        };
        _thread.Start();
    }

    public CancellationToken Token { get; }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _stop.Set();
        // Called from a token callback on the worker itself: joining would deadlock, and the source is still
        // inside Cancel, so the worker disposes it once Cancel returns.
        if (Thread.CurrentThread == _thread)
        {
            _disposeOnWorker = true;
            return;
        }
        _thread.Join();
        DisposeResources();
    }

    void DisposeResources()
    {
        _source.Dispose();
        _stop.Dispose();
    }
}
