using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Ico;

// Builds icon and cursor files byte by byte: the 6-byte header, one 16-byte directory entry per image, then the
// payloads in directory order.
internal static class IcoFiles
{
    internal const int HeaderBytes = 6;
    internal const int EntryBytes = 16;
    internal const int BitmapHeaderBytes = 40;

    // One image and its directory entry. Word4 and Word6 are the planes and the bit count of an icon and the hotspot
    // of a cursor. An image with an Offset points at bytes written elsewhere, and its payload is not written; Length
    // is the declared length where that is not the payload's.
    internal sealed record Image(byte[] Payload, int DirectoryWidth, int DirectoryHeight, int Word4, int Word6)
    {
        internal uint? Offset { get; init; }

        internal uint? Length { get; init; }

        internal Image At(int x, int y) => this with { Word4 = x, Word6 = y };

        internal Image Listed(int width, int height) => this with { DirectoryWidth = width, DirectoryHeight = height };

        // The payload cut to its first bytes, the directory still declaring the whole length.
        internal Image CutTo(int bytes) => this with { Payload = Payload[..bytes], Length = Length ?? (uint)Payload.Length };
    }

    internal static byte[] Icon(params Image[] images) => Build(cursor: false, images);

    internal static byte[] Cursor(params Image[] images) => Build(cursor: true, images);

    internal static byte[] Build(bool cursor, params Image[] images) => Build(cursor, images.Length, images);

    // count is the image count the header declares.
    internal static byte[] Build(bool cursor, int count, params Image[] images)
    {
        int directoryEnd = HeaderBytes + (EntryBytes * images.Length);
        using var file = new MemoryStream();
        using var payloads = new MemoryStream();
        Span<byte> entry = stackalloc byte[EntryBytes];
        BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], (ushort)(cursor ? 2 : 1));
        BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)count);
        file.Write(entry[..HeaderBytes]);
        foreach (Image image in images)
        {
            entry.Clear();
            entry[0] = (byte)image.DirectoryWidth;
            entry[1] = (byte)image.DirectoryHeight;
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], (ushort)image.Word4);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], (ushort)image.Word6);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], image.Length ?? (uint)image.Payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], image.Offset ?? (uint)(directoryEnd + payloads.Length));
            file.Write(entry);
            if (image.Offset is null)
                payloads.Write(image.Payload);
        }
        payloads.WriteTo(file);
        return file.ToArray();
    }

    // A bitmap entry: the 40-byte header whose height counts the colour rows and the mask rows, a full palette at 8
    // bits or fewer, the colour rows and the 1-bit mask rows, both bottom-up. pixel(x, y) is the raw value BmpFixture
    // stores for image row y; masked(x, y) sets the pixel's mask bit.
    internal static Image Bitmap(
        int width,
        int height,
        int bits,
        Func<int, int, uint>? pixel = null,
        Func<int, int, bool>? masked = null
    ) => new(BitmapPayload(width, height, bits, pixel, masked), (byte)width, (byte)height, 1, bits);

    internal static byte[] BitmapPayload(
        int width,
        int height,
        int bits,
        Func<int, int, uint>? pixel = null,
        Func<int, int, bool>? masked = null
    )
    {
        uint valueMask = bits >= 32 ? uint.MaxValue : (1u << bits) - 1;
        pixel ??= (x, y) => (uint)((x * 2654435761u) ^ (y * 40503u)) & valueMask;
        masked ??= (x, y) => (x + (2 * y)) % 3 == 0;
        byte[] header = BitmapHeader(width, 2 * height, bits);
        byte[] palette = bits <= 8 ? BmpFixture.Palette(1 << bits, 4) : [];
        byte[] colour = BmpFixture.Rows(width, height, bits, pixel);
        byte[] mask = BmpFixture.Rows(width, height, 1, (x, y) => masked(x, y) ? 1u : 0u);
        return [.. header, .. palette, .. colour, .. mask];
    }

    // storedHeight is the header's own field: twice the image's height in a well-formed entry.
    internal static byte[] BitmapHeader(int width, int storedHeight, int bits, int planes = 1, int compression = 0)
    {
        var header = new byte[BitmapHeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, BitmapHeaderBytes);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), storedHeight);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), (ushort)planes);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), (ushort)bits);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), compression);
        return header;
    }

    // A PNG entry holding Rgba8 pixels that PngCodec wrote; pixels(x, y) defaults to a fixed pattern.
    internal static Image Png(int width, int height, Func<int, int, uint>? pixels = null)
    {
        pixels ??= (x, y) => (uint)((x * 2654435761u) ^ (y * 40503u));
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            BinaryPrimitives.WriteUInt32LittleEndian(rgba.AsSpan(((y * width) + x) * 4), pixels(x, y));
        using PixelBuffer image = PixelBuffer.Wrap(rgba, width, height, PixelFormat.Rgba8, width * 4);
        using var output = new MemoryStream();
        new PngCodec().Encode([new EncodeFrame(image)], output, new PngEncoderOptions(), default);
        return new(output.ToArray(), (byte)width, (byte)height, 1, 32);
    }

    // The first 33 bytes of a PNG file, its signature and IHDR chunk, with a zero CRC: all the directory walk reads.
    internal static byte[] PngHead(int width, int height, int bitDepth = 8, int colourType = 6)
    {
        var head = new byte[33];
        ReadOnlySpan<byte> start = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];
        start.CopyTo(head);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(20), height);
        head[24] = (byte)bitDepth;
        head[25] = (byte)colourType;
        return head;
    }
}
