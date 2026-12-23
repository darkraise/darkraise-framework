using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Threading.Tasks.Sources;

namespace Darkraise.Remote.Telnet;

// What a session has received and nobody has read yet, and the one read that may wait for more. The receive loop appends, one
// reader reads, and End, Dispose and RaiseMark may be called from anywhere.
//
// The bytes stand in a queue of segments. One is rented when bytes come that find no room and goes back when it was read empty,
// so an idle session holds none. It is not a Pipe, whose reader allocates whenever it waits: the buffer itself stands behind the
// ValueTask of a read that waits, and is used again for the next one.
//
// Whatever ends the waiting read, be it text, an end, Dispose or the read's token, takes it out of the state under the lock and
// completes it after leaving the lock, so it ends once. Its caller goes on on the thread pool, never inside the call that ended
// it.
[Experimental("DRREMOTE001")]
internal sealed class TerminalReceiveBuffer : IValueTaskSource<int>, IDisposable
{
    private const int SegmentSize = 16 * 1024;

    // One read copies no more, for the receive loop waits at the lock meanwhile.
    private const int MaxReadLength = 64 * 1024;

    // With so much unread the receive loop has to wait, until the reader has brought it down to the second number.
    private const int FirstMark = 256 * 1024;
    private const int LowMark = 128 * 1024;

    // The mark after RaiseMark, when what is still to come has to be taken in whether or not it is read.
    private const int RaisedMark = 16 * 1024 * 1024;

    private readonly Lock _gate = new();

    // Wakes the receive loop.
    private readonly AsyncSignal _room = new();

    // The read that waits: its result and the registration of its token.
    private ManualResetValueTaskSourceCore<int> _source = new() { RunContinuationsAsynchronously = true };
    private CancellationTokenRegistration _registration;

    // All segments are full but the last one, which is filled up to _filled. The first one is read up to _start.
    private readonly Queue<byte[]> _segments = new();
    private byte[] _last = [];
    private int _start;
    private int _filled;

    // How many bytes nobody has read yet.
    private int _length;
    private int _mark = FirstMark;

    // As much as the mark was unread, and it has not come down to LowMark since. Read without the lock.
    private volatile bool _isFull;

    // Where the waiting read wants its bytes. _isInUse holds from when a read begins to wait until its result was taken.
    private Memory<byte> _destination;
    private bool _isWaiting;
    private bool _isInUse;

    // What every read gets once the text has ended: 0 or the failure.
    private Task<int>? _end;
    private bool _isDisposed;

    // Returns what is there, at least one byte, and waits only when there is nothing. A read whose token is cancelled, before the
    // call or while it waits, has taken no byte.
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (buffer.IsEmpty)
        {
            throw new ArgumentException("An empty buffer reads 0 bytes, which means the end of the output.", nameof(buffer));
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<int>(cancellationToken);
        }

        int length;
        bool hasRoom = false;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return ValueTask.FromException<int>(Disposed());
            }

            if (_isInUse)
            {
                return ValueTask.FromException<int>(
                    new InvalidOperationException("Another read is waiting. A terminal has one reader at a time.")
                );
            }

            length = Take(buffer.Span);
            if (length > 0)
            {
                hasRoom = _isFull && _length <= LowMark;
                if (hasRoom)
                {
                    _isFull = false;
                }
            }
            else if (_end is not null)
            {
                return new ValueTask<int>(_end);
            }
            else
            {
                _destination = buffer;
                _isWaiting = true;
                _isInUse = true;
            }
        }

        if (hasRoom)
        {
            _room.Set();
        }

        if (length > 0)
        {
            return ValueTask.FromResult(length);
        }

        // The token is registered without the lock, because one that has fired calls back at once, and before the ValueTask is
        // handed out, because taking the result disposes the registration. The read may have ended by now.
        var read = new ValueTask<int>(this, _source.Version);
        _registration = cancellationToken.UnsafeRegister(
            static (state, token) => ((TerminalReceiveBuffer)state!).OnCancelled(token),
            this
        );
        return read;
    }

    // Takes the text in, first of all into the read that waits. False: as much as the mark or more is unread, and the caller
    // waits for room before it receives any more. After an end or Dispose this does nothing.
    public bool Append(ReadOnlySpan<byte> text)
    {
        int handed = 0;
        bool hasRoom;
        lock (_gate)
        {
            if (_end is not null || _isDisposed)
            {
                return true;
            }

            // No text must wake nobody, because a read that ends with 0 says that the output has ended.
            if (_isWaiting && !text.IsEmpty)
            {
                handed = Math.Min(text.Length, _destination.Length);
                text[..handed].CopyTo(_destination.Span);
                text = text[handed..];
                TakeRead();
            }

            Store(text);
            hasRoom = _length < _mark;
            _isFull = !hasRoom;
        }

        if (handed > 0)
        {
            _source.SetResult(handed);
        }

        return hasRoom;
    }

    // For the receive loop, when Append has returned false. A signal of an earlier wait may still be there, so it looks again.
    public async ValueTask WaitForRoomAsync()
    {
        while (_isFull)
        {
            await _room.WaitAsync().ConfigureAwait(false);
        }
    }

    // What the far end still sends is worth more now than the memory it takes: the receive loop goes on although nobody reads.
    public void RaiseMark()
    {
        lock (_gate)
        {
            _mark = RaisedMark;
            _isFull = _length >= _mark;
        }

        _room.Set();
    }

    // No text follows. What is there is read first, then every read returns 0 or throws this very failure. The first call counts.
    public void End(Exception? failure)
    {
        bool endsRead;
        lock (_gate)
        {
            if (_end is not null || _isDisposed)
            {
                return;
            }

            _end = failure is null ? Task.FromResult(0) : Failed(failure);
            _isFull = false;
            endsRead = TakeRead();
        }

        _room.Set();
        if (!endsRead)
        {
            return;
        }

        if (failure is null)
        {
            _source.SetResult(0);
        }
        else
        {
            _source.SetException(failure);
        }
    }

    // The reader leaves for good, and what it has not read is dropped.
    public void Dispose()
    {
        bool endsRead;
        lock (_gate)
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _isFull = false;
            _length = 0;
            endsRead = TakeRead();
            while (_segments.Count > 0)
            {
                ReturnFirst();
            }
        }

        _room.Set();
        if (endsRead)
        {
            _source.SetException(Disposed());
        }
    }

    // What everybody gets who uses a terminal that is disposed. The name of a type in here would tell an application nothing.
    internal static ObjectDisposedException Disposed() => new(objectName: null, "The terminal is disposed.");

    // A task made of the failure, once for all the calls that will throw it. One made for each call would keep the stack trace of
    // the call before and add its own frames: a program that goes on calling, and logs what it gets, would log more each time.
    internal static Task<int> Failed(Exception failure)
    {
        Task<int> task = Task.FromException<int>(failure);

        // No call may ever come.
        _ = task.Exception;
        return task;
    }

    int IValueTaskSource<int>.GetResult(short token)
    {
        // A task that is awaited twice, or whose result is taken too early, is its caller's mistake. It is refused here, before
        // it can end the read that is under way: GetStatus throws for the number of another one.
        if (_source.GetStatus(token) == ValueTaskSourceStatus.Pending)
        {
            throw new InvalidOperationException("The read has not ended yet.");
        }

        // Dispose waits for a callback that is running. After Unregister one could still come, and would cancel the next read.
        // The callback takes the lock, which nobody holds here.
        _registration.Dispose();
        _registration = default;
        try
        {
            return _source.GetResult(token);
        }
        finally
        {
            _source.Reset();
            lock (_gate)
            {
                _isInUse = false;
            }
        }
    }

    ValueTaskSourceStatus IValueTaskSource<int>.GetStatus(short token) => _source.GetStatus(token);

    void IValueTaskSource<int>.OnCompleted(
        Action<object?> continuation,
        object? state,
        short token,
        ValueTaskSourceOnCompletedFlags flags
    ) => _source.OnCompleted(continuation, state, token, flags);

    private void OnCancelled(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!TakeRead())
            {
                return;
            }
        }

        _source.SetException(new OperationCanceledException(cancellationToken));
    }

    // The rest is for whoever holds the lock.

    // Takes the waiting read out, if there is one. Whoever is told true completes it, once it has left the lock.
    private bool TakeRead()
    {
        bool wasWaiting = _isWaiting;
        _isWaiting = false;
        _destination = default;
        return wasWaiting;
    }

    private void Store(ReadOnlySpan<byte> text)
    {
        _length += text.Length;
        while (!text.IsEmpty)
        {
            if (_segments.Count == 0 || _filled == SegmentSize)
            {
                _last = RemoteBuffers.Rent(SegmentSize);
                _segments.Enqueue(_last);
                _filled = 0;
            }

            int count = Math.Min(text.Length, SegmentSize - _filled);
            text[..count].CopyTo(_last.AsSpan(_filled));
            text = text[count..];
            _filled += count;
        }
    }

    // Moves what is there into the destination and returns how much that was.
    private int Take(Span<byte> destination)
    {
        int length = Math.Min(Math.Min(destination.Length, MaxReadLength), _length);
        destination = destination[..length];
        _length -= length;
        while (!destination.IsEmpty)
        {
            int end = _segments.Count == 1 ? _filled : SegmentSize;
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

    // What a session shows may be a secret, and the pool hands a segment on as it is, so the bytes that were used are cleared.
    private void ReturnFirst()
    {
        byte[] segment = _segments.Dequeue();
        bool wasLast = _segments.Count == 0;
        CryptographicOperations.ZeroMemory(segment.AsSpan(0, wasLast ? _filled : SegmentSize));
        RemoteBuffers.Return(segment);
        _start = 0;
        if (wasLast)
        {
            _last = [];
            _filled = 0;
        }
    }
}
