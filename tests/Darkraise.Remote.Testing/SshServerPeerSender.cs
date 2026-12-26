using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Testing;

// The sending half of the scripted server. Payloads are put in from any thread and leave one after another. Whoever puts one
// in sends it, unless another flow is sending and takes it along; so an answer costs no switch to another thread and no
// allocation, and nobody waits for a client that does not read.
// From our KEXINIT to our NEWKEYS only what belongs to the key exchange may leave (RFC 4253 section 7.1), so the rest waits
// in a queue of its own. What a test sends itself leaves at any time.
// Nothing is written and nothing is called back under the lock.
[Experimental("DRREMOTE001")]
internal sealed class SshServerPeerSender : IDisposable
{
    private readonly Lock _gate = new();
    private readonly Queue<PeerPacket> _first = new();
    private readonly Queue<PeerPacket> _behindExchange = new();
    private readonly Stack<PeerPacket> _free = new();
    private Stream? _stream;

    // True from the start, because the connection begins with an exchange.
    private bool _isInExchange = true;

    // A flow is sending. The one that finds the end keeps it set, so that no other comes to use the sealer it disposed of.
    private bool _isSending;
    private bool _hasEnded;

    // These two are the sending flow's.
    private readonly PacketSealer _sealer = new();
    private PacketCipher _cipher = PacketCipher.Clear();

    // SshServerPeerOptions.Outgoing.
    public Func<ReadOnlyMemory<byte>, IReadOnlyList<ReadOnlyMemory<byte>>>? Outgoing { get; init; }

    // SshServerPeerOptions.Sealed.
    public Action<Memory<byte>>? Sealed { get; init; }

    // Our NEWKEYS is sealed and about to be written.
    public required Action NewKeysSealed { get; init; }

    // A packet was written, the so many-th since the last change of keys.
    public required Action<long> PacketWritten { get; init; }

    // The stream takes no more, because the client has gone.
    public required Action StreamFailed { get; init; }

    // A hook of the test threw.
    public required Action<Exception> HookFailed { get; init; }

    // Nothing leaves before this is called, so that the identification comes first.
    public void Start(Stream stream)
    {
        lock (_gate)
        {
            _stream = stream;
        }

        Flush();
    }

    // The methods that put something in do no more than that, so they may be called under a lock of the caller. Flush may not
    // be.
    public void Enqueue(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            PutIn(_behindExchange, Rent(payload));
        }
    }

    // CHANNEL_DATA, or CHANNEL_EXTENDED_DATA with a type.
    public void EnqueueData(uint channel, uint? type, ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            PeerPacket packet = Rent();
            int offset = type is null ? 9 : 13;
            Span<byte> payload = packet.Reset(offset + data.Length);
            payload[0] = type is null ? SshMessage.ChannelData : SshMessage.ChannelExtendedData;
            BinaryPrimitives.WriteUInt32BigEndian(payload[1..], channel);
            if (type is { } code)
            {
                BinaryPrimitives.WriteUInt32BigEndian(payload[5..], code);
            }

            BinaryPrimitives.WriteInt32BigEndian(payload[(offset - 4)..], data.Length);
            data.CopyTo(payload[offset..]);
            PutIn(_behindExchange, packet);
        }
    }

    public void EnqueueKexInit(ReadOnlySpan<byte> payload)
    {
        lock (_gate)
        {
            _isInExchange = true;
            PutIn(_first, Rent(payload));
        }
    }

    // `next` comes with our NEWKEYS alone: the cipher of what follows it.
    public void EnqueueInExchange(ReadOnlySpan<byte> payload, PacketCipher? next = null, bool restartsSequence = false)
    {
        lock (_gate)
        {
            PeerPacket packet = Rent(payload);
            packet.NextCipher = next;
            packet.RestartsSequence = restartsSequence;
            PutIn(_first, packet);
        }
    }

    // Behind everything that may leave now. The task ends when the packet was written, and faults when the connection ends
    // before.
    public Task EnqueueRawAsync(ReadOnlySpan<byte> payload)
    {
        var written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            PeerPacket packet = Rent(payload);
            packet.IsRaw = true;
            packet.Written = written;
            PutIn(_isInExchange ? _first : _behindExchange, packet);
        }

        return written.Task;
    }

    public void Flush()
    {
        Stream stream;
        lock (_gate)
        {
            if (_stream is null || _isSending || _hasEnded)
            {
                return;
            }

            _isSending = true;
            stream = _stream;
        }

        _ = SendAllAsync(stream);
    }

    // The connection has ended: what waits is dropped, and so is what comes later.
    public void Dispose()
    {
        lock (_gate)
        {
            _hasEnded = true;
            Drop(_first);
            Drop(_behindExchange);
            if (_isSending)
            {
                // The sealer may be at work.
                return;
            }

            _isSending = true;
        }

        _sealer.Dispose();
    }

    private async Task SendAllAsync(Stream stream)
    {
        while (TakeNext() is { } packet)
        {
            try
            {
                bool isTaken =
                    Outgoing is null || packet.IsRaw
                        ? await WriteAsync(stream, packet).ConfigureAwait(false)
                        : await WriteInPlaceOfAsync(stream, packet, Outgoing(packet.Payload.ToArray())).ConfigureAwait(false);
                if (!isTaken)
                {
                    Dispose();
                    StreamFailed();
                }
            }
            catch (Exception e)
            {
                Fail(packet.Written, e);
                Dispose();
                HookFailed(e);
            }

            lock (_gate)
            {
                _free.Push(packet);
            }
        }
    }

    // Null: this flow is over, and with it the sealer if the connection has ended.
    private PeerPacket? TakeNext()
    {
        lock (_gate)
        {
            if (!_hasEnded)
            {
                if (_first.TryDequeue(out PeerPacket? packet) || (!_isInExchange && _behindExchange.TryDequeue(out packet)))
                {
                    return packet;
                }

                _isSending = false;
                return null;
            }
        }

        _sealer.Dispose();
        return null;
    }

    // What the hook returned leaves instead of the packet it was shown. The keys change behind the first NEWKEYS among it.
    private async ValueTask<bool> WriteInPlaceOfAsync(
        Stream stream,
        PeerPacket packet,
        IReadOnlyList<ReadOnlyMemory<byte>> payloads
    )
    {
        PacketCipher? next = packet.NextCipher;
        bool isTaken = true;
        foreach (ReadOnlyMemory<byte> payload in payloads)
        {
            var replacement = new PeerPacket();
            replacement.Set(payload.Span);
            if (next is not null && payload.Span is [SshMessage.NewKeys, ..])
            {
                replacement.NextCipher = next;
                replacement.RestartsSequence = packet.RestartsSequence;
                next = null;
            }

            isTaken = await WriteAsync(stream, replacement).ConfigureAwait(false);
            if (!isTaken)
            {
                break;
            }
        }

        next?.Dispose();
        return isTaken;
    }

    // Seals and writes one packet. False: the stream takes no more.
    private async ValueTask<bool> WriteAsync(Stream stream, PeerPacket packet)
    {
        int size = packet.Length == 0 ? SealNothing(packet.Buffer.Span) : _sealer.Seal(packet.Buffer.Span, packet.Length);
        if (packet.NextCipher is { } next)
        {
            _cipher = next;
            _sealer.ChangeKeys(next, packet.RestartsSequence);
            lock (_gate)
            {
                _isInExchange = false;
            }

            NewKeysSealed();
        }

        Sealed?.Invoke(packet.Buffer[..size]);
        try
        {
            // A packet that was begun is written whole: only the end of the stream ends the write.
            await stream.WriteAsync(packet.Buffer[..size], CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            Fail(packet.Written, e);
            return false;
        }

        packet.Written?.SetResult();
        PacketWritten(_sealer.Packets);
        return true;
    }

    // A packet that has no payload, which no correct side sends and PacketSealer refuses. It leaves the sealer one packet
    // behind, which nobody sees: the client ends the connection at such a packet.
    private int SealNothing(Span<byte> packet)
    {
        int counted = _cipher.CountsLengthField ? PacketSealer.PayloadOffset : 1;
        int padding = _cipher.BlockSize - (counted % _cipher.BlockSize);
        if (padding < PacketSealer.MinPadding)
        {
            padding += _cipher.BlockSize;
        }

        int end = PacketSealer.PayloadOffset + padding;
        BinaryPrimitives.WriteInt32BigEndian(packet, 1 + padding);
        packet[PacketSealer.PayloadOffset - 1] = (byte)padding;
        packet[PacketSealer.PayloadOffset..end].Clear();
        int size = end + _cipher.TagSize;
        _cipher.Seal(_sealer.SequenceNumber, packet[..size]);
        return size;
    }

    // This and the next three are for whoever holds the lock.
    private PeerPacket Rent() => _free.TryPop(out PeerPacket? used) ? used : new PeerPacket();

    private PeerPacket Rent(ReadOnlySpan<byte> payload)
    {
        PeerPacket packet = Rent();
        packet.Set(payload);
        return packet;
    }

    private void PutIn(Queue<PeerPacket> queue, PeerPacket packet)
    {
        queue.Enqueue(packet);
        if (_hasEnded)
        {
            Drop(queue);
        }
    }

    private static void Drop(Queue<PeerPacket> queue)
    {
        while (queue.TryDequeue(out PeerPacket? packet))
        {
            packet.NextCipher?.Dispose();
            Fail(packet.Written, new IOException("The connection has ended."));
        }
    }

    // Nobody may be waiting for it.
    private static void Fail(TaskCompletionSource? written, Exception error)
    {
        if (written is not null && written.TrySetException(error))
        {
            _ = written.Task.Exception;
        }
    }
}
