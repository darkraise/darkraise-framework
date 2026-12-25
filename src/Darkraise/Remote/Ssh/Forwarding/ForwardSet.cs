using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

// The forwards of one SSH connection, or of one that is made again whenever it is lost. Whoever has made the set says which
// connection there is: Attach, Detach and End come one after the other, never two at a time.
//
// The set and all of its forwards have one lock. Under it they change their state and close what listens, so that a start, a
// stop, a loss and the next connection never meet halfway. Whatever may run other code comes after it: cutting connections,
// logging, and the handlers of the application, which run on the thread pool. A task that is ended under it goes on there too.
[Experimental("DRREMOTE001")]
internal sealed class ForwardSet(ISimpleLogger? logger, TimeProvider time, Func<int, TimeSpan>? retryDelay)
{
    private readonly List<SshForward> _forwards = [];

    public Lock Gate { get; } = new();

    public ISimpleLogger? Logger => logger;

    public TimeProvider Time => time;

    // How long before try n, from 1, of a forward that has failed after it had listened. Null: no forward starts by itself.
    public Func<int, TimeSpan>? RetryDelay => retryDelay;

    // The next two are read under the lock. The connection, while there is one.
    public ForwardOffers? Connection { get; private set; }

    // Set when there will be no other connection.
    public ForwardEnd? Ended { get; private set; }

    // In the order in which they were added.
    public IReadOnlyList<SshForward> Snapshot()
    {
        lock (Gate)
        {
            return [.. _forwards];
        }
    }

    public SshForward Add(SshForwardRequest request)
    {
        var forward = new SshForward(this, request);
        lock (Gate)
        {
            _forwards.Add(forward);
        }

        return forward;
    }

    public void Remove(SshForward forward)
    {
        lock (Gate)
        {
            _forwards.Remove(forward);
        }
    }

    // A connection is there, whose user is logged in. The forwards that were started and not stopped start again, and those that
    // somebody waits for start. It does not wait for them.
    public void Attach(SshChannelMultiplexer channels)
    {
        // Ahead of every request to listen, for the server may open a channel right behind its answer.
        var connection = new ForwardOffers(channels, logger);
        lock (Gate)
        {
            Connection = connection;
            foreach (SshForward forward in _forwards)
            {
                forward.OnAttached();
            }
        }
    }

    // The connection has ended. When this returns nothing listens on this machine, and what was accepted here is closed.
    public void Detach(RemoteException cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        var failed = new List<SshForward>();
        var runs = new List<ForwardRun>();
        lock (Gate)
        {
            Connection = null;
            foreach (SshForward forward in _forwards)
            {
                if (forward.OnDetached(cause, runs))
                {
                    failed.Add(forward);
                }
            }
        }

        foreach (ForwardRun run in runs)
        {
            run.Abort();
        }

        foreach (SshForward forward in failed)
        {
            ForwardLog.Failed(forward, cause);
        }
    }

    // There will be no connection any more. Whoever waits for one hears why, and so does whoever starts a forward from here on.
    public void End(Exception cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        var end = new ForwardEnd(cause);
        lock (Gate)
        {
            Ended = end;
            foreach (SshForward forward in _forwards)
            {
                forward.OnEnded(end);
            }
        }
    }
}
