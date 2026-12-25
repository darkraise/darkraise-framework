using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// One channel of the scripted server (RFC 4254 section 5): its windows, what it owes, and its end. The receiving loop brings
// what the client sends, the program sends through the streams of its session. A client that breaks a rule of the channel is
// a RemoteProtocolException.
// What a channel sends is put in the sender's queue under the channel's lock, so it leaves in the order that was decided
// there.
[Experimental("DRREMOTE001")]
internal sealed class PeerChannel
{
    // What OpenSSH grants a session, and the largest packet it takes.
    public const int Window = 2 * 1024 * 1024;
    public const int MaxPacket = 32 * 1024;

    // The most that a window may be (RFC 4254 section 5.2).
    private const long LargestWindow = uint.MaxValue;

    private readonly Lock _gate = new();
    private readonly SshServerPeerSender _sender;
    private readonly uint _clientNumber;
    private readonly int _maxSend;
    private readonly List<AsyncSignal> _writers = [];
    private readonly TaskCompletionSource<bool> _over = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // What the client still takes, what it may still send, and what was taken of that and not given back.
    private long _sendWindow;
    private long _receiveWindow = Window;
    private int _taken;

    private bool _hasSentEof;
    private bool _hasSentClose;
    private bool _hasClientEof;
    private bool _hasGone;

    public PeerChannel(
        SshServerPeerSender sender,
        string type,
        RemoteEndpoint? target,
        uint clientNumber,
        uint window,
        uint maxPacket
    )
    {
        _sender = sender;
        _clientNumber = clientNumber;
        _sendWindow = window;
        _maxSend = (int)Math.Min(maxPacket, MaxPacket);

        // The window bounds what waits here, so there is always room.
        Input = new MemoryDuplexPipe(Window, TimeSpan.Zero, TimeProvider.System, GiveBack);
        Session = new PeerSession(this, type, target);
    }

    public MemoryDuplexPipe Input { get; }

    public PeerSession Session { get; }

    // The client has opened a session, and not another type. This server opens none.
    public bool IsSession => Session.ChannelType == "session";

    // Ends with true when the client has closed the channel, and with false when the connection ended before that.
    public Task<bool> ClosedByClient => _over.Task;

    // The client has closed the channel, or the connection has ended.
    public bool HasGone
    {
        get
        {
            lock (_gate)
            {
                return _hasGone;
            }
        }
    }

    // A signal that is set whenever a write that waits for a window should look again.
    public AsyncSignal WatchWindow()
    {
        var changed = new AsyncSignal();
        lock (_gate)
        {
            _writers.Add(changed);
        }

        return changed;
    }

    // Puts as much in packets as the client has a window for, and returns how much that is.
    public int Send(ReadOnlySpan<byte> data, uint? type)
    {
        int sent = 0;
        lock (_gate)
        {
            if (_hasGone || _hasSentClose)
            {
                throw new IOException("The channel is closed.");
            }

            if (_hasSentEof)
            {
                throw new InvalidOperationException("The program has ended its output.");
            }

            while (sent < data.Length && _sendWindow > 0)
            {
                int count = (int)Math.Min(Math.Min(_sendWindow, _maxSend), data.Length - sent);
                _sender.EnqueueData(_clientNumber, type, data.Slice(sent, count));
                _sendWindow -= count;
                sent += count;
            }
        }

        _sender.Flush();
        return sent;
    }

    // A request that wants no reply. On a closed channel it is dropped.
    public void SendRequest(string type, ReadOnlySpan<byte> fields)
    {
        using var request = new WireBuffer();
        request.WriteByte(SshMessage.ChannelRequest);
        request.WriteUInt32(_clientNumber);
        request.WriteText(type);
        request.WriteBoolean(false);
        request.WriteBytes(fields);
        lock (_gate)
        {
            if (!_hasSentClose)
            {
                _sender.Enqueue(request.Span);
            }
        }

        _sender.Flush();
    }

    public void SendEof()
    {
        lock (_gate)
        {
            EndOutput();
        }

        _sender.Flush();
    }

    // The program has returned.
    public void Close()
    {
        lock (_gate)
        {
            EndOutput();
            SayClose();
        }

        _sender.Flush();
    }

    // The rest is the receiving loop's, which flushes the sender when it is through with a packet.
    public void OnAdjust(uint count)
    {
        lock (_gate)
        {
            _sendWindow += count;
            Require(_sendWindow <= LargestWindow, "a window past 2^32 - 1");
            WakeWriters();
        }
    }

    public void OnData(ReadOnlySpan<byte> data)
    {
        if (TakeWindow(data.Length))
        {
            Require(Input.TryWrite(data), "data past the window of the channel");
        }
    }

    // This server has no use for extended data of a client.
    public void OnExtendedData(int length)
    {
        if (TakeWindow(length))
        {
            GiveBack(length);
        }
    }

    public void OnEof()
    {
        lock (_gate)
        {
            Require(!_hasClientEof, "a second EOF on a channel");
            _hasClientEof = true;
        }

        Input.End();
    }

    // The client's CLOSE is answered once, unless it is the answer to ours. The channel is over with it.
    public void OnClose()
    {
        lock (_gate)
        {
            SayClose();
            _hasGone = true;
            WakeWriters();
        }

        Input.End();
        _over.TrySetResult(true);
    }

    public void Answer(bool isAccepted)
    {
        lock (_gate)
        {
            if (!_hasSentClose)
            {
                Say(isAccepted ? SshMessage.ChannelSuccess : SshMessage.ChannelFailure);
            }
        }
    }

    // The connection has ended.
    public void Lose()
    {
        lock (_gate)
        {
            _hasGone = true;
            WakeWriters();
        }

        Input.End();
        _over.TrySetResult(false);
    }

    private static void Require(bool isRight, string fault)
    {
        if (!isRight)
        {
            throw new RemoteProtocolException($"The client broke the protocol: it sent {fault}.");
        }
    }

    // Counts data against the window. False: nobody reads it, because the server has closed the channel.
    private bool TakeWindow(int length)
    {
        lock (_gate)
        {
            _receiveWindow -= length;
            Require(length <= MaxPacket, "a packet of data longer than the channel takes");
            Require(_receiveWindow >= 0, "data past the window of the channel");
            Require(!_hasClientEof, "data behind the EOF of a channel");
            return !_hasSentClose;
        }
    }

    // The program took so much, on whatever thread that is. The window goes back when half of it is used up.
    private void GiveBack(int count)
    {
        lock (_gate)
        {
            _taken += count;
            if (_taken < Window / 2 || _hasClientEof || _hasSentClose)
            {
                return;
            }

            Span<byte> adjustment = stackalloc byte[9];
            adjustment[0] = SshMessage.ChannelWindowAdjust;
            BinaryPrimitives.WriteUInt32BigEndian(adjustment[1..], _clientNumber);
            BinaryPrimitives.WriteInt32BigEndian(adjustment[5..], _taken);
            _receiveWindow += _taken;
            _taken = 0;
            _sender.Enqueue(adjustment);
        }

        _sender.Flush();
    }

    // The rest is for whoever holds the lock.
    private void EndOutput()
    {
        if (!_hasSentEof && !_hasSentClose)
        {
            _hasSentEof = true;
            Say(SshMessage.ChannelEof);
        }
    }

    private void SayClose()
    {
        if (!_hasSentClose)
        {
            _hasSentClose = true;
            Say(SshMessage.ChannelClose);
        }
    }

    private void Say(byte number)
    {
        Span<byte> message = stackalloc byte[5];
        message[0] = number;
        BinaryPrimitives.WriteUInt32BigEndian(message[1..], _clientNumber);
        _sender.Enqueue(message);
    }

    private void WakeWriters()
    {
        foreach (AsyncSignal writer in _writers)
        {
            writer.Set();
        }
    }
}
