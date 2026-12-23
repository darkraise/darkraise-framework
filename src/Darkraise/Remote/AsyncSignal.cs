using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks.Sources;

namespace Darkraise.Remote;

// Wakes one loop. A Set while nobody waits is remembered, and any number of them make one wake: the loop looks at
// everything it serves after each wait, so whatever was stored before a Set is seen after the wait that this Set ends.
// Neither call allocates or takes a lock. The loop continues on the thread pool and never inside Set, whose caller may hold
// a lock of its own.
[Experimental("DRREMOTE001")]
internal sealed class AsyncSignal : IValueTaskSource
{
    private const int Idle = 0;
    private const int Signalled = 1;
    private const int Parked = 2;

    // Idle to Parked and Signalled to Idle are the waiter's steps, any state to Signalled is Set's. The Set that finds
    // Parked is the only one that completes the source, so each parked wait is completed exactly once.
    private int _state;
    private ManualResetValueTaskSourceCore<bool> _source = new() { RunContinuationsAsynchronously = true };

    // From any thread.
    public void Set()
    {
        if (Interlocked.Exchange(ref _state, Signalled) == Parked)
        {
            _source.SetResult(true);
        }
    }

    // One waiter at a time, and the task it gets is awaited once. Done at once when Set was called since the last wait
    // ended.
    public ValueTask WaitAsync()
    {
        switch (Interlocked.CompareExchange(ref _state, Parked, Idle))
        {
            case Idle:
                return new ValueTask(this, _source.Version);
            case Signalled:
                Interlocked.Exchange(ref _state, Idle);
                return ValueTask.CompletedTask;
            default:
                throw new InvalidOperationException("The signal has a waiter already.");
        }
    }

    // The wait ends here. The source is made new before the state goes back to Idle, from where the next wait hands it out;
    // the exchange reads what the last Set wrote, so everything stored before that Set is visible from here on.
    void IValueTaskSource.GetResult(short token)
    {
        _source.GetResult(token);
        _source.Reset();
        Interlocked.Exchange(ref _state, Idle);
    }

    ValueTaskSourceStatus IValueTaskSource.GetStatus(short token) => _source.GetStatus(token);

    void IValueTaskSource.OnCompleted(
        Action<object?> continuation,
        object? state,
        short token,
        ValueTaskSourceOnCompletedFlags flags
    ) => _source.OnCompleted(continuation, state, token, flags);
}
