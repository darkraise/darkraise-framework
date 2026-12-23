using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;

namespace Darkraise.Remote.Ssh.Channels;

// One output of a channel: the bytes that nobody has read yet, and the one read that may wait for them. The bytes stand in a
// queue of segments. One is rented when bytes come that find no room and goes back when it was read empty, so an idle channel
// holds none, and a busy one at most its window and two segments. It is not a Pipe, whose reader allocates whenever it waits.
//
// The lock is the channel's. Every member is called under it but those of the base, which hand a wait over to its reader.
[Experimental("DRREMOTE001")]
internal sealed class SshChannelReceiveBuffer(Lock gate) : SshChannelWait
{
    private const int SegmentSize = 32 * 1024;

    // One read copies no more, for the receiving loop waits at the lock meanwhile.
    private const int MaxReadLength = 64 * 1024;

    // All segments are full but the last one, which is filled up to _end. The first one is read up to _start.
    private readonly Queue<byte[]> _segments = new();
    private byte[] _last = [];
    private int _start;
    private int _end;

    // Where the waiting read wants its bytes.
    private Memory<byte> _destination;

    // From when a read begins to wait until its result was taken. It is cleared outside the lock.
    private bool _isInUse;

    // The bytes that nobody has read yet.
    public long Length { get; private set; }

    public bool IsWaiting { get; private set; }

    // The reader has left: nothing is put here any more.
    public bool IsStopped { get; private set; }

    // Takes the data in, first of all into the read that waits. The result is the length of what that read has got, which ends
    // its wait: the caller completes it. It is 0 when none waits.
    public int Append(ReadOnlySpan<byte> data)
    {
        int handed = 0;
        if (IsWaiting && !data.IsEmpty)
        {
            handed = Math.Min(data.Length, _destination.Length);
            data[..handed].CopyTo(_destination.Span);
            data = data[handed..];
            TryEndWait();
        }

        Length += data.Length;
        while (!data.IsEmpty)
        {
            if (_segments.Count == 0 || _end == SegmentSize)
            {
                _last = RemoteBuffers.Rent(SegmentSize);
                _segments.Enqueue(_last);
                _end = 0;
            }

            int count = Math.Min(data.Length, SegmentSize - _end);
            data[..count].CopyTo(_last.AsSpan(_end));
            data = data[count..];
            _end += count;
        }

        return handed;
    }

    // Moves what is there into the destination and returns how much that was.
    public int Read(Span<byte> destination)
    {
        int length = (int)Math.Min(Math.Min(destination.Length, MaxReadLength), Length);
        destination = destination[..length];
        Length -= length;
        while (!destination.IsEmpty)
        {
            int end = _segments.Count == 1 ? _end : SegmentSize;
            int count = Math.Min(end - _start, destination.Length);
            _segments.Peek().AsSpan(_start, count).CopyTo(destination);
            destination = destination[count..];
            _start += count;
            if (_start == end)
            {
                ReturnFirst();
            }
        }

        return length;
    }

    // Lets a read wait for the next bytes. False when another one waits, or has ended and not been awaited.
    public bool TryWait(Memory<byte> destination)
    {
        if (Volatile.Read(ref _isInUse))
        {
            return false;
        }

        _isInUse = true;
        _destination = destination;
        IsWaiting = true;
        return true;
    }

    // Takes the waiting read out. Whoever is told true ends it, once it has left the lock.
    public bool TryEndWait()
    {
        bool wasWaiting = IsWaiting;
        IsWaiting = false;
        _destination = default;
        return wasWaiting;
    }

    // The reader leaves for good, and what it has not read goes back to the pool. A read that waits was taken out before.
    public void Stop()
    {
        IsStopped = true;
        Length = 0;
        while (_segments.Count > 0)
        {
            ReturnFirst();
        }
    }

    protected override void OnCancelled(CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!TryEndWait())
            {
                return;
            }
        }

        Fail(new OperationCanceledException(cancellationToken));
    }

    protected override void OnTaken() => Volatile.Write(ref _isInUse, false);

    // What a server sends may be a secret, and the pool hands a segment on as it is, so the bytes that were used are cleared.
    private void ReturnFirst()
    {
        byte[] segment = _segments.Dequeue();
        bool wasLast = _segments.Count == 0;
        CryptographicOperations.ZeroMemory(segment.AsSpan(0, wasLast ? _end : SegmentSize));
        RemoteBuffers.Return(segment);
        _start = 0;
        if (wasLast)
        {
            _last = [];
            _end = 0;
        }
    }
}
