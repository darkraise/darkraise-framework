using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Channels;

// The channels of one connection (RFC 4254): gives each one its id, takes the peer's messages to it, and gives the link the
// packets of all of them one at a time.
//
// Threads. The link calls OnPacket on its receiving loop and TakePacket on its sending loop, both at the same time. Everything
// else comes from the users of the channels, on any thread, and from the callbacks of the tokens they pass.
//
// There are two kinds of lock. No code holds two locks at once, so there is no order between them to keep.
//
// - The multiplexer's lock guards the table of the channels, the free ids, the ready queue, why the connection ended, and what
//   belongs to no channel: this side's global requests, and the answers owed to the peer's requests and opens.
// - Each channel's lock guards that channel: its state, both of its windows, what it has received, its writes and requests, and
//   the answers it owes.
//
// Three things are counted across all of them, by atomic operations: the answers owed, the budget of the windows and the
// smallest round trip. `_turn` and `_served` belong to the sending loop alone.
//
// Under a lock the state changes and bytes are copied, out of and into the memory of callers. Whatever may run other code or
// take another lock comes after it was left: ending a wait, calling a sink, logging, queueing a channel, asking the link to
// send.
//
// Whoever takes a waiting read, write or request out of the state is the one who ends it, so each is ended once: the receiving
// loop with data, an answer or the peer's end; the sending loop when the last byte is in a packet; the callback of a token;
// whoever closes the channel. Its caller goes on on the thread pool and never inside the call that has ended its wait, because
// every source here runs continuations asynchronously. So no caller ever runs on a loop. A sink and the logger do: neither may
// block, and a sink may not throw. A breach of the protocol is an exception out of OnPacket, which ends the connection.
//
// Sending is pulled. What makes a channel sendable marks it as ready under its lock; whoever has set the mark queues the
// channel and then calls RequestSend, so it stands in the queue once and nothing waits there unasked for. Only the end of a
// channel queues it again although it is marked, and before anybody hears of that end: the CLOSE then leaves ahead of every
// channel that is opened from there on.
//
// TakePacket gives what belongs to no channel first. Then the ready channels have their turns, one behind the other: a turn is
// all that the channel has to say that is not data, and then one packet of data. So a keystroke waits for one packet of each
// other channel, and never for the rest of a transfer. A channel that has more data goes back into the queue only when the
// link asks for the next packet: what became ready while the last one was on its way goes ahead of it.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelMultiplexer : ISshPacketHandler
{
    private readonly Lock _gate = new();

    // By the id. Null where one is free.
    private readonly List<SshChannel?> _channels = [];
    private readonly Stack<uint> _freeIds = new();

    private readonly Queue<SshChannel> _ready = new();
    private readonly SshChannelRequests<ReadOnlyMemory<byte>?> _requests;

    // Answers owed to the peer that belong to no channel: failures for its global requests, and refusals by the peer's id.
    private int _owedRequestFailures;
    private readonly Queue<uint> _refusedOpens = new();

    // Why the connection ended, once it has.
    private SshChannelEnd? _end;

    // All answers owed to the peer, those of the channels too.
    private int _owed;

    // The channel whose turn goes on with the next packet, and the one whose turn has ended with a packet of data although
    // it has more. At most one of them is set.
    private SshChannel? _turn;
    private SshChannel? _served;

    // It does not attach itself to the link: the login does that, inside the message that ends it.
    public SshChannelMultiplexer(ISshPacketLink link)
    {
        ArgumentNullException.ThrowIfNull(link);
        Link = link;
        Budget = new SshChannelBudget(link.Limits);
        RoundTrip = new SshChannelRoundTrip(link.Time);
        _requests = new SshChannelRequests<ReadOnlyMemory<byte>?>(_gate);
    }

    // The channels that count against RemoteLimits.MaxChannels.
    public int Count => Budget.Count;

    internal ISshPacketLink Link { get; }

    internal SshChannelBudget Budget { get; }

    internal SshChannelRoundTrip RoundTrip { get; }

    // Opens a channel. `extra` is what stands behind the maximum packet in CHANNEL_OPEN; it is copied before this returns. With
    // a sink the channel has no buffer for its data. An open that is cancelled after it was sent closes the channel as soon as
    // the peer has confirmed it.
    public Task<SshChannel> OpenAsync(
        string type,
        ReadOnlyMemory<byte> extra,
        SshErrorOutput errorOutput,
        IRemoteByteSink? sink,
        CancellationToken cancellationToken
    ) => OpenAsync(type, what: null, extra, errorOutput, sink, cancellationToken);

    // The same for a channel that its user knows by other words than its type. `what` is what the message of a refusal calls it,
    // such as "a tunnel to host:80", and may hold nothing that a terminal or a log cannot take.
    public Task<SshChannel> OpenAsync(
        string type,
        string? what,
        ReadOnlyMemory<byte> extra,
        SshErrorOutput errorOutput,
        IRemoteByteSink? sink,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(type);
        byte[] message = SshChannelMessages.Open(type, Link.Limits.MaxChannelPacketLength, extra.Span);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<SshChannel>(cancellationToken);
        }

        SshChannel channel;
        lock (_gate)
        {
            if (_end is not null)
            {
                return _end.Opens;
            }

            if (!Budget.TryOpen(out int window))
            {
                return Task.FromException<SshChannel>(Full());
            }

            if (!_freeIds.TryPop(out uint id))
            {
                id = (uint)_channels.Count;
                _channels.Add(null);
            }

            channel = new SshChannel(this, id, type, what, window, message, errorOutput, sink);
            _channels[(int)id] = channel;
        }

        return channel.OpenAsync(cancellationToken);
    }

    // Sends a global request and returns what the peer's success carries, or null when it refused. The message is queued before
    // this returns, so requests leave in the order of the calls.
    public Task<ReadOnlyMemory<byte>?> RequestAsync(string name, ReadOnlyMemory<byte> extra, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        byte[] message = SshChannelMessages.GlobalRequest(name, extra.Span);
        var request = new SshChannelRequest<ReadOnlyMemory<byte>?>(message, wantsAnswer: true, _requests.Withdraw);
        request.CancelWith(cancellationToken);
        SshChannelEnd? end;
        lock (_gate)
        {
            end = _end;
            if (end is null)
            {
                _requests.Add(request);
            }
        }

        if (end is null)
        {
            Link.RequestSend();
        }
        else
        {
            request.FailLike(end.GlobalRequests);
        }

        return request.Answer;
    }

    public bool OnPacket(ReadOnlySpan<byte> payload)
    {
        switch (payload[0])
        {
            case SshMessage.GlobalRequest:
                OnGlobalRequest(payload);
                return true;
            case SshMessage.RequestSuccess:
            case SshMessage.RequestFailure:
                OnRequestAnswered(payload);
                return true;
            case SshMessage.ChannelOpen:
                OnOpen(payload);
                return true;
            case SshMessage.ChannelOpenConfirmation:
                OnConfirmation(payload);
                return true;
            case SshMessage.ChannelOpenFailure:
                OnOpenFailure(payload);
                return true;
            case SshMessage.ChannelWindowAdjust:
                OnWindowAdjust(payload);
                return true;
            case SshMessage.ChannelData:
            case SshMessage.ChannelExtendedData:
                OnData(payload);
                return true;
            case SshMessage.ChannelEof:
            case SshMessage.ChannelClose:
                OnEnd(payload);
                return true;
            case SshMessage.ChannelRequest:
                OnChannelRequest(payload);
                return true;
            case SshMessage.ChannelSuccess:
            case SshMessage.ChannelFailure:
                OnReply(payload);
                return true;
            default:
                return false;
        }
    }

    public int TakePacket(Span<byte> destination)
    {
        while (true)
        {
            SshChannel? channel = _turn;
            lock (_gate)
            {
                if (_served is not null)
                {
                    _ready.Enqueue(_served);
                    _served = null;
                }

                int length = TakeOwn(destination);
                if (length > 0)
                {
                    return length;
                }

                if (channel is null && !_ready.TryDequeue(out channel))
                {
                    return 0;
                }
            }

            int taken = channel.Take(destination, out SshChannelTurn turn);
            _turn = turn == SshChannelTurn.GoesOn ? channel : null;
            _served = turn == SshChannelTurn.Again ? channel : null;

            // Nothing was left in a channel that was closed, or whose write was withdrawn, while it stood in the queue. The
            // others behind it still have something, so 0 is no answer yet.
            if (taken > 0)
            {
                return taken;
            }
        }
    }

    public void OnClosed(RemoteException? cause)
    {
        var end = new SshChannelEnd(
            cause ?? new RemoteConnectionException("This side has closed the connection.", isTransient: false, Link.Endpoint)
        );
        SshChannelRequest<ReadOnlyMemory<byte>?>[] requests;
        SshChannel?[] channels;
        lock (_gate)
        {
            _end = end;
            requests = _requests.TakeAll();
            channels = [.. _channels];
        }

        foreach (SshChannelRequest<ReadOnlyMemory<byte>?> request in requests)
        {
            request.FailLike(end.GlobalRequests);
        }

        foreach (SshChannel? channel in channels)
        {
            channel?.OnConnectionEnded(end);
        }
    }

    // The channel has something to send. Called without a lock, by whoever has marked it ready or has ended it.
    internal void Enqueue(SshChannel channel)
    {
        lock (_gate)
        {
            _ready.Enqueue(channel);
        }

        Link.RequestSend();
    }

    // The channel's id names nothing any more and may be used again.
    internal void Release(SshChannel channel)
    {
        lock (_gate)
        {
            _channels[(int)channel.Id] = null;
            _freeIds.Push(channel.Id);
        }
    }

    // One more answer waits to leave. A peer that asks and does not read could make any number of them. Called under either
    // lock.
    internal void Owe()
    {
        int most = Link.Limits.MaxPendingReplies;
        if (Interlocked.Increment(ref _owed) > most)
        {
            throw RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxPendingReplies), most, Link.Endpoint);
        }
    }

    // One of them is in a packet.
    internal void Pay() => Interlocked.Decrement(ref _owed);

    // What the peer did wrong, as the end of a sentence.
    internal RemoteProtocolException Breach(uint id, string what) =>
        new(string.Create(CultureInfo.InvariantCulture, $"On channel {id} the server {what}."), Link.Endpoint);

    internal RemoteProtocolException NotInState(string message, uint id) =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The server sent {message} for channel {id}, which is not in the state for it."
            ),
            Link.Endpoint
        );

    // Under the lock: the next of the messages that belong to no channel.
    private int TakeOwn(Span<byte> destination)
    {
        if (_requests.HasUnsent)
        {
            _ = _requests.Send(destination, RoundTrip.Now, out int length);
            return length;
        }

        if (_owedRequestFailures > 0)
        {
            _owedRequestFailures--;
            Pay();
            return SshChannelMessages.WriteRequestFailure(destination);
        }

        if (_refusedOpens.TryDequeue(out uint peerId))
        {
            Pay();
            return SshChannelMessages.WriteOpenFailure(destination, peerId);
        }

        return 0;
    }

    // No global request of the peer means anything here, its keep-alive included: any that wants an answer gets a failure,
    // which is what a keep-alive wants to see.
    private void OnGlobalRequest(ReadOnlySpan<byte> payload)
    {
        WireReader reader = Read(payload, "GLOBAL_REQUEST");
        _ = reader.ReadString();
        if (!reader.ReadBoolean())
        {
            return;
        }

        lock (_gate)
        {
            Owe();
            _owedRequestFailures++;
        }

        Link.RequestSend();
    }

    private void OnRequestAnswered(ReadOnlySpan<byte> payload)
    {
        bool isSuccess = payload[0] == SshMessage.RequestSuccess;
        if (!isSuccess)
        {
            Read(payload, "REQUEST_FAILURE").ExpectEnd();
        }

        SshChannelRequest<ReadOnlyMemory<byte>?>? request;
        lock (_gate)
        {
            request = _requests.TakeAnswered();
        }

        if (request is null)
        {
            return;
        }

        RoundTrip.Measure(request.SentAt);
        if (isSuccess)
        {
            request.Complete(new ReadOnlyMemory<byte>(payload[1..].ToArray()));
        }
        else
        {
            request.Complete(null);
        }
    }

    // Every channel the peer wants to open is refused. Only its id is kept until the refusal leaves.
    private void OnOpen(ReadOnlySpan<byte> payload)
    {
        WireReader reader = Read(payload, "CHANNEL_OPEN");
        ReadOnlySpan<byte> type = reader.ReadString();
        uint peerId = reader.ReadUInt32();
        _ = reader.ReadUInt32();
        ExpectPacketLength(reader.ReadUInt32());
        lock (_gate)
        {
            Owe();
            _refusedOpens.Enqueue(peerId);
        }

        Link.RequestSend();
        SshChannelLog.Refused(Link, type);
    }

    // What stands behind the maximum packet belongs to the type of the channel. No type that this side opens has any of it.
    private void OnConfirmation(ReadOnlySpan<byte> payload)
    {
        const string Name = "CHANNEL_OPEN_CONFIRMATION";
        WireReader reader = Read(payload, Name);
        SshChannel channel = Expect(reader.ReadUInt32(), Name);
        uint peerId = reader.ReadUInt32();
        uint window = reader.ReadUInt32();
        uint packet = reader.ReadUInt32();
        ExpectPacketLength(packet);
        channel.OnConfirmed(peerId, window, packet);
    }

    private void OnOpenFailure(ReadOnlySpan<byte> payload)
    {
        const string Name = "CHANNEL_OPEN_FAILURE";
        WireReader reader = Read(payload, Name);
        SshChannel channel = Expect(reader.ReadUInt32(), Name);
        uint code = reader.ReadUInt32();
        ReadOnlySpan<byte> text = reader.ReadString();
        _ = reader.ReadString();
        reader.ExpectEnd();
        channel.OnRefused(code, text);
    }

    // An adjustment, a request and an answer may come for a channel that both sides have closed: OpenSSH's server sends its
    // keep-alive on one that it has closed itself. They are dropped.
    private void OnWindowAdjust(ReadOnlySpan<byte> payload)
    {
        WireReader reader = Read(payload, "CHANNEL_WINDOW_ADJUST");
        SshChannel? channel = Find(reader.ReadUInt32());
        uint bytes = reader.ReadUInt32();
        reader.ExpectEnd();
        channel?.OnWindowAdjust(bytes);
    }

    private void OnData(ReadOnlySpan<byte> payload)
    {
        bool isExtended = payload[0] == SshMessage.ChannelExtendedData;
        string name = isExtended ? "CHANNEL_EXTENDED_DATA" : "CHANNEL_DATA";
        WireReader reader = Read(payload, name);
        SshChannel channel = Expect(reader.ReadUInt32(), name);
        uint? type = isExtended ? reader.ReadUInt32() : null;
        ReadOnlySpan<byte> data = reader.ReadString();
        reader.ExpectEnd();
        channel.OnData(data, type);
    }

    private void OnEnd(ReadOnlySpan<byte> payload)
    {
        bool isClose = payload[0] == SshMessage.ChannelClose;
        string name = isClose ? "CHANNEL_CLOSE" : "CHANNEL_EOF";
        WireReader reader = Read(payload, name);
        SshChannel channel = Expect(reader.ReadUInt32(), name);
        reader.ExpectEnd();
        if (isClose)
        {
            channel.OnClose();
        }
        else
        {
            channel.OnEof();
        }
    }

    private void OnChannelRequest(ReadOnlySpan<byte> payload)
    {
        WireReader reader = Read(payload, "CHANNEL_REQUEST");
        SshChannel? channel = Find(reader.ReadUInt32());
        ReadOnlySpan<byte> type = reader.ReadString();
        bool wantsReply = reader.ReadBoolean();
        TerminalExit exit = default;
        if (type.SequenceEqual("exit-status"u8))
        {
            exit = new TerminalExit(ExitCode: unchecked((int)reader.ReadUInt32()));
            reader.ExpectEnd();
        }
        else if (type.SequenceEqual("exit-signal"u8))
        {
            // The signal's name; whether a core was dumped, a text and its language say nothing that TerminalExit has.
            exit = new TerminalExit(Signal: RemoteText.Escape(reader.ReadString()));
            _ = reader.ReadBoolean();
            _ = reader.ReadString();
            _ = reader.ReadString();
            reader.ExpectEnd();
        }

        channel?.OnRequest(exit, wantsReply);
    }

    private void OnReply(ReadOnlySpan<byte> payload)
    {
        bool isSuccess = payload[0] == SshMessage.ChannelSuccess;
        WireReader reader = Read(payload, isSuccess ? "CHANNEL_SUCCESS" : "CHANNEL_FAILURE");
        SshChannel? channel = Find(reader.ReadUInt32());
        reader.ExpectEnd();
        channel?.OnReply(isSuccess);
    }

    // A reader over the fields of the message, behind its number.
    private WireReader Read(ReadOnlySpan<byte> payload, string name) => new(payload[1..], name, Link.Endpoint);

    private SshChannel? Find(uint id)
    {
        lock (_gate)
        {
            return id < (uint)_channels.Count ? _channels[(int)id] : null;
        }
    }

    private SshChannel Expect(uint id, string message) => Find(id) ?? throw NotInState(message, id);

    // With a maximum of zero nothing could ever be sent on the channel.
    private void ExpectPacketLength(uint length)
    {
        if (length == 0)
        {
            throw new RemoteProtocolException("The server announced a channel whose packets hold no data.", Link.Endpoint);
        }
    }

    private SshChannelException Full() =>
        new(
            string.Create(
                CultureInfo.InvariantCulture,
                $"The channel was not opened, because {nameof(RemoteLimits.MaxChannels)} is {Link.Limits.MaxChannels} and there are as many."
            ),
            SshChannelOpenFailure.ResourceShortage,
            Link.Endpoint
        );
}
