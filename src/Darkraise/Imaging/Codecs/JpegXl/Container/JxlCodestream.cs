using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Container;

// A file's codestream as one run of bytes: the whole file when it is bare, else the jxlc box or the joined jxlp boxes.
internal sealed class JxlCodestream
{
    private readonly IByteSource _source;
    private readonly (long Start, long Length)[] _parts;

    private JxlCodestream(IByteSource source, (long Start, long Length)[] parts, IReadOnlyList<JxlBox> boxes)
    {
        _source = source;
        _parts = parts;
        Boxes = boxes;
        foreach (var (_, length) in parts)
        {
            Length += length;
        }
    }

    public long Length { get; }

    // The container's boxes; empty for a bare codestream.
    public IReadOnlyList<JxlBox> Boxes { get; }

    public IByteSource Source => _source;

    public static JxlCodestream Open(IByteSource source, JxlReadLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        Span<byte> start = stackalloc byte[12];
        int read = source.ReadAt(0, start);
        if (JxlBoxes.IsBareCodestream(start[..read]))
        {
            return new JxlCodestream(source, [(0, source.Length)], []);
        }

        if (read < 12 || !start.SequenceEqual(JxlBoxes.Signature))
        {
            throw new MalformedFileException(
                "The JPEG XL file starts with neither a codestream nor the container signature box."
            );
        }

        var boxes = JxlBoxes.Walk(source, limits, _ => { }, (_, failure) => throw failure, cancellationToken);
        var parts = JxlBoxes.CodestreamParts(boxes, out _);
        if (parts.Count == 0)
        {
            throw new MalformedFileException("The JPEG XL container holds no codestream box.");
        }

        return new JxlCodestream(source, [.. parts], boxes);
    }

    // A reader of the codestream from offset on; each frame takes its own, as the reader buffers from its start.
    public JxlBitReader ReaderAt(long offset) => new(Length - offset, (at, destination) => Fetch(offset + at, destination));

    public void Fetch(long offset, Span<byte> destination)
    {
        foreach (var (start, count) in _parts)
        {
            if (destination.IsEmpty)
            {
                return;
            }

            if (offset >= count)
            {
                offset -= count;
                continue;
            }

            int take = (int)Math.Min(count - offset, destination.Length);
            if (_source.ReadAt(start + offset, destination[..take]) != take)
            {
                throw new MalformedFileException($"The JPEG XL codestream ends early at byte {start + offset}.");
            }

            destination = destination[take..];
            offset = 0;
        }
    }
}
