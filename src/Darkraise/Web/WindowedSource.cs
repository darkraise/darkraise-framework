using Darkraise.IO;

namespace Darkraise.Web;

/// <summary>
/// Reads another source in pieces of at least <see cref="WindowBytes"/>, for codecs that ask for a few bytes at a time. The other
/// source stays its owner's.
/// </summary>
internal sealed class WindowedSource(IByteSource source) : IByteSource
{
    internal const int WindowBytes = 16 * 1024;

    private readonly Lock _lock = new();
    private byte[] _window = [];
    private long _start;
    private int _count;

    public long Length => source.Length;

    public int ReadAt(long offset, Span<byte> destination)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        int count = (int)Math.Clamp(Length - offset, 0, destination.Length);
        if (count >= WindowBytes)
            return source.ReadAt(offset, destination);
        if (count == 0)
            return 0;
        lock (_lock)
        {
            if (offset < _start || offset + count > _start + _count)
            {
                if (_window.Length == 0)
                    _window = new byte[Math.Min(WindowBytes, Length)];
                _count = 0;
                _count = source.ReadAt(offset, _window);
                _start = offset;
            }
            _window.AsSpan((int)(offset - _start), count).CopyTo(destination);
        }
        return count;
    }

    public void Dispose() { }
}
