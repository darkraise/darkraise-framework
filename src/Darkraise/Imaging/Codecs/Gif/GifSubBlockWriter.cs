using System.Buffers;

namespace Darkraise.Imaging.Codecs.Gif;

// Frames GIF image data into sub-blocks as it arrives: each full block goes to the stream on Advance, so at most one
// partial block is held between calls. A span handed out can exceed a block, because a bit writer drains its whole
// stage at once.
internal sealed class GifSubBlockWriter(Stream output) : IBufferWriter<byte>
{
    private const int BlockSize = 255;

    private readonly Stream _output = output ?? throw new ArgumentNullException(nameof(output));
    private byte[] _buffer = new byte[BlockSize + 1];
    private int _held;

    internal int PeakBuffered { get; private set; }

    internal int Capacity => _buffer.Length;

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _buffer.Length - _held);
        _held += count;
        int start = 0;
        while (_held - start >= BlockSize)
        {
            _output.WriteByte(BlockSize);
            _output.Write(_buffer, start, BlockSize);
            start += BlockSize;
        }
        if (start > 0)
        {
            _buffer.AsSpan(start, _held - start).CopyTo(_buffer);
            _held -= start;
        }
        PeakBuffered = Math.Max(PeakBuffered, _held);
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return _buffer.AsMemory(_held);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Reserve(sizeHint);
        return _buffer.AsSpan(_held);
    }

    public void Complete()
    {
        if (_held > 0)
        {
            _output.WriteByte((byte)_held);
            _output.Write(_buffer, 0, _held);
            _held = 0;
        }
        _output.WriteByte(0);
    }

    private void Reserve(int sizeHint)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sizeHint);
        int needed = _held + Math.Max(sizeHint, 1);
        if (needed > _buffer.Length)
            Array.Resize(ref _buffer, Math.Max(needed, _buffer.Length * 2));
    }
}
