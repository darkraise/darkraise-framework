using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// Which agent the server may reach over one connection, and for how long (RFC 9987 section 7). The server opens a channel for
// each program there that wants the agent, and the channel does not say from which session. So all sessions that forward an agent
// at the same time forward the same one, and they are kept as one group: it begins with the first of them and has ended when all
// of them have closed. The channels to the agent end with it, for the connection may go on without a terminal, and whoever
// controls the server would keep the use of the keys.
//
// Whether a session has closed is asked of its channel, whenever it matters. So whoever has disposed of a shell can forward
// another agent at once.
[Experimental("DRREMOTE001")]
internal sealed class SshAgentForwarder
{
    // The type that OpenSSH opens, and the one of RFC 9987.
    private static readonly string[] ChannelTypes = ["auth-agent@openssh.com", "agent-connect"];

    private readonly Lock _gate = new();
    private readonly ISshPacketLink _link;

    // The types of which the server has opened a channel while no session forwarded an agent.
    private readonly HashSet<string> _unasked = [];

    // Null when no session forwards an agent.
    private Group? _group;

    // Takes the server's channels for the agent from here on, also while no session forwards one.
    public SshAgentForwarder(ISshPacketLink link, SshChannelMultiplexer channels)
    {
        _link = link;
        foreach (string type in ChannelTypes)
        {
            channels.HandleOffers(type, OnOffer);
        }
    }

    // Has `open` open a session that forwards the agent. The server may open a channel for the agent before that is done, and
    // also when it has refused the session's request: OpenSSH grants that of the first session of a connection alone and lets
    // the later ones use the same socket.
    public async Task<SshChannel> OpenAsync(SshAgentConnector connector, Func<Task<SshChannel>> open)
    {
        var session = new Session();
        Join(connector, session);
        try
        {
            SshChannel channel = await open().ConfigureAwait(false);
            session.ClosesWith(channel.Completion);
            _ = FollowAsync(channel.Completion);
            return channel;
        }
        catch
        {
            session.ClosesWith(Task.CompletedTask);
            EndWhenOver();
            throw;
        }
    }

    private void Join(SshAgentConnector connector, Session session)
    {
        Group? over;
        lock (_gate)
        {
            over = TakeOver();
            if (_group is not null && !ReferenceEquals(_group.Connector, connector))
            {
                throw new InvalidOperationException(
                    "Another session of this connection forwards another agent. The server does not say which session wants the"
                        + " agent, so sessions that are open at the same time have to forward the same one."
                );
            }

            _group ??= new Group(connector);
            _group.Sessions.Add(session);
        }

        over?.End();
    }

    private async Task FollowAsync(Task closed)
    {
        await closed.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        EndWhenOver();
    }

    private void EndWhenOver()
    {
        Group? over;
        lock (_gate)
        {
            over = TakeOver();
        }

        over?.End();
    }

    // Under the lock. Forgets the sessions that have closed, and the group with the last of them, which the caller ends when he
    // has left the lock.
    private Group? TakeOver()
    {
        if (_group is not { } group)
        {
            return null;
        }

        group.Sessions.RemoveAll(static session => session.HasClosed);
        if (group.Sessions.Count > 0)
        {
            return null;
        }

        _group = null;
        return group;
    }

    // On the receiving loop.
    private void OnOffer(SshChannelOffer offer, ReadOnlySpan<byte> extra)
    {
        new WireReader(extra, "CHANNEL_OPEN", _link.Endpoint).ExpectEnd();
        Group? over;
        Group? group;
        bool isFirst;
        lock (_gate)
        {
            over = TakeOver();
            group = _group;
            isFirst = group is null && _unasked.Add(offer.ChannelType);
        }

        over?.End();
        if (group is not null)
        {
            _ = SshAgentForwarderChannel.ServeAsync(offer, group.Connector, _link, group.Ended);
            return;
        }

        // A server can ask without end, so only the first time is worth a warning.
        SshAgentForwarderLog.Unasked(_link, isFirst ? LogLevel.Warning : LogLevel.Debug, offer.ChannelType);
        SshAgentForwarderChannel.RefuseUnasked(offer);
    }

    // One session that forwards the agent, from before its channel is opened.
    private sealed class Session
    {
        // Completes when the session's channel has closed. Null while the session is being opened.
        private volatile Task? _closed;

        public bool HasClosed => _closed is { IsCompleted: true };

        public void ClosesWith(Task closed) => _closed = closed;
    }

    // The sessions that forward one agent at the same time.
    [SuppressMessage(
        "Design",
        "CA1001:Types that own disposable fields should be disposable",
        Justification = "The source holds no timer, and a channel that is being opened may still ask for its token at the end."
    )]
    private sealed class Group(SshAgentConnector connector)
    {
        private readonly CancellationTokenSource _ended = new();

        public SshAgentConnector Connector { get; } = connector;

        public List<Session> Sessions { get; } = [];

        // Cancelled when the last session has closed.
        public CancellationToken Ended => _ended.Token;

        // What is registered on the token runs on the thread pool: a connector is the application's, and this may be the
        // receiving loop. Nothing of that throws.
        public void End() => _ = _ended.CancelAsync();
    }
}
