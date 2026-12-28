using Darkraise.IO;

namespace Darkraise.Audio;

/// <summary>Reads a file by parts that follow each other or overlap.</summary>
/// <param name="source">The file.</param>
internal sealed class SourceWindow(IByteSource source)
{
    private const int LeastBytes = 1 << 16;

    private byte[] _bytes = new byte[LeastBytes];
    private long _start;
    private int _count;

    internal long Length => source.Length;

    /// <summary>Gives the bytes at a place: as many as wanted, more when they are there, and fewer at the end of the file.</summary>
    internal ReadOnlySpan<byte> At(long offset, int wanted)
    {
        long skip = offset - _start;
        if (skip >= 0 && skip + wanted <= _count || skip >= 0 && skip <= _count && _start + _count >= source.Length)
            return _bytes.AsSpan((int)skip, _count - (int)skip);
        int kept = skip >= 0 && skip < _count ? _count - (int)skip : 0;
        byte[] before = _bytes;
        if (wanted > _bytes.Length)
            _bytes = new byte[Math.Max(wanted, (int)Math.Min(_bytes.Length * 2L, Array.MaxLength))];
        if (kept > 0)
            before.AsSpan((int)skip, kept).CopyTo(_bytes);
        _start = offset;
        _count = kept + source.ReadAt(offset + kept, _bytes.AsSpan(kept));
        return _bytes.AsSpan(0, _count);
    }
}
