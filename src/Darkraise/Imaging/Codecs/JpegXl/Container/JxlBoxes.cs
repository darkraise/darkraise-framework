using System.Buffers.Binary;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Container;

// One top-level box of a JPEG XL container.
internal readonly record struct JxlBox(uint Type, long Offset, long HeaderSize, long Size)
{
    public long PayloadOffset => Offset + HeaderSize;

    public long PayloadSize => Size - HeaderSize;
}

// The top-level boxes of a JPEG XL file (ISO/IEC 18181-2 §9): a bare codestream starts FF 0A, a container with its
// signature box, and its codestream is a jxlc box or the jxlp boxes joined.
internal static class JxlBoxes
{
    public const uint Exif = 0x45786966; // Exif
    public const uint Xml = 0x786D6C20; // xml
    public const uint Brob = 0x62726F62; // brob
    public const uint Jxlc = 0x6A786C63; // jxlc
    public const uint Jxlp = 0x6A786C70; // jxlp
    public const uint Jbrd = 0x6A627264; // jbrd
    public const uint Jxli = 0x6A786C69; // jxli
    public const uint Ftyp = 0x66747970; // ftyp

    public static ReadOnlySpan<byte> Signature =>
        [0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D, 0x0A, 0x87, 0x0A];

    public static bool IsBareCodestream(ReadOnlySpan<byte> start) => start.Length >= 2 && start[0] == 0xFF && start[1] == 0x0A;

    // The boxes after the signature, each passed to visit as it is read. A box that does not fit ends the walk: its
    // position and failure go to broken.
    public static List<JxlBox> Walk(
        IByteSource source,
        JxlReadLimits limits,
        Action<JxlBox> visit,
        Action<long, MalformedFileException> broken,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        var boxes = new List<JxlBox>();
        Span<byte> header = stackalloc byte[16];
        long length = source.Length;
        long position = Signature.Length;
        while (position < length)
        {
            JxlCheckpoints.Check(JxlCheckpoint.Box, position, cancellationToken);
            if (boxes.Count >= limits.MaxBoxes)
            {
                throw new ImageLimitExceededException(
                    $"The JPEG XL box at {position} would be box {boxes.Count + 1}, over the MaxBoxes limit of {limits.MaxBoxes}."
                );
            }

            JxlBox box;
            try
            {
                box = ReadBox(source, header, position, length);
            }
            catch (MalformedFileException e)
            {
                broken(position, e);
                break;
            }

            boxes.Add(box);
            visit(box);
            position += box.Size;
        }

        return boxes;
    }

    // The codestream's parts in file order (a jxlp box's 4-byte index left out) and the box holding its start, null
    // when there is no codestream box. A jxlc box is the whole codestream unless jxlp boxes came first.
    public static List<(long Start, long Length)> CodestreamParts(IReadOnlyList<JxlBox> boxes, out JxlBox? first)
    {
        var parts = new List<(long Start, long Length)>();
        first = null;
        foreach (var box in boxes)
        {
            if (box.Type == Jxlc && parts.Count == 0)
            {
                parts.Add((box.PayloadOffset, box.PayloadSize));
                first = box;
                break;
            }

            if (box.Type == Jxlp && box.PayloadSize >= 4)
            {
                parts.Add((box.PayloadOffset + 4, box.PayloadSize - 4));
                first ??= box;
            }
        }

        return parts;
    }

    private static JxlBox ReadBox(IByteSource source, Span<byte> header, long position, long length)
    {
        long available = length - position;
        if (available < 8 || source.ReadAt(position, header[..8]) != 8)
        {
            throw new MalformedFileException($"The JPEG XL box header at {position} needs 8 bytes, {available} available.");
        }

        long size = BinaryPrimitives.ReadUInt32BigEndian(header);
        uint type = BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        long headerSize = 8;
        if (size == 1)
        {
            if (available < 16 || source.ReadAt(position + 8, header[8..16]) != 8)
            {
                throw new MalformedFileException(
                    $"The JPEG XL box at {position} declares a 16-byte header, {available} available."
                );
            }

            ulong large = BinaryPrimitives.ReadUInt64BigEndian(header[8..]);
            size = large > long.MaxValue ? long.MaxValue : (long)large;
            headerSize = 16;
        }
        else if (size == 0)
        {
            size = available;
        }

        if (size < headerSize || size > available)
        {
            throw new MalformedFileException(
                $"The JPEG XL box at {position} declares {size} bytes, {available} available after a {headerSize}-byte header."
            );
        }

        return new JxlBox(type, position, headerSize, size);
    }
}
