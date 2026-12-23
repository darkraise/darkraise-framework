using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks.Sources;

namespace Darkraise.Remote.Testing;

// The wait of one operation at a time, used again and again, so that waiting allocates nothing. Its owner parks it and takes
// it out under the lock that it gives; whoever took it out ends it, after leaving that lock. A token that is cancelled takes
// it out too.
[Experimental("DRREMOTE001")]
internal sealed class MemoryDuplexWait(Lock gate) : IValueTaskSource<int>, IValueTaskSource
{
    private ManualResetValueTaskSourceCore<int> _source = new() { RunContinuationsAsynchronously = true };
    private CancellationTokenRegistration _registration;

    // This and the next two are for whoever holds the lock.
    public bool IsParked { get; private set; }

    public void Park()
    {
        _source.Reset();
        IsParked = true;
    }

    // Whether there was a wait, which is then the caller's to end.
    public bool TakeOut()
    {
        bool wasParked = IsParked;
        IsParked = false;
        return wasParked;
    }

    public void Complete(int result) => _source.SetResult(result);

    public void Fail(Exception error) => _source.SetException(error);

    // What the caller of the parked operation gets, once the lock was left. The wait may have ended by then.
    public ValueTask<int> ResultAsync(CancellationToken cancellationToken) => new(this, Watch(cancellationToken));

    public ValueTask DoneAsync(CancellationToken cancellationToken) => new(this, Watch(cancellationToken));

    public ValueTaskSourceStatus GetStatus(short token) => _source.GetStatus(token);

    public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
        _source.OnCompleted(continuation, state, token, flags);

    int IValueTaskSource<int>.GetResult(short token) => Finish(token);

    void IValueTaskSource.GetResult(short token) => Finish(token);

    // Disposing the registration waits for a callback that runs, so none of an ended wait can meet the next one.
    private int Finish(short token)
    {
        _registration.Dispose();
        return _source.GetResult(token);
    }

    private short Watch(CancellationToken cancellationToken)
    {
        short version = _source.Version;
        _registration = cancellationToken.UnsafeRegister(
            static (state, token) => ((MemoryDuplexWait)state!).OnCancelled(token),
            this
        );
        return version;
    }

    private void OnCancelled(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!TakeOut())
            {
                return;
            }
        }

        Fail(new OperationCanceledException(cancellationToken));
    }
}
