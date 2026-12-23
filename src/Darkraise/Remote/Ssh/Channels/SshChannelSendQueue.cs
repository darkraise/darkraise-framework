using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Channels;

// What a channel still has to send of its data: the writes in the order in which they were made, the EOF behind them, and how
// much of it the peer takes. EOF needs no window but keeps its place: sent ahead of a write that waits for one it would cut the
// data off. Guarded by the channel's lock, but for Reuse.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelSendQueue(SshChannel channel)
{
    private readonly LinkedList<SshChannelWrite> _writes = new();

    // A write that is out of use, for the next one, so that a keystroke allocates nothing. One is kept: a write that nobody
    // awaits never comes back, and costs the next one an allocation.
    private SshChannelWrite? _spare;

    // What the peer takes until it adjusts the window. Up to 2^32 - 1, which an int does not hold.
    private long _window;

    // The most data in one packet.
    private int _packet;

    public bool IsEofSent { get; private set; }

    // Nothing may be written any more.
    public bool HasEof => IsEofSent || _writes.Last is { Value.IsEof: true };

    public bool CanSend => _writes.First is { Value: var next } && (next.IsEof || _window > 0);

    public bool IsWindowUsedUp => _window == 0;

    // What the peer said when it confirmed the channel.
    public void Start(uint window, int packet)
    {
        _window = window;
        _packet = packet;
    }

    // False when that is more than a window can be (RFC 4254 section 5.2).
    public bool TryAdjust(uint bytes)
    {
        if (_window + bytes > uint.MaxValue)
        {
            return false;
        }

        _window += bytes;
        return true;
    }

    public SshChannelWrite Add(ReadOnlyMemory<byte> data, bool isEof)
    {
        SshChannelWrite write = Interlocked.Exchange(ref _spare, null) ?? new SshChannelWrite(channel);
        write.Begin(data, isEof);
        _writes.AddLast(write.Node);
        return write;
    }

    // Takes a write out before it was sent, or the rest of it. False when it has left the queue already.
    public bool TryRemove(SshChannelWrite write)
    {
        if (!write.IsQueued)
        {
            return false;
        }

        Remove(write);
        return true;
    }

    // Takes all of them out.
    public SshChannelWrite[] TakeAll()
    {
        SshChannelWrite[] writes = [.. _writes];
        foreach (SshChannelWrite write in writes)
        {
            Remove(write);
        }

        return writes;
    }

    // Writes one packet of data, or the EOF, into the destination and returns its length. `done` is the write that has ended
    // with it. Called when CanSend is true.
    public int Send(Span<byte> destination, uint peerId, out SshChannelWrite? done, out bool isData)
    {
        SshChannelWrite write = _writes.First!.Value;
        isData = !write.IsEof;
        int length;
        if (isData)
        {
            int room = Math.Min(destination.Length - SshChannelMessages.DataOffset, _packet);
            int count = (int)Math.Min(Math.Min(room, write.Rest.Length), _window);
            SshChannelMessages.WriteDataHeader(destination, peerId, count);
            write.CopyTo(destination.Slice(SshChannelMessages.DataOffset, count));
            _window -= count;
            length = SshChannelMessages.DataOffset + count;
        }
        else
        {
            // An EOF that was asked for while another one waited is done with that one, without a packet of its own.
            length = IsEofSent ? 0 : SshChannelMessages.WriteId(destination, SshMessage.ChannelEof, peerId);
            IsEofSent = true;
        }

        done = write.Rest.IsEmpty ? write : null;
        if (done is not null)
        {
            Remove(write);
        }

        return length;
    }

    // The result of a write was taken. Called without the lock.
    public void Reuse(SshChannelWrite write) => Volatile.Write(ref _spare, write);

    private void Remove(SshChannelWrite write)
    {
        _writes.Remove(write.Node);
        write.Release();
    }
}
