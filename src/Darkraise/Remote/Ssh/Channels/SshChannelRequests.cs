using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

// The requests of one channel, or the global ones of a connection. An answer carries no name (RFC 4254 section 4), so it
// belongs to the oldest request that wants one. That is the oldest on the wire: a request goes behind the others that wait for
// their answer when it is written, not when it is made. The lock is the owner's, and is held for every member but Withdraw.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelRequests<TAnswer>(Lock gate)
{
    private readonly LinkedList<SshChannelRequest<TAnswer>> _unsent = new();
    private readonly Queue<SshChannelRequest<TAnswer>> _unanswered = new();

    public bool HasUnsent => _unsent.Count > 0;

    // One whose token had fired before is over already.
    public void Add(SshChannelRequest<TAnswer> request)
    {
        if (!request.IsTaken)
        {
            _unsent.AddLast(request.Node);
        }
    }

    // Writes the oldest request that has not left into a packet. It is returned, because a notification is done with that, and
    // its caller ends it after leaving the lock.
    public SshChannelRequest<TAnswer> Send(Span<byte> destination, long now, out int length)
    {
        SshChannelRequest<TAnswer> request = _unsent.First!.Value;
        _unsent.RemoveFirst();
        length = request.Write(destination, now);
        if (request.WantsAnswer)
        {
            _unanswered.Enqueue(request);
        }
        else
        {
            request.IsTaken = true;
        }

        return request;
    }

    // The request that the peer has answered, or null when none waits. One that was cancelled meanwhile is returned as well.
    public SshChannelRequest<TAnswer>? TakeAnswered()
    {
        if (!_unanswered.TryDequeue(out SshChannelRequest<TAnswer>? request))
        {
            return null;
        }

        request.IsTaken = true;
        return request;
    }

    // All that are left, for the caller to end after leaving the lock.
    public SshChannelRequest<TAnswer>[] TakeAll()
    {
        SshChannelRequest<TAnswer>[] requests = [.. _unanswered, .. _unsent];
        foreach (SshChannelRequest<TAnswer> request in requests)
        {
            request.IsTaken = true;
        }

        _unanswered.Clear();
        _unsent.Clear();
        return requests;
    }

    // Takes a request back for its token. One that has not left yet is not sent. One that has keeps its place until its answer
    // comes, which would otherwise be taken for the next one's.
    public bool Withdraw(SshChannelRequest<TAnswer> request)
    {
        lock (gate)
        {
            if (request.IsTaken)
            {
                return false;
            }

            request.IsTaken = true;
            if (request.Node.List is not null)
            {
                _unsent.Remove(request.Node);
            }

            return true;
        }
    }
}
