using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Jbig2;

// 7.4.1: where a region's bitmap lies on the page. Any part of it, or all, may be outside the page. Height is the row
// count of a region of unknown length, which alone may be 0.
internal readonly record struct Jbig2Region(int Width, int Height, int X, int Y, Jbig2Operator Operator);

// Reads the fields a segment's data begins with. Data that ends inside them is malformed.
internal ref struct Jbig2SegmentFields(Jbig2Segment segment, ReadOnlyMemory<byte> data)
{
    // The region information that begins the data of every region segment.
    public const int RegionBytes = 17;

    private int _position;

    public Jbig2SegmentFields(Jbig2Segment segment)
        : this(segment, segment.Data) { }

    // The bytes after the fields read so far.
    public readonly ReadOnlyMemory<byte> Rest => data[_position..];

    // How many adaptive pixels a generic template has.
    public static int AdaptivePixels(int template) => template == 0 ? 4 : 1;

    public void Skip(int count) => Take(count);

    public byte ReadByte() => Take(1)[0];

    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));

    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    public int ReadInt32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));

    // Refuses a bitmap over the limits. The colour extension of T.88's third amendment is a flag of the region.
    public Jbig2Region ReadRegion(DecodeLimits limits)
    {
        uint width = ReadUInt32();
        uint height = ReadUInt32();
        int x = ReadInt32();
        int y = ReadInt32();
        byte flags = ReadByte();
        if (width == 0 || height == 0)
        {
            throw segment.Malformed($"codes a region of {width}x{height} pixels");
        }

        if (segment.RowCount is { } rows)
        {
            if (rows > height)
            {
                throw segment.Malformed($"codes {rows} rows of a region of {height}");
            }

            height = rows;
        }

        CheckSize(limits, width, height);
        if ((flags & 8) != 0)
        {
            throw new UnsupportedFormatException($"JBIG2 segment {segment.Number} uses the colour extension.");
        }

        int op = flags & 7;
        if (op > (int)Jbig2Operator.Replace)
        {
            throw segment.Malformed($"names combination operator {op}");
        }

        return new Jbig2Region((int)width, (int)height, x, y, (Jbig2Operator)op);
    }

    // The adaptive pixels of a generic template (figure 7).
    public Jbig2At[] ReadAdaptive(int template)
    {
        var pixels = new Jbig2At[AdaptivePixels(template)];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = ReadCodedAt();
        }

        return pixels;
    }

    // The two adaptive pixels of refinement template 0 (6.3.5.3), of which the second lies in the reference bitmap and
    // may be anywhere.
    public Jbig2At[] ReadRefinementAdaptive() => [ReadCodedAt(), ReadAt()];

    public static void CheckSize(DecodeLimits limits, uint width, long height)
    {
        if (width > int.MaxValue || height > int.MaxValue)
        {
            throw new LimitExceededException(
                $"The JBIG2 bitmap is {width}x{height} pixels; the limit is {limits.MaxWidth}x{limits.MaxHeight}."
            );
        }

        limits.CheckImage((int)width, (int)height);
    }

    private Jbig2At ReadCodedAt()
    {
        Jbig2At at = ReadAt();
        if (at.Y > 0 || (at.Y == 0 && at.X >= 0))
        {
            throw segment.Malformed($"places an adaptive pixel at ({at.X}, {at.Y}), which is not decoded yet");
        }

        return at;
    }

    private Jbig2At ReadAt()
    {
        ReadOnlySpan<byte> bytes = Take(2);
        return new Jbig2At((sbyte)bytes[0], (sbyte)bytes[1]);
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count > data.Length - _position)
        {
            throw segment.Malformed("ends inside its header fields");
        }

        _position += count;
        return data.Span.Slice(_position - count, count);
    }
}
