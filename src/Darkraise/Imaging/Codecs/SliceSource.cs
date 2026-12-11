using Darkraise.IO;

namespace Darkraise.Imaging.Codecs;

// A view of one range of another source: a file held inside a file. A range that reaches past the inner source's
// end is clipped to it, no read leaves the range, and disposing the view leaves the inner source open.
internal sealed class SliceSource : IByteSource
{
    private readonly IByteSource _inner;
    private readonly long _start;

    internal SliceSource(IByteSource inner, long offset, long length)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _inner = inner;
        _start = offset;
        Length = Math.Min(length, Math.Max(0, inner.Length - offset));
    }

    public long Length { get; }

    public int ReadAt(long offset, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (offset >= Length)
            return 0;
        int count = (int)Math.Min(destination.Length, Length - offset);
        return _inner.ReadAt(_start + offset, destination[..count]);
    }

    public void Dispose() { }
}
