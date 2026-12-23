using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks.Sources;

namespace Darkraise.Remote.Ssh.Channels;

// What stands behind the ValueTask of a read or a write that has to wait. It is used again for the next one, so waiting
// allocates nothing. Under the channel's lock somebody takes the wait out of the channel's state: whoever did so ends it, once,
// after leaving the lock. The caller goes on on the thread pool, never inside Complete or Fail.
[Experimental("DRREMOTE001")]
internal abstract class SshChannelWait : IValueTaskSource<int>, IValueTaskSource
{
    private ManualResetValueTaskSourceCore<int> _source = new() { RunContinuationsAsynchronously = true };
    private CancellationTokenRegistration _registration;

    // The number of this use, which its ValueTask carries. The task of an earlier use is refused.
    public short Version => _source.Version;

    // Lets the token end the wait. It is called after the lock was left, because a token that has fired already runs
    // OnCancelled at once, and before the ValueTask is handed out, because taking the result disposes the registration.
    public void CancelWith(CancellationToken cancellationToken) =>
        _registration = cancellationToken.UnsafeRegister(
            static (state, token) => ((SshChannelWait)state!).OnCancelled(token),
            this
        );

    public void Complete(int result) => _source.SetResult(result);

    public void Fail(Exception error) => _source.SetException(error);

    // The token has fired. It takes the channel's lock and ends the wait, unless somebody else has taken it out.
    protected abstract void OnCancelled(CancellationToken cancellationToken);

    // The result was taken, and the next read or write may use this.
    protected abstract void OnTaken();

    int IValueTaskSource<int>.GetResult(short token) => Take(token);

    void IValueTaskSource.GetResult(short token) => Take(token);

    ValueTaskSourceStatus IValueTaskSource<int>.GetStatus(short token) => _source.GetStatus(token);

    ValueTaskSourceStatus IValueTaskSource.GetStatus(short token) => _source.GetStatus(token);

    void IValueTaskSource<int>.OnCompleted(
        Action<object?> continuation,
        object? state,
        short token,
        ValueTaskSourceOnCompletedFlags flags
    ) => _source.OnCompleted(continuation, state, token, flags);

    void IValueTaskSource.OnCompleted(
        Action<object?> continuation,
        object? state,
        short token,
        ValueTaskSourceOnCompletedFlags flags
    ) => _source.OnCompleted(continuation, state, token, flags);

    private int Take(short token)
    {
        // A task that is awaited twice, or whose result is taken too early, is its caller's mistake. It is refused here, before
        // it can end the use that is under way: GetStatus throws for the number of another one.
        if (_source.GetStatus(token) == ValueTaskSourceStatus.Pending)
        {
            throw new InvalidOperationException("The operation has not ended yet.");
        }

        // Dispose waits for a callback that is running. After Unregister one could still come, and would cancel the next use.
        // The callback takes the channel's lock, which nobody holds here.
        _registration.Dispose();
        _registration = default;
        try
        {
            return _source.GetResult(token);
        }
        finally
        {
            _source.Reset();
            OnTaken();
        }
    }
}
