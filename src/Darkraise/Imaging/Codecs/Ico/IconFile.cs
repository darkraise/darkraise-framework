using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

// One directory entry as the walk left it. Offset and Length are the entry's byte range, clipped to the file.
// BitsPerSample is what ImageInfo reports for the image, and PaletteColors the count of four-byte palette entries
// after a bitmap header. A dropped entry (Entry.Frame -1) keeps the directory's size, and nothing more of it is read.
internal readonly record struct IconImage(IconEntry Entry, long Offset, long Length, int BitsPerSample, int PaletteColors);

// The walk of an icon or cursor file: the 6-byte header, the 16-byte directory entries and the first bytes of each
// image, never its pixels.
//
// Every entry is read through a view of its own byte range, its offset and declared length clipped to the file, and
// no byte outside that range is read as part of it. An image's size and depth come from its 40-byte bitmap header,
// whose height counts the colour rows and the mask rows together, or from its PNG IHDR, of which only the first 33
// bytes of the PNG are read: a full chunk walk per entry would make entries that share bytes quadratic.
//
// An entry is dropped with ico.truncated when its range ends before its bitmap header and palette do, or when it is
// a PNG whose declared bytes are not all in the file, and with ico.corrupt-entry when it holds neither a PNG with a
// usable IHDR nor a usable bitmap header, or when keeping it would take the kept entries' lengths, summed in
// directory order, past the length of the file. That sum is what stops entries that overlap from making one call
// read the same bytes more often than the file is long. A bitmap entry whose range ends inside its rows or its mask
// is kept, with ico.truncated. A file with no entry left is refused.
//
// The kept entries are the frames, best first: the most pixels, then the higher bit depth, then directory order.
internal sealed class IconFile
{
    internal const int SniffLength = 22;
    internal const string TruncatedCode = "ico.truncated";
    internal const string CorruptEntryCode = "ico.corrupt-entry";

    private const int HeaderBytes = 6;
    private const int EntryBytes = 16;
    private const int BitmapHeaderBytes = 40;
    private const int PngHeadBytes = 33;

    private readonly IconImage[] _images;
    private readonly int[] _frames;
    private readonly DecodeWarning[] _warnings;

    private IconFile(bool isCursor, IconImage[] images, int[] frames, DecodeWarning[] warnings)
    {
        IsCursor = isCursor;
        _images = images;
        _frames = frames;
        _warnings = warnings;
    }

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    internal bool IsCursor { get; }

    // The directory entries in file order.
    internal IReadOnlyList<IconImage> Images => _images;

    // The directory index of each frame, best first.
    internal IReadOnlyList<int> Frames => _frames;

    // The warnings the directory and the file's length establish, in directory order.
    internal IReadOnlyList<DecodeWarning> Warnings => _warnings;

    // The first entry's reserved byte and its image offset, which cannot lie inside the directory, are what tell a
    // directory from another format's first bytes.
    internal static bool Sniff(ReadOnlySpan<byte> header, bool cursor)
    {
        if (header.Length < SniffLength)
            return false;
        int count = U16(header, 4);
        return U16(header, 0) == 0
            && U16(header, 2) == (cursor ? 2 : 1)
            && count >= 1
            && header[HeaderBytes + 3] == 0
            && U32(header, HeaderBytes + 12) >= (uint)(HeaderBytes + (EntryBytes * count));
    }

    internal static IconFile Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
        Read(source, limits, null, cancellationToken);

    // cursor names the one type the caller reads: a file of the other type is refused before its directory is walked.
    internal static IconFile Read(IByteSource source, DecodeLimits limits, bool? cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[HeaderBytes];
        if (source.ReadAt(0, header) < HeaderBytes)
            throw new MalformedFileException("The icon header is truncated.");
        int type = U16(header, 2);
        if (U16(header, 0) != 0 || type is not (1 or 2))
            throw new MalformedFileException("Not an icon or cursor file: its first words are not 0 and 1 or 2.");
        bool isCursor = type == 2;
        if (cursor is { } wanted && wanted != isCursor)
            throw new MalformedFileException(
                isCursor ? "The file is a cursor, not an icon." : "The file is an icon, not a cursor."
            );
        int count = U16(header, 4);
        if (count == 0)
            throw new MalformedFileException("The icon directory lists no image.");
        if (count > limits.MaxFrames)
            throw new ImageLimitExceededException($"The icon directory lists {count} images; the limit is {limits.MaxFrames}.");
        int directoryBytes = EntryBytes * count;
        if (HeaderBytes + directoryBytes > source.Length)
            throw new MalformedFileException("The icon directory is truncated.");

        IconImage[] images = AllocationHook.Allocate<IconImage>(count);
        var warnings = new List<DecodeWarning>();
        int kept = 0;
        byte[] directory = CodecBuffers.Rent(directoryBytes);
        try
        {
            if (source.ReadAt(HeaderBytes, directory.AsSpan(0, directoryBytes)) < directoryBytes)
                throw new MalformedFileException("The source ended before the length it reports.");
            long keptBytes = 0;
            for (int i = 0; i < count; i++)
            {
                CodecCheckpoints.Check(CodecCheckpoints.IcoEntry, i, cancellationToken);
                ReadOnlySpan<byte> entry = directory.AsSpan(i * EntryBytes, EntryBytes);
                images[i] = Walk(source, i, entry, isCursor, limits, ref keptBytes, warnings);
                if (images[i].Entry.Frame == 0)
                    kept++;
            }
        }
        finally
        {
            CodecBuffers.Return(directory);
        }
        if (kept == 0)
            throw new MalformedFileException("The icon holds no image that can be read.");

        int[] frames = AllocationHook.Allocate<int>(kept);
        for (int i = 0, k = 0; i < count; i++)
        {
            if (images[i].Entry.Frame == 0)
                frames[k++] = i;
        }
        Array.Sort(frames, (a, b) => BestFirst(images[a].Entry, a, images[b].Entry, b));
        for (int k = 0; k < frames.Length; k++)
            images[frames[k]] = images[frames[k]] with { Entry = images[frames[k]].Entry with { Frame = k } };
        return new IconFile(isCursor, images, frames, [.. warnings]);
    }

    // What Identify and every decode report: frame 0's size and stored depth.
    internal ImageInfo Describe(string formatId)
    {
        IconImage best = _images[_frames[0]];
        return new ImageInfo
        {
            FormatId = formatId,
            Width = best.Entry.Width,
            Height = best.Entry.Height,
            PixelFormat = PixelFormat.Bgra8,
            BitsPerSample = best.BitsPerSample,
            FrameCount = _frames.Length,
            Warnings = _warnings,
        };
    }

    private static int BestFirst(IconEntry a, int indexA, IconEntry b, int indexB)
    {
        int order = ((long)b.Width * b.Height).CompareTo((long)a.Width * a.Height);
        if (order == 0)
            order = b.BitsPerPixel.CompareTo(a.BitsPerPixel);
        return order != 0 ? order : indexA.CompareTo(indexB);
    }

    // One directory entry: a kept image has Frame 0 until the frames are ordered. keptBytes is the sum of the kept
    // entries' lengths so far.
    private static IconImage Walk(
        IByteSource source,
        int index,
        ReadOnlySpan<byte> entry,
        bool cursor,
        DecodeLimits limits,
        ref long keptBytes,
        List<DecodeWarning> warnings
    )
    {
        // A cursor's directory holds its hotspot where an icon's holds the planes and the bit count.
        int bitCountOrHotspotY = U16(entry, 6);
        PointI hotspot = cursor ? new PointI(U16(entry, 4), bitCountOrHotspotY) : default;
        uint declared = U32(entry, 8);
        uint offset = U32(entry, 12);
        using var range = new SliceSource(source, offset, declared);
        long end = Math.Min(offset, source.Length) + range.Length;

        // 33 bytes answer a PNG; a bitmap header needs the seven after them.
        Span<byte> head = stackalloc byte[BitmapHeaderBytes];
        int held = range.ReadAt(0, head[..PngHeadBytes]);
        bool png = head[..held].StartsWith(PngSignature);
        if (!png && held == PngHeadBytes)
            held += range.ReadAt(PngHeadBytes, head[PngHeadBytes..]);
        head = head[..held];

        int width = 0;
        int height = 0;
        int bits = 0;
        int sampleBits = 0;
        int colors = 0;
        string? code = null;
        string problem = "";
        if (png)
        {
            if (offset + (long)declared > source.Length)
                (code, problem) = (TruncatedCode, "its PNG image ends before its declared length");
            else if (!TryReadPngHead(head, out width, out height, out bits, out sampleBits))
                (code, problem) = (CorruptEntryCode, "its PNG image has no usable IHDR chunk");
        }
        else if (held >= 4 && U32(head, 0) == BitmapHeaderBytes)
        {
            if (held < BitmapHeaderBytes)
                (code, problem) = (TruncatedCode, "its data ends inside its bitmap header");
            else if (!TryReadBitmapHeader(head, out width, out height, out bits, out colors))
                (code, problem) = (CorruptEntryCode, "its bitmap header is not one an icon can hold");
            else if (BitmapHeaderBytes + (4L * colors) > range.Length)
                (code, problem) = (TruncatedCode, "its data ends inside its palette");
            sampleBits =
                bits <= 8 ? bits
                : bits == 16 ? 5
                : 8;
        }
        else if (held < 4 || (held < PngSignature.Length && PngSignature.StartsWith(head)))
        {
            (code, problem) = (TruncatedCode, "its data ends before its header");
        }
        else
        {
            (code, problem) = (CorruptEntryCode, "it holds neither a PNG image nor a 40-byte bitmap header");
        }

        if (code is null && keptBytes + range.Length > source.Length)
            (code, problem) = (
                CorruptEntryCode,
                "its bytes would take the kept entries past the length of the file"
            );

        if (code is not null)
        {
            // The damage of a truncated entry is where its bytes stop; of a corrupt one, where they start.
            long at = code == TruncatedCode ? end : offset;
            warnings.Add(new DecodeWarning(code, $"entry {index} is dropped: {problem}, at byte {at}"));
            int listedBits = cursor ? 0 : bitCountOrHotspotY;
            return new IconImage(
                new IconEntry(DirectorySize(entry[0]), DirectorySize(entry[1]), listedBits, png, hotspot, -1),
                offset,
                range.Length,
                0,
                0
            );
        }

        limits.CheckImage(width, height);
        keptBytes += range.Length;
        if (!png && EndsInsidePixels(width, height, bits, colors, range.Length))
            warnings.Add(new DecodeWarning(TruncatedCode, $"entry {index} ends inside its pixel data at byte {end}"));
        return new IconImage(new IconEntry(width, height, bits, png, hotspot, 0), offset, range.Length, sampleBits, colors);
    }

    private static int DirectorySize(byte stored) => stored == 0 ? 256 : stored;

    // The signature and the IHDR chunk, whose CRC is not checked here: PngCodec checks it when it decodes the image.
    private static bool TryReadPngHead(ReadOnlySpan<byte> head, out int width, out int height, out int bits, out int sampleBits)
    {
        width = height = bits = sampleBits = 0;
        if (
            head.Length < PngHeadBytes
            || BinaryPrimitives.ReadUInt32BigEndian(head[8..]) != 13
            || !head.Slice(12, 4).SequenceEqual("IHDR"u8)
        )
            return false;
        uint storedWidth = BinaryPrimitives.ReadUInt32BigEndian(head[16..]);
        uint storedHeight = BinaryPrimitives.ReadUInt32BigEndian(head[20..]);
        int depth = head[24];
        int channels = head[25] switch
        {
            0 or 3 => 1,
            4 => 2,
            2 => 3,
            6 => 4,
            _ => 0,
        };
        if (storedWidth is 0 or > int.MaxValue || storedHeight is 0 or > int.MaxValue)
            return false;
        if (channels == 0 || depth is not (1 or 2 or 4 or 8 or 16))
            return false;
        (width, height, bits, sampleBits) = ((int)storedWidth, (int)storedHeight, depth * channels, depth);
        return true;
    }

    // An icon's bitmap is uncompressed, of one plane, bottom-up, and holds at least one colour row and one mask row.
    // The palette of an image of 8 bits or fewer has the header's colour count, or all 2^bits entries when that is 0
    // or more than they are; a deeper image has none.
    private static bool TryReadBitmapHeader(ReadOnlySpan<byte> head, out int width, out int height, out int bits, out int colors)
    {
        width = BinaryPrimitives.ReadInt32LittleEndian(head[4..]);
        int storedHeight = BinaryPrimitives.ReadInt32LittleEndian(head[8..]);
        int planes = U16(head, 12);
        bits = U16(head, 14);
        uint compression = U32(head, 16);
        uint colorsUsed = U32(head, 32);
        height = storedHeight / 2;
        colors = 0;
        if (width <= 0 || storedHeight < 2 || planes != 1 || compression != 0)
            return false;
        if (bits is not (1 or 2 or 4 or 8 or 16 or 24 or 32))
            return false;
        if (bits <= 8)
            colors = colorsUsed == 0 || colorsUsed > 1u << bits ? 1 << bits : (int)colorsUsed;
        return true;
    }

    // Whether a bitmap's byte range ends before its last pixel does. Colour rows and mask rows are padded to four
    // bytes, and the last mask row needs no padding. 128 bits: under lifted limits the rows pass 63.
    private static bool EndsInsidePixels(int width, int height, int bits, int colors, long held)
    {
        long colourStride = (((long)width * bits) + 31) / 32 * 4;
        long maskStride = ((long)width + 31) / 32 * 4;
        long lastMaskRow = ((long)width + 7) / 8;
        Int128 needed = BitmapHeaderBytes + (4L * colors) + lastMaskRow;
        needed += ((Int128)colourStride * height) + ((Int128)maskStride * (height - 1));
        return needed > held;
    }

    private static int U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);

    private static uint U32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes[offset..]);
}
