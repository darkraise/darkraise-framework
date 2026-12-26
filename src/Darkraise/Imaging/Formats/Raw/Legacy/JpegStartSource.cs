using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Legacy;

/// <summary>
/// A file in which one byte, the first of a JPEG stream, is read as 0xFF: Minolta's cameras overwrite that of their previews.
/// </summary>
/// <param name="file">The file; it stays open.</param>
/// <param name="start">The stream's first byte.</param>
internal sealed class JpegStartSource(IByteSource file, long start) : IByteSource
{
    public long Length => file.Length;

    public int ReadAt(long offset, Span<byte> buffer)
    {
        int count = file.ReadAt(offset, buffer);
        long place = start - offset;
        if (place >= 0 && place < count)
            buffer[(int)place] = 0xFF;
        return count;
    }

    public void Dispose() { }
}
