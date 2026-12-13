using Darkraise.IO;

namespace Darkraise.Imaging.Serving;

// An output's encoded bytes, held in memory until the write step. It grows a fixed chunk at a time, so a growth never
// holds two copies, and refuses any write or retained charge that would take it past its cap.
internal sealed class CappedBufferStream(long cap, string outputName) : Stream
{
    public const int ChunkBytes = 65_536;

    private readonly List<byte[]> _chunks = [];
    private long _length;
    private long _position;
    private long _retained;
    private bool _disposed;

    public long Cap => cap;

    public long Retained => _retained;

    public override bool CanRead => !_disposed;

    public override bool CanSeek => !_disposed;

    public override bool CanWrite => !_disposed;

    public override long Length => Live()._length;

    public override long Position
    {
        get => Live()._position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            Live()._position = value;
        }
    }

    // Encoded bytes an encoder holds outside this stream, counted against the same cap.
    public void Charge(long retained)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retained);
        RefusePast(Live()._length, _retained + retained);
        _retained += retained;
    }

    public void Release(long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes > Live()._retained)
            throw new InvalidOperationException($"Release of {bytes} bytes exceeds the {_retained} bytes charged.");
        _retained -= bytes;
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Live();
        long end = _position + buffer.Length;
        RefusePast(Math.Max(_length, end), _retained);
        Grow(end);
        while (!buffer.IsEmpty)
        {
            int within = (int)(_position % ChunkBytes);
            int count = Math.Min(buffer.Length, ChunkBytes - within);
            buffer[..count].CopyTo(_chunks[(int)(_position / ChunkBytes)].AsSpan(within));
            buffer = buffer[count..];
            _position += count;
        }

        _length = Math.Max(_length, end);
    }

    public override void WriteByte(byte value) => Write([value]);

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        Live();
        int total = 0;
        while (!buffer.IsEmpty && _position < _length)
        {
            int within = (int)(_position % ChunkBytes);
            int count = (int)Math.Min(Math.Min(buffer.Length, ChunkBytes - within), _length - _position);
            _chunks[(int)(_position / ChunkBytes)].AsSpan(within, count).CopyTo(buffer);
            buffer = buffer[count..];
            _position += count;
            total += count;
        }

        return total;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Live()._position + offset,
            SeekOrigin.End => Live()._length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        ArgumentOutOfRangeException.ThrowIfNegative(target, nameof(offset));
        _position = target;
        return target;
    }

    public override void SetLength(long value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Live();
        RefusePast(value, _retained);
        if (value > _length)
        {
            Grow(value);
            ClearFrom(_length, value);
        }

        _length = value;
    }

    public override void Flush() { }

    // Copies the bytes from the start to destination, leaving the position at the end.
    // No cancellation token: a write that has started runs to completion, so a cancelled serve never leaves a
    // destination truncated (spec section 3, step 8).
    public void WriteTo(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        Live();
        long left = _length;
        foreach (byte[] chunk in _chunks)
        {
            if (left <= 0)
                break;
            int count = (int)Math.Min(ChunkBytes, left);
            destination.Write(chunk, 0, count);
            left -= count;
        }

        _position = _length;
    }

    protected override void Dispose(bool disposing)
    {
        _chunks.Clear();
        _disposed = true;
        base.Dispose(disposing);
    }

    private void Grow(long end)
    {
        while ((long)_chunks.Count * ChunkBytes < end)
        {
            _chunks.Add(AllocationHook.Allocate<byte>(ChunkBytes));
        }

        // A write past the end after a seek leaves a gap that reads back as zeros.
        if (_position > _length)
            ClearFrom(_length, _position);
    }

    private void ClearFrom(long start, long end)
    {
        for (long at = start; at < end; )
        {
            int within = (int)(at % ChunkBytes);
            int count = (int)Math.Min(ChunkBytes - within, end - at);
            _chunks[(int)(at / ChunkBytes)].AsSpan(within, count).Clear();
            at += count;
        }
    }

    private void RefusePast(long written, long retained)
    {
        if (written + retained > cap)
        {
            throw new ImageLimitExceededException(
                $"Output {outputName} needs more than its cap of {cap} encoded bytes ({written} written, {retained} held by the encoder)."
            );
        }
    }

    private CappedBufferStream Live()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return this;
    }
}
