using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts;

// The bytes of a font file, held whole (a load) or fetched piece by piece (reading a font's description only).
internal abstract class FontBytes
{
    public abstract long Length { get; }

    public ReadOnlyMemory<byte> Read(long offset, long length, string structure)
    {
        if (offset > Length || length > Length - offset)
        {
            throw new MalformedFileException(
                $"The {structure} at {offset} needs {length} bytes, past the end of the {Length}-byte font."
            );
        }

        return length == 0 ? ReadOnlyMemory<byte>.Empty : Fetch(offset, (int)length, structure);
    }

    protected abstract ReadOnlyMemory<byte> Fetch(long offset, int length, string structure);
}

internal sealed class MemoryFontBytes(ReadOnlyMemory<byte> data) : FontBytes
{
    public override long Length => data.Length;

    protected override ReadOnlyMemory<byte> Fetch(long offset, int length, string structure) => data.Slice((int)offset, length);
}

// A file whose structures do not overlap never reads more than its own length, so the running total holds an
// overlapping one to the file cap.
internal sealed class SourceFontBytes(IByteSource source, int maxBytes, CancellationToken cancellationToken) : FontBytes
{
    private readonly Dictionary<(long Offset, int Length), ReadOnlyMemory<byte>> _read = [];
    private long _total;

    public override long Length { get; } = source.Length;

    protected override ReadOnlyMemory<byte> Fetch(long offset, int length, string structure)
    {
        if (_read.TryGetValue((offset, length), out ReadOnlyMemory<byte> known))
        {
            return known;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (length > maxBytes - _total)
        {
            throw new ImageLimitExceededException(
                $"The {structure} needs {length} bytes with {_total} already read; the limit is {maxBytes}."
            );
        }

        byte[] buffer = AllocationHook.Allocate<byte>(length);
        _total += length;
        int total = 0;
        while (total < length)
        {
            int read = source.ReadAt(offset + total, buffer.AsSpan(total));
            if (read == 0)
            {
                throw new MalformedFileException($"The font ends inside the {structure} at {offset + total}.");
            }

            total += read;
        }

        _read.Add((offset, length), buffer);
        return buffer;
    }
}
