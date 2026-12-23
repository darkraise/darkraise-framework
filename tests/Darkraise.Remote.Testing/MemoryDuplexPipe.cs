using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// One direction of two joined streams, for one reader and one writer. A write puts in what there is room for and waits with
// the rest, as on a socket, so with a capacity of 1 the reader gets every byte by itself.
// Everything is decided under the lock. Whoever takes a wait out of its place there ends it after leaving the lock, and
// nobody looks at the memory of an operation whose wait was taken out.
[Experimental("DRREMOTE001")]
internal sealed class MemoryDuplexPipe
{
    private readonly Lock _gate = new();
    private readonly MemoryDuplexBuffer _bytes = new();
    private readonly int _capacity;
    private readonly Action<int>? _taken;
    private readonly MemoryDuplexWait _read;
    private readonly MemoryDuplexWait _write;

    // With a delay: the pieces that have not arrived, with the moment each of them left, and how much they are together.
    private readonly Queue<(int Count, long LeftAt)> _underWay = new();
    private readonly TimeSpan _delay;
    private readonly TimeProvider _time;
    private readonly ITimer? _timer;
    private int _notArrived;

    // Where the waiting read wants its bytes, and what the waiting write has left.
    private Memory<byte> _destination;
    private ReadOnlyMemory<byte> _rest;

    private bool _hasEnded;
    private Exception? _error;
    private bool _isReaderGone;
    private bool _isWriterGone;

    // `taken` is told of each count of bytes that the reader took, before its read ends. It is called under no lock.
    public MemoryDuplexPipe(int capacity, TimeSpan delay, TimeProvider time, Action<int>? taken = null)
    {
        _capacity = capacity;
        _delay = delay;
        _time = time;
        _taken = taken;
        _read = new MemoryDuplexWait(_gate);
        _write = new MemoryDuplexWait(_gate);
        if (delay > TimeSpan.Zero)
        {
            _timer = time.CreateTimer(
                static state => ((MemoryDuplexPipe)state!).OnArrival(),
                this,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan
            );
        }
    }

    public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<int>(cancellationToken);
        }

        int count;
        bool waits;
        bool endsWrite = false;
        lock (_gate)
        {
            if (_isReaderGone)
            {
                return ValueTask.FromException<int>(Disposed());
            }

            if (_read.IsParked)
            {
                throw new InvalidOperationException("The stream has a read under way.");
            }

            count = TakeArrived(destination.Span);
            waits = count == 0 && !destination.IsEmpty;
            if (!waits)
            {
                endsWrite = Refill();
            }
            else if (_hasEnded && _bytes.Count == 0)
            {
                return _error is null ? new ValueTask<int>(0) : ValueTask.FromException<int>(_error);
            }
            else
            {
                _destination = destination;
                _read.Park();
                WatchNextArrival();
            }
        }

        if (waits)
        {
            return _read.ResultAsync(cancellationToken);
        }

        if (endsWrite)
        {
            _write.Complete(0);
        }

        if (count > 0)
        {
            _taken?.Invoke(count);
        }

        return new ValueTask<int>(count);
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        int read;
        bool waits;
        lock (_gate)
        {
            if (_isWriterGone)
            {
                return ValueTask.FromException(Disposed());
            }

            if (_isReaderGone || _hasEnded)
            {
                return ValueTask.FromException(NotTaken());
            }

            if (_write.IsParked)
            {
                throw new InvalidOperationException("The stream has a write under way.");
            }

            _rest = source[Put(source.Span)..];
            read = ServeRead();
            if (read > 0)
            {
                _rest = _rest[Put(_rest.Span)..];
            }

            waits = !_rest.IsEmpty;
            if (waits)
            {
                _write.Park();
            }
        }

        if (read > 0)
        {
            EndRead(read);
        }

        return waits ? _write.DoneAsync(cancellationToken) : ValueTask.CompletedTask;
    }

    // For a writer that knows how much there is room for: all of it, or false and nothing. What a reader that is gone would
    // have got counts as taken.
    public bool TryWrite(ReadOnlySpan<byte> source)
    {
        int read;
        lock (_gate)
        {
            if (_isReaderGone)
            {
                read = 0;
            }
            else if (source.Length > _capacity - _bytes.Count)
            {
                return false;
            }
            else
            {
                Put(source);
                read = ServeRead();
                source = default;
            }
        }

        if (read > 0)
        {
            EndRead(read);
        }

        if (!source.IsEmpty)
        {
            _taken?.Invoke(source.Length);
        }

        return true;
    }

    // The writing end has nothing more: behind what it wrote the reader gets 0, or this very exception, each time it reads.
    // The first call counts.
    public void End(Exception? error = null) => End(error, isWriterGone: false);

    // The writing end is disposed, which ends the direction unless it has ended before.
    public void CloseWriter() => End(null, isWriterGone: true);

    // The reading end is disposed: what it has not read is dropped, which counts as taken, and the writer is told that nobody
    // takes its bytes.
    public void CloseReader()
    {
        int dropped;
        bool endsRead;
        bool endsWrite;
        lock (_gate)
        {
            _isReaderGone = true;
            dropped = _bytes.Count;
            _bytes.Clear();
            _underWay.Clear();
            _notArrived = 0;
            endsRead = _read.TakeOut();
            endsWrite = _write.TakeOut();
        }

        if (endsRead)
        {
            _read.Fail(Disposed());
        }

        if (endsWrite)
        {
            _write.Fail(NotTaken());
        }

        if (dropped > 0)
        {
            _taken?.Invoke(dropped);
        }
    }

    private static ObjectDisposedException Disposed() => new(nameof(MemoryDuplexStream));

    private static IOException NotTaken() => new("The other end of the connection is closed, or this direction of it has ended.");

    private void End(Exception? error, bool isWriterGone)
    {
        bool endsRead;
        bool endsWrite;
        lock (_gate)
        {
            _isWriterGone |= isWriterGone;
            if (!_hasEnded)
            {
                _hasEnded = true;
                _error = error;
            }

            endsWrite = _write.TakeOut();
            endsRead = _bytes.Count == 0 && _read.TakeOut();
            error = _error;
        }

        if (endsWrite)
        {
            _write.Fail(isWriterGone ? Disposed() : NotTaken());
        }

        if (!endsRead)
        {
            return;
        }

        if (error is null)
        {
            _read.Complete(0);
        }
        else
        {
            _read.Fail(error);
        }
    }

    // The timer's callback: something should have arrived for a read that waits.
    private void OnArrival()
    {
        int read;
        bool endsWrite;
        lock (_gate)
        {
            read = ServeRead();
            endsWrite = read > 0 && Refill();
        }

        if (endsWrite)
        {
            _write.Complete(0);
        }

        if (read > 0)
        {
            EndRead(read);
        }
    }

    private void EndRead(int count)
    {
        _taken?.Invoke(count);
        _read.Complete(count);
    }

    // The rest is for whoever holds the lock.

    // Gives a waiting read what has arrived. The caller then ends it, unless this returns 0.
    private int ServeRead()
    {
        if (!_read.IsParked)
        {
            return 0;
        }

        int count = TakeArrived(_destination.Span);
        if (count > 0)
        {
            _read.TakeOut();
        }
        else
        {
            WatchNextArrival();
        }

        return count;
    }

    // Goes on with a waiting write after something was taken. True: all of it is in, and the caller ends it.
    private bool Refill()
    {
        if (!_write.IsParked)
        {
            return false;
        }

        _rest = _rest[Put(_rest.Span)..];
        return _rest.IsEmpty && _write.TakeOut();
    }

    private int Put(ReadOnlySpan<byte> source)
    {
        int count = Math.Min(source.Length, _capacity - _bytes.Count);
        _bytes.Append(source[..count]);
        if (count > 0 && _timer is not null)
        {
            _underWay.Enqueue((count, _time.GetTimestamp()));
            _notArrived += count;
        }

        return count;
    }

    private int TakeArrived(Span<byte> destination)
    {
        while (_underWay.TryPeek(out (int Count, long LeftAt) next) && _time.GetElapsedTime(next.LeftAt) >= _delay)
        {
            _underWay.Dequeue();
            _notArrived -= next.Count;
        }

        return _bytes.Take(destination[..Math.Min(destination.Length, _bytes.Count - _notArrived)]);
    }

    private void WatchNextArrival()
    {
        if (_underWay.TryPeek(out (int Count, long LeftAt) next))
        {
            TimeSpan left = _delay - _time.GetElapsedTime(next.LeftAt);
            _timer!.Change(left > TimeSpan.Zero ? left : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }
    }
}
