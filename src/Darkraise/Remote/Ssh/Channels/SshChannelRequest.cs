using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// A message that a caller waits for: an open, a request of a channel or a global one, or a notification, which nobody answers
// and which is done when it is in a packet. Unlike a write it is rare, so it is made anew each time. `withdraw` takes it back
// when its token fires, under its owner's lock, and says whether the cancellation counts: false when the answer came first.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelRequest<TAnswer>
{
    private readonly TaskCompletionSource<TAnswer> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly byte[] _message;
    private readonly Func<SshChannelRequest<TAnswer>, bool> _withdraw;
    private CancellationTokenRegistration _registration;

    public SshChannelRequest(byte[] message, bool wantsAnswer, Func<SshChannelRequest<TAnswer>, bool> withdraw)
    {
        _message = message;
        _withdraw = withdraw;
        WantsAnswer = wantsAnswer;
        Node = new LinkedListNode<SshChannelRequest<TAnswer>>(this);
    }

    public Task<TAnswer> Answer => _answer.Task;

    public bool WantsAnswer { get; }

    // Gets the peer's answer ahead of whoever waits for it, and also when nobody does any more because the token has fired. The
    // receiving loop calls it.
    public Action<TAnswer>? OnAnswer { get; init; }

    // Its place among the messages that have not left yet.
    public LinkedListNode<SshChannelRequest<TAnswer>> Node { get; }

    // Somebody has taken it upon himself to end it: a loop with its answer or its packet, a close, or its own token. Guarded by
    // the owner's lock.
    public bool IsTaken { get; set; }

    // When the message was written, on the clock of SshChannelRoundTrip.
    public long SentAt { get; private set; }

    // Called without a lock, because a token that has fired already withdraws the request at once.
    public void CancelWith(CancellationToken cancellationToken)
    {
        _registration = cancellationToken.UnsafeRegister(
            static (state, token) => ((SshChannelRequest<TAnswer>)state!).OnCancelled(token),
            this
        );

        // The connection may have ended it before the registration was there to be removed. The barrier keeps the store above
        // ahead of the read below: without it both sides could miss each other, and the registration would stay.
        Interlocked.MemoryBarrier();
        if (_answer.Task.IsCompleted)
        {
            _registration.Unregister();
        }
    }

    // Writes the message into a packet and returns its length.
    public int Write(Span<byte> destination, long now)
    {
        SentAt = now;
        _message.CopyTo(destination);
        return _message.Length;
    }

    // Complete, Fail and FailLike are called without a lock, and change nothing when the request has ended already.
    public void Complete(TAnswer answer)
    {
        if (_answer.TrySetResult(answer))
        {
            _registration.Unregister();
        }
    }

    public void Fail(Exception error)
    {
        if (_answer.TrySetException(error))
        {
            // Nobody may be awaiting it, when the caller sent several requests and the first one failed.
            _ = _answer.Task.Exception;
            _registration.Unregister();
        }
    }

    // Ends it as this task has failed, with the task's own record of the exception (SshChannelEnd).
    public void FailLike(Task<TAnswer> failed)
    {
        _ = failed.Exception;
        if (_answer.TrySetFromTask(failed))
        {
            _ = _answer.Task.Exception;
            _registration.Unregister();
        }
    }

    private void OnCancelled(CancellationToken cancellationToken)
    {
        if (_withdraw(this))
        {
            _answer.TrySetCanceled(cancellationToken);
        }
    }
}
