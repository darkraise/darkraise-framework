namespace Darkraise.Win32UI.Graphics;

using System.Buffers.Binary;

/// <summary>
/// Converts a packed CF_DIB — a <c>BITMAPINFOHEADER</c> followed by optional channel masks, an
/// optional palette and the pixel rows, with NO <c>BITMAPFILEHEADER</c> — into the framework's
/// canonical image buffer: top-down, tightly packed (stride = width * 4), PREMULTIPLIED BGRA8, the
/// same shape <see cref="ImageDecoder"/> produces and <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/>
/// consumes. Clipboard bitmaps arrive in this shape, and GDI+ cannot decode them because it expects a
/// container format. Anything unsupported returns null rather than being guessed at.
/// </summary>
internal static class DibConverter
{
    private const int BitmapInfoHeaderSize = 40;
    private const int MaskOffset = 40; // masks sit right after the 40-byte core header in every layout
    private const int MaskBlockSize = 12; // three DWORDs, present only when the header itself is 40 bytes
    private const uint BiRgb = 0;
    private const uint BiBitfields = 3;

    // The only BI_BITFIELDS layout accepted: byte-for-byte identical to BI_RGB (B, G, R, A in memory),
    // so no channel shuffling is needed. This is what Windows writes for 32bpp clipboard DIBs.
    private const uint StandardRedMask = 0x00FF0000;
    private const uint StandardGreenMask = 0x0000FF00;
    private const uint StandardBlueMask = 0x000000FF;

    /// <summary>
    /// Converts packed CF_DIB bytes to premultiplied BGRA8. Handles 24bpp and 32bpp, BI_RGB and
    /// BI_BITFIELDS with the standard masks, and both bottom-up (positive <c>biHeight</c>) and top-down
    /// (negative <c>biHeight</c>) row orders. Returns null when the data is truncated, malformed or in
    /// an unsupported format.
    /// </summary>
    public static (byte[] Bgra, int Width, int Height)? Convert(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < BitmapInfoHeaderSize)
            return null;

        uint headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        if (headerSize < BitmapInfoHeaderSize || headerSize > (uint)dib.Length)
            return null;

        int width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        int signedHeight = BinaryPrimitives.ReadInt32LittleEndian(dib[8..]);
        ushort planes = BinaryPrimitives.ReadUInt16LittleEndian(dib[12..]);
        ushort bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]);
        uint paletteEntries = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);

        // int.MinValue is rejected up front because it has no positive counterpart to negate.
        if (width <= 0 || signedHeight is 0 or int.MinValue || planes != 1 || (bitCount != 24 && bitCount != 32))
            return null;

        // A positive biHeight means the rows are stored bottom-up: the first row in the buffer is the
        // BOTTOM row of the image. Negative means they are already in top-down order.
        bool bottomUp = signedHeight > 0;
        int height = bottomUp ? signedHeight : -signedHeight;

        int maskBlockSize = 0;
        if (compression == BiBitfields)
        {
            if (bitCount != 32 || dib.Length < MaskOffset + MaskBlockSize)
                return null;
            // V4/V5 headers carry the masks inside the header, so only the 40-byte form pushes the
            // pixel data further out — but the masks themselves start at offset 40 in both layouts.
            maskBlockSize = headerSize == BitmapInfoHeaderSize ? MaskBlockSize : 0;
            if (
                BinaryPrimitives.ReadUInt32LittleEndian(dib[MaskOffset..]) != StandardRedMask
                || BinaryPrimitives.ReadUInt32LittleEndian(dib[(MaskOffset + 4)..]) != StandardGreenMask
                || BinaryPrimitives.ReadUInt32LittleEndian(dib[(MaskOffset + 8)..]) != StandardBlueMask
            )
                return null;
        }
        else if (compression != BiRgb)
            return null;

        // Bound the pixel count before any further arithmetic: biWidth/biHeight are untrusted, and at
        // their extremes stride * height would overflow long and wrap past the truncation check below.
        // This bound is ALSO what keeps `int o = y * width * 4` below safe in the pixel loop further
        // down: the worst case (width = 1, height at the cap) puts the last row's offset at
        // 2,146,435,064, still inside int.MaxValue. Relaxing this cap, or adding a wider pixel format,
        // invalidates that and would need `o` widened to `long`.
        long pixelCount = (long)width * height;
        if (pixelCount > 0x7FEFFFFF / 4) // .NET max single-dimension array length, 4 bytes per pixel
            return null;

        long stride = (((long)width * bitCount + 31) / 32) * 4; // DIB rows pad up to a 4-byte boundary
        long pixelOffset = headerSize + maskBlockSize + (long)paletteEntries * 4;
        if (pixelOffset + stride * height > dib.Length)
            return null;

        int bytesPerPixel = bitCount / 8;
        var bgra = new byte[pixelCount * 4];
        for (int y = 0; y < height; y++)
        {
            var row = dib.Slice((int)(pixelOffset + (bottomUp ? height - 1 - y : y) * stride), (int)stride);
            int o = y * width * 4;
            for (int x = 0; x < width; x++, o += 4)
            {
                int s = x * bytesPerPixel;
                bgra[o] = row[s];
                bgra[o + 1] = row[s + 1];
                bgra[o + 2] = row[s + 2];
                bgra[o + 3] = bytesPerPixel == 4 ? row[s + 3] : (byte)255;
            }
        }

        if (bitCount == 32)
            Premultiply(bgra);
        return (bgra, width, height);
    }

    /// <summary>
    /// Turns the DIB's straight-alpha fourth byte into the premultiplied form the framework requires —
    /// the exact inverse of the un-premultiply in <see cref="HIconFactory"/>.
    /// </summary>
    /// <remarks>
    /// A 32bpp channel that is zero on EVERY pixel is treated as "no alpha channel" and forced fully
    /// opaque, rather than "fully transparent", because 32bpp <c>BI_RGB</c> declares the fourth byte
    /// reserved-must-be-zero and most producers honour that. Two consequences follow that a caller
    /// building on top of this (e.g. a public <c>ImageSource</c>) needs to know:
    /// <list type="bullet">
    /// <item>A source that is legitimately, intentionally fully transparent is indistinguishable from
    /// "no alpha channel" and comes out fully opaque instead. There is no bit pattern that means
    /// "really all-zero alpha" once this heuristic is applied.</item>
    /// <item>The rescue only fires when EVERY pixel's fourth byte is zero. A producer that writes
    /// uninitialised garbage into the reserved byte instead of zero — rather than a real alpha
    /// channel — will have that garbage read as alpha and premultiplied against it, corrupting the
    /// image, since a single non-zero byte anywhere is enough to select the straight-alpha path.</item>
    /// </list>
    /// </remarks>
    private static void Premultiply(byte[] bgra)
    {
        bool hasAlpha = false;
        for (int i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        if (!hasAlpha)
        {
            // 32bpp BI_RGB declares the fourth byte "reserved; must be zero" and most producers honour
            // that, so an all-zero channel means "no alpha channel", not "fully transparent". Taking it
            // literally would premultiply the whole image away to nothing.
            for (int i = 3; i < bgra.Length; i += 4)
                bgra[i] = 255;
            return;
        }

        for (int i = 0; i < bgra.Length; i += 4)
        {
            byte a = bgra[i + 3];
            if (a == 255)
                continue;
            bgra[i] = (byte)((bgra[i] * a + 127) / 255);
            bgra[i + 1] = (byte)((bgra[i + 1] * a + 127) / 255);
            bgra[i + 2] = (byte)((bgra[i + 2] * a + 127) / 255);
        }
    }
}
