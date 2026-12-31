using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Clipboard;

// Manual BITMAPV5HEADER / BITMAPINFOHEADER codec for the CF_DIBV5 / CF_DIB clipboard formats (doc 10
// §Clipboard codec). Clipboard DIB payloads carry no BITMAPFILEHEADER (unlike a .bmp file on disk) — the
// buffer starts directly at the info header, so this does not reuse the .bmp file reader even though the
// pixel layout is otherwise the same GDI DIB shape. Only BI_RGB/BI_BITFIELDS at 24/32 bpp are recognized;
// every other combination (indexed color, RLE, 16 bpp, JPEG/PNG-in-DIB) is a typed rejection. Every
// size/offset read from the untrusted clipboard bytes is bounds-checked through SafeBinaryReader before the
// corresponding allocation, and declared dimensions are validated against DocumentLimits before any pixel
// buffer is created (NFR-10) — the declared biSizeImage/bV5SizeImage field is never trusted for sizing;
// the required pixel-array length is always computed independently from width/height/stride.
/// <summary>Pictures as Windows' clipboard holds them: a header and pixels, without the head of a file.</summary>
public static class DibV5
{
    private const uint V5HeaderSize = 124;
    private const uint LegacyHeaderSize = 40;
    private const uint BiRgb = 0;
    private const uint BiBitfields = 3;
    private const int BitfieldsTableSize = 12; // three DWORD channel masks

    // Conventional 32bpp XRGB masks used whenever a producer declares BI_RGB without explicit bitfields
    // (both the legacy 3-mask extension and BITMAPV5HEADER's embedded mask fields default to all-zero in
    // that case) — the byte layout is identical to this engine's own BGRA8 storage, so R/G/B never need a
    // shuffle; only alpha is format-dependent (DIBV5 honors an explicit mask, legacy always drops it).
    private const uint DefaultRedMask = 0x00FF0000;
    private const uint DefaultGreenMask = 0x0000FF00;
    private const uint DefaultBlueMask = 0x000000FF;
    private const uint DefaultAlphaMask = 0xFF000000;
    private const uint LcsSRgb = 0x73524742; // 'sRGB' — bV5Endpoints/Gamma are ignored under this CSType

    /// <summary>Writes a <c>CF_DIBV5</c> picture with its transparency.</summary>
    /// <param name="pixelsBgra8">The pixels with straight alpha, top row first.</param>
    /// <param name="size">The size of the picture.</param>
    public static byte[] Encode(ReadOnlySpan<byte> pixelsBgra8, SizeI size)
    {
        ValidateEncodeSize(pixelsBgra8, size);
        int w = size.Width,
            h = size.Height;
        int stride = w * 4; // 32bpp rows are already 4-byte aligned; no padding needed
        var buf = new byte[V5HeaderSize + (long)stride * h];
        WriteV5Header(buf, w, h, BiBitfields, bitCount: 32, DefaultRedMask, DefaultGreenMask, DefaultBlueMask, DefaultAlphaMask);
        // DIB rows are bottom-up by convention (positive height); our BGRA8 byte order already matches the
        // B/G/R/A mask layout above exactly, so each row is a straight copy with only the row order flipped.
        for (int y = 0; y < h; y++)
        {
            int srcRow = y * stride;
            int dstRow = (int)V5HeaderSize + (h - 1 - y) * stride;
            pixelsBgra8.Slice(srcRow, stride).CopyTo(buf.AsSpan(dstRow, stride));
        }
        return buf;
    }

    // Legacy CF_DIB fallback: 24bpp BI_RGB, alpha intentionally dropped (doc 10: legacy DIB is opaque).
    /// <summary>Writes a <c>CF_DIB</c> picture of 24 bits, which has no transparency.</summary>
    /// <param name="pixelsBgra8">The pixels, top row first.</param>
    /// <param name="size">The size of the picture.</param>
    public static byte[] EncodeLegacyDib(ReadOnlySpan<byte> pixelsBgra8, SizeI size)
    {
        ValidateEncodeSize(pixelsBgra8, size);
        int w = size.Width,
            h = size.Height;
        int stride = RowStride(w, 3);
        var buf = new byte[LegacyHeaderSize + (long)stride * h];
        WriteLegacyHeader(buf, w, h, BiRgb, bitCount: 24);
        for (int y = 0; y < h; y++)
        {
            int srcRow = y * w * 4;
            int dstRow = (int)LegacyHeaderSize + (h - 1 - y) * stride;
            for (int x = 0; x < w; x++)
            {
                int si = srcRow + x * 4;
                int di = dstRow + x * 3;
                buf[di + 0] = pixelsBgra8[si + 0]; // B
                buf[di + 1] = pixelsBgra8[si + 1]; // G
                buf[di + 2] = pixelsBgra8[si + 2]; // R — alpha (si+3) dropped: legacy DIB is opaque
            }
            // trailing row-padding bytes are already zero from `new byte[]`
        }
        return buf;
    }

    internal static (TileSurface Surface, bool HasAlpha) Decode(ReadOnlySpan<byte> bytes, TileStore store, bool legacy)
    {
        var reader = new SafeBinaryReader(bytes);
        uint headerSize = reader.ReadU32LE();
        uint expectedHeaderSize = legacy ? LegacyHeaderSize : V5HeaderSize;
        if (headerSize != expectedHeaderSize)
            throw new MalformedFileException($"Unexpected DIB header size {headerSize} (expected {expectedHeaderSize}).");

        int width = (int)reader.ReadU32LE();
        int height = (int)reader.ReadU32LE();
        ushort planes = reader.ReadU16LE();
        ushort bitCount = reader.ReadU16LE();
        uint compression = reader.ReadU32LE();
        reader.Skip(4); // biSizeImage/bV5SizeImage — never trusted for allocation sizing (NFR-10)
        reader.Skip(16); // XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant — unused by this codec

        if (planes != 1)
            throw new MalformedFileException($"Unsupported DIB planes count {planes}.");
        if (bitCount != 24 && bitCount != 32)
            throw new MalformedFileException($"Unsupported DIB bit depth {bitCount}.");
        if (compression != BiRgb && compression != BiBitfields)
            throw new MalformedFileException($"Unsupported DIB compression mode {compression}.");
        if (compression == BiBitfields && bitCount != 32)
            throw new MalformedFileException("BI_BITFIELDS is only valid at 32 bits per pixel.");

        uint redMask = 0,
            greenMask = 0,
            blueMask = 0,
            alphaMask = 0;
        if (!legacy)
        {
            // BITMAPV5HEADER carries the masks as header fields regardless of compression mode.
            redMask = reader.ReadU32LE();
            greenMask = reader.ReadU32LE();
            blueMask = reader.ReadU32LE();
            alphaMask = reader.ReadU32LE();
            reader.Skip((int)(V5HeaderSize - 56)); // CSType/Endpoints/Gamma/Intent/profile fields: unused here
        }
        else if (compression == BiBitfields)
        {
            // Legacy BITMAPINFOHEADER + BI_BITFIELDS appends exactly three DWORD masks (no alpha) right
            // after the 40-byte header, before any pixel data.
            redMask = reader.ReadU32LE();
            greenMask = reader.ReadU32LE();
            blueMask = reader.ReadU32LE();
        }

        if (width <= 0 || height == 0 || height == int.MinValue)
            throw new MalformedFileException($"Invalid DIB dimensions {width}x{height}.");
        bool bottomUp = height > 0;
        int absHeight = bottomUp ? height : -height;
        DocumentLimits.CheckDimensions(width, absHeight); // NFR-10: before any pixel allocation

        bool hasAlpha = false;
        int rShift = 0,
            gShift = 0,
            bShift = 0,
            aShift = 0;
        uint r = 0,
            g = 0,
            b = 0,
            a = 0;
        if (bitCount == 32)
        {
            r = redMask;
            g = greenMask;
            b = blueMask;
            a = legacy ? 0 : alphaMask; // legacy DIB never carries an alpha mask (opaque fallback)
            if (r == 0 && g == 0 && b == 0)
            {
                r = DefaultRedMask;
                g = DefaultGreenMask;
                b = DefaultBlueMask;
            }
            ValidateChannelMask(r, "red");
            ValidateChannelMask(g, "green");
            ValidateChannelMask(b, "blue");
            ValidateChannelMask(a, "alpha");
            ValidateDisjoint(r, g, "red", "green");
            ValidateDisjoint(r, b, "red", "blue");
            ValidateDisjoint(g, b, "green", "blue");
            hasAlpha = a != 0;
            if (hasAlpha)
            {
                ValidateDisjoint(a, r, "alpha", "red");
                ValidateDisjoint(a, g, "alpha", "green");
                ValidateDisjoint(a, b, "alpha", "blue");
                aShift = BitOperations.TrailingZeroCount(a);
            }
            rShift = BitOperations.TrailingZeroCount(r);
            gShift = BitOperations.TrailingZeroCount(g);
            bShift = BitOperations.TrailingZeroCount(b);
        }

        int bytesPerSrcPixel = bitCount / 8;
        int stride = RowStride(width, bytesPerSrcPixel);
        long neededBytes = (long)stride * absHeight; // computed independently of the untrusted declared size
        if (neededBytes > int.MaxValue)
            throw new MalformedFileException("DIB pixel data exceeds the addressable buffer size.");

        // A packed DIB places its pixels after the header AND its color table, and for BI_BITFIELDS that
        // table is three DWORDs. Producers disagree about whether a BITMAPV5HEADER — which already carries
        // the same masks as fields — still needs it: Windows appends it when it synthesizes CF_DIBV5 from a
        // CF_BITMAP or CF_DIB, while this codec's own Encode omits it. biCompression cannot tell the two
        // apart, and neither can the buffer length alone: a payload legitimately runs past its pixel array
        // for reasons that are not a color table at all — an LCS_PROFILE_EMBEDDED header puts its ICC
        // profile there, and that is never smaller than its own 128-byte header. So the twelve bytes
        // themselves decide. The block Windows synthesizes repeats the very masks the header declared, and
        // a pixel row that spelled all three would also have to leave twelve bytes spare before this could
        // misread it. Length stays a necessary condition: matching bytes with no room behind them would
        // truncate the pixel array instead.
        long remaining = bytes.Length - reader.Position;
        if (
            !legacy
            && compression == BiBitfields
            && remaining >= neededBytes + BitfieldsTableSize
            && RepeatsChannelMasks(bytes.Slice(reader.Position, BitfieldsTableSize), r, g, b)
        )
            reader.Skip(BitfieldsTableSize);

        var pixelData = reader.ReadBytes((int)neededBytes); // bounds-checked: throws on a truncated payload

        var dest = new byte[width * absHeight * 4];
        for (int y = 0; y < absHeight; y++)
        {
            int srcRow = y * stride;
            int destY = bottomUp ? absHeight - 1 - y : y;
            int destRow = destY * width * 4;
            if (bitCount == 32)
            {
                for (int x = 0; x < width; x++)
                {
                    int so = srcRow + x * 4;
                    uint pixel = (uint)(
                        pixelData[so] | (pixelData[so + 1] << 8) | (pixelData[so + 2] << 16) | (pixelData[so + 3] << 24)
                    );
                    int di = destRow + x * 4;
                    dest[di] = (byte)((pixel & b) >> bShift);
                    dest[di + 1] = (byte)((pixel & g) >> gShift);
                    dest[di + 2] = (byte)((pixel & r) >> rShift);
                    dest[di + 3] = hasAlpha ? (byte)((pixel & a) >> aShift) : (byte)0xFF;
                }
            }
            else
            {
                for (int x = 0; x < width; x++)
                {
                    int si = srcRow + x * 3;
                    int di = destRow + x * 4;
                    dest[di] = pixelData[si]; // B
                    dest[di + 1] = pixelData[si + 1]; // G
                    dest[di + 2] = pixelData[si + 2]; // R
                    dest[di + 3] = 0xFF; // 24bpp DIB has no alpha channel
                }
            }
        }

        var surfaceBase = TileSurface.CreateUniform(new SizeI(width, absHeight), TileFormat.Bgra8, 0ul, store);
        var writer = new SurfaceWriter(surfaceBase, store);
        try
        {
            SurfaceIngest.WriteBands(writer, dest, 0, absHeight, width * 4, TileFormat.Bgra8);
            var surface = writer.Complete(out var delta);
            // Befores are the uniform CreateUniform base (release no-op); Afters keep their fresh
            // writer/rent reference — see ClipboardDecodeResult's ownership note for why this is correct.
            delta.Dispose();
            return (surface, hasAlpha);
        }
        finally
        {
            writer.Dispose(); // no-op after Complete; releases un-published clones on an ingest failure
        }
    }

    // Compared against the masks this decoder RESOLVED rather than the raw header fields: those differ
    // only when a BI_BITFIELDS header declared all three as zero, and a producer that packs a block in
    // that state writes the conventional masks into it — which is what the resolution above substitutes.
    private static bool RepeatsChannelMasks(ReadOnlySpan<byte> candidate, uint redMask, uint greenMask, uint blueMask) =>
        BinaryPrimitives.ReadUInt32LittleEndian(candidate) == redMask
        && BinaryPrimitives.ReadUInt32LittleEndian(candidate[4..]) == greenMask
        && BinaryPrimitives.ReadUInt32LittleEndian(candidate[8..]) == blueMask;

    // A valid GDI bitfield mask is an 8-bit-wide contiguous run — anything else (zero-width, split bits,
    // wider than a byte) cannot be a sane per-channel mask and is rejected rather than silently misread.
    private static void ValidateChannelMask(uint mask, string name)
    {
        if (mask == 0)
            return; // channel absent (only valid for the alpha mask; callers gate that separately)
        if (BitOperations.PopCount(mask) != 8)
            throw new MalformedFileException($"DIB {name} mask must be exactly 8 bits wide.");
        int shift = BitOperations.TrailingZeroCount(mask);
        uint shifted = mask >> shift;
        if ((shifted & (shifted + 1)) != 0)
            throw new MalformedFileException($"DIB {name} mask bits are not contiguous.");
    }

    private static void ValidateDisjoint(uint a, uint b, string nameA, string nameB)
    {
        if ((a & b) != 0)
            throw new MalformedFileException($"DIB {nameA} and {nameB} masks overlap.");
    }

    private static void ValidateEncodeSize(ReadOnlySpan<byte> pixelsBgra8, SizeI size)
    {
        if (size.Width <= 0 || size.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), size, "A DIB holds at least one pixel.");
        long needed = (long)size.Width * size.Height * 4;
        if (pixelsBgra8.Length < needed)
            throw new ArgumentException(
                $"Pixel buffer too small for {size.Width}x{size.Height}: {pixelsBgra8.Length} < {needed}.",
                nameof(pixelsBgra8)
            );
    }

    private static int RowStride(int width, int bytesPerPixel) => ((width * bytesPerPixel + 3) / 4) * 4;

    private static void WriteLegacyHeader(byte[] buf, int width, int height, uint compression, ushort bitCount)
    {
        WriteU32Le(buf, 0, LegacyHeaderSize);
        WriteI32Le(buf, 4, width);
        WriteI32Le(buf, 8, height); // positive: bottom-up, matching the row order this codec writes
        WriteU16Le(buf, 12, 1); // biPlanes
        WriteU16Le(buf, 14, bitCount);
        WriteU32Le(buf, 16, compression);
        WriteU32Le(buf, 20, 0); // biSizeImage: 0 is a valid BI_RGB declaration ("let the reader compute it")
        WriteI32Le(buf, 24, 0); // biXPelsPerMeter
        WriteI32Le(buf, 28, 0); // biYPelsPerMeter
        WriteU32Le(buf, 32, 0); // biClrUsed
        WriteU32Le(buf, 36, 0); // biClrImportant
    }

    private static void WriteV5Header(
        byte[] buf,
        int width,
        int height,
        uint compression,
        ushort bitCount,
        uint redMask,
        uint greenMask,
        uint blueMask,
        uint alphaMask
    )
    {
        WriteU32Le(buf, 0, V5HeaderSize);
        WriteI32Le(buf, 4, width);
        WriteI32Le(buf, 8, height); // positive: bottom-up
        WriteU16Le(buf, 12, 1);
        WriteU16Le(buf, 14, bitCount);
        WriteU32Le(buf, 16, compression);
        WriteU32Le(buf, 20, 0); // bV5SizeImage
        WriteI32Le(buf, 24, 0);
        WriteI32Le(buf, 28, 0);
        WriteU32Le(buf, 32, 0);
        WriteU32Le(buf, 36, 0);
        WriteU32Le(buf, 40, redMask);
        WriteU32Le(buf, 44, greenMask);
        WriteU32Le(buf, 48, blueMask);
        WriteU32Le(buf, 52, alphaMask);
        WriteU32Le(buf, 56, LcsSRgb);
        // bytes 60..123 (Endpoints, Gamma, Intent, ProfileData, ProfileSize, Reserved) stay zero — ignored
        // by every consumer under LCS_sRGB, and `new byte[]` already zero-initializes them.
    }

    private static void WriteU32Le(byte[] buf, int offset, uint value)
    {
        buf[offset] = (byte)value;
        buf[offset + 1] = (byte)(value >> 8);
        buf[offset + 2] = (byte)(value >> 16);
        buf[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteI32Le(byte[] buf, int offset, int value) => WriteU32Le(buf, offset, unchecked((uint)value));

    private static void WriteU16Le(byte[] buf, int offset, ushort value)
    {
        buf[offset] = (byte)value;
        buf[offset + 1] = (byte)(value >> 8);
    }
}
