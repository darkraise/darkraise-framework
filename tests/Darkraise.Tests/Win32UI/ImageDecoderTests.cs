using System.Buffers.Binary;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class ImageDecoderTests
{
    private static string WritePng(byte[] rgb, int w, int h)
    {
        var png = PngEncoder.EncodeRgb(rgb, w, h);
        var path = Path.Combine(Path.GetTempPath(), "drui_dec_" + Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, png);
        return path;
    }

    [Fact]
    public void Decode_Png_ReturnsTightlyPackedBgraAtSourceSize()
    {
        const int w = 10,
            h = 6;
        var rgb = new byte[w * h * 3];
        for (int i = 0; i < rgb.Length; i += 3)
        {
            rgb[i] = 200;
            rgb[i + 1] = 100;
            rgb[i + 2] = 50;
        }
        var path = WritePng(rgb, w, h);
        try
        {
            var decoded = ImageDecoder.Decode(path, 512);
            Assert.NotNull(decoded);
            Assert.Equal(w, decoded!.Value.Width);
            Assert.Equal(h, decoded.Value.Height);
            Assert.Equal(w * h * 4, decoded.Value.Bgra.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_LargeImage_DownscalesToMaxDim()
    {
        const int w = 1000,
            h = 400;
        var path = WritePng(new byte[w * h * 3], w, h);
        try
        {
            var decoded = ImageDecoder.Decode(path, 256);
            Assert.NotNull(decoded);
            Assert.Equal(256, decoded!.Value.Width); // longest side capped
            Assert.Equal(102, decoded.Value.Height); // 400 * 256/1000 = 102.4 -> 102
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_NonImageFile_ReturnsNull()
    {
        var path = Path.Combine(Path.GetTempPath(), "drui_dec_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(path, "definitely not an image");
        try
        {
            Assert.Null(ImageDecoder.Decode(path, 512));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Decode_MissingFile_ReturnsNull() =>
        Assert.Null(
            ImageDecoder.Decode(Path.Combine(Path.GetTempPath(), "drui_missing_" + Guid.NewGuid().ToString("N") + ".png"), 512)
        );

    // ── In-memory decode ────────────────────────────────────────────────────────────────────────

    /// <summary>Two-tone PNG: the top half is one colour, the bottom half another, so a vertical flip is caught.</summary>
    private static byte[] TwoTonePng(int w, int h, (byte R, byte G, byte B) top, (byte R, byte G, byte B) bottom)
    {
        var rgb = new byte[w * h * 3];
        for (int y = 0; y < h; y++)
        {
            var c = y < h / 2 ? top : bottom;
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 3;
                rgb[o] = c.R;
                rgb[o + 1] = c.G;
                rgb[o + 2] = c.B;
            }
        }
        return PngEncoder.EncodeRgb(rgb, w, h);
    }

    private static (byte B, byte G, byte R, byte A) PixelAt((byte[] Bgra, int Width, int Height) img, int x, int y)
    {
        int o = (y * img.Width + x) * 4;
        return (img.Bgra[o], img.Bgra[o + 1], img.Bgra[o + 2], img.Bgra[o + 3]);
    }

    [Fact]
    public void DecodeBytes_Png_ReturnsPremultipliedBgraInTopDownOrder()
    {
        const int w = 8,
            h = 8;
        var png = TwoTonePng(w, h, (200, 100, 50), (10, 20, 30));

        var decoded = ImageDecoder.Decode(png, 512);

        Assert.NotNull(decoded);
        Assert.Equal(w, decoded!.Value.Width);
        Assert.Equal(h, decoded.Value.Height);
        Assert.Equal(w * h * 4, decoded.Value.Bgra.Length);
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), PixelAt(decoded.Value, 0, 0));
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), PixelAt(decoded.Value, w - 1, h - 1));
    }

    [Fact]
    public void DecodeBytes_LargeImage_DownscalesToMaxDim()
    {
        const int w = 1000,
            h = 400;
        var png = PngEncoder.EncodeRgb(new byte[w * h * 3], w, h);

        var decoded = ImageDecoder.Decode(png, 256);

        Assert.NotNull(decoded);
        Assert.Equal(256, decoded!.Value.Width);
        Assert.Equal(102, decoded.Value.Height);
    }

    [Fact]
    public void DecodeBytes_PngWithAlpha_PremultipliesStraightAlpha()
    {
        const int w = 4,
            h = 4;
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            var (r, g, b, a) =
                y < h / 2 ? ((byte)200, (byte)100, (byte)50, (byte)255) : ((byte)200, (byte)100, (byte)50, (byte)128);
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                rgba[o] = r;
                rgba[o + 1] = g;
                rgba[o + 2] = b;
                rgba[o + 3] = a;
            }
        }
        var png = PngEncoder.EncodeRgba(rgba, w, h);

        var decoded = ImageDecoder.Decode(png, 512);

        Assert.NotNull(decoded);
        Assert.Equal(w, decoded!.Value.Width);
        Assert.Equal(h, decoded.Value.Height);
        // Top row (alpha 255, i.e. opaque): straight and premultiplied coincide exactly.
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), PixelAt(decoded.Value, 0, 0));
        // Bottom row (alpha 128): alpha survives unchanged, RGB scales down by ~128/255 — tolerance
        // because GDI+'s own premultiplication rounding isn't guaranteed bit-identical to a hand formula.
        var (bb, gg, rr, aa) = PixelAt(decoded.Value, 0, h - 1);
        Assert.Equal(128, aa);
        Assert.InRange(bb, 23, 27); // 50 * 128/255 ≈ 25.1
        Assert.InRange(gg, 48, 52); // 100 * 128/255 ≈ 50.2
        Assert.InRange(rr, 98, 102); // 200 * 128/255 ≈ 100.4
    }

    [Fact]
    public void DecodeBytes_Bmp_Decodes()
    {
        const int w = 8,
            h = 8;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int o = (y * w + x) * 4;
            (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]) =
                y < h / 2 ? ((byte)50, (byte)100, (byte)200, (byte)255) : ((byte)30, (byte)20, (byte)10, (byte)255);
        }
        var bmp = BuildBmpFile(BuildDib(w, h, 24, topDown: false, pixels));

        var decoded = ImageDecoder.Decode(bmp, 512);

        Assert.NotNull(decoded);
        Assert.Equal(w, decoded!.Value.Width);
        Assert.Equal(h, decoded.Value.Height);
        Assert.Equal(((byte)50, (byte)100, (byte)200, (byte)255), PixelAt(decoded.Value, 0, 0));
        Assert.Equal(((byte)30, (byte)20, (byte)10, (byte)255), PixelAt(decoded.Value, w - 1, h - 1));
    }

    [Fact]
    public void DecodeBytes_Gif_Decodes()
    {
        // Canonical 1x1 GIF89a (43 bytes) — proves the stream path is format-agnostic, not PNG-specific.
        var gif = System.Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

        var decoded = ImageDecoder.Decode(gif, 512);

        Assert.NotNull(decoded);
        Assert.Equal(1, decoded!.Value.Width);
        Assert.Equal(1, decoded.Value.Height);
    }

    // A solid 4x4 RGB(200, 100, 50) bitmap, encoded to baseline JPEG via GDI+'s own encoder (the exact
    // library ImageDecoder P/Invokes into) at quality 90 — a real DCT/Huffman-coded JPEG bitstream, not
    // a hand-rolled header, same technique as the GIF constant above. Regenerated with:
    //   Add-Type -AssemblyName System.Drawing
    //   $bmp = New-Object System.Drawing.Bitmap(4,4)
    //   <fill every pixel with Color.FromArgb(255,200,100,50)>
    //   <bmp.Save(stream, jpegEncoder, quality=90 EncoderParameters)>
    private const string MinimalJpegBase64 =
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAQCAwMDAgQDAwMEBAQEBQkGBQUFBQsICAYJDQsNDQ0LDAwOEBQRDg8TDwwMEhgSExUWFxcXDhEZGxkWGhQWFxb/2wBDAQQEBAUFBQoGBgoWDwwPFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhYWFhb/wAARCAAEAAQDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwCvRRRX5Wfth//Z";

    [Fact]
    public void DecodeBytes_Jpeg_DecodesWithinLossTolerance()
    {
        var jpeg = System.Convert.FromBase64String(MinimalJpegBase64);

        var decoded = ImageDecoder.Decode(jpeg, 512);

        Assert.NotNull(decoded);
        Assert.Equal(4, decoded!.Value.Width);
        Assert.Equal(4, decoded.Value.Height);
        Assert.Equal(4 * 4 * 4, decoded.Value.Bgra.Length);

        // Source was a solid RGB(200, 100, 50) fill -> BGRA (50, 100, 200, 255). JPEG's DCT
        // quantization perturbs a solid fill by a handful of levels at quality 90 (measured: exact
        // match on this build), so a tolerance is asserted rather than exact equality since lossy
        // output is not byte-stable across GDI+ versions/machines.
        const int tolerance = 16;
        for (int i = 0; i < decoded.Value.Bgra.Length; i += 4)
        {
            Assert.InRange(decoded.Value.Bgra[i], 50 - tolerance, 50 + tolerance);
            Assert.InRange(decoded.Value.Bgra[i + 1], 100 - tolerance, 100 + tolerance);
            Assert.InRange(decoded.Value.Bgra[i + 2], 200 - tolerance, 200 + tolerance);
            Assert.Equal(255, decoded.Value.Bgra[i + 3]);
        }
    }

    [Fact]
    public void DecodeBytes_Empty_ReturnsNull() => Assert.Null(ImageDecoder.Decode(ReadOnlySpan<byte>.Empty, 512));

    [Fact]
    public void DecodeBytes_Garbage_ReturnsNull() =>
        Assert.Null(ImageDecoder.Decode(System.Text.Encoding.ASCII.GetBytes("definitely not an image"), 512));

    [Fact]
    public void DecodeBytes_NonPositiveMaxDim_ReturnsNull() =>
        Assert.Null(ImageDecoder.Decode(TwoTonePng(4, 4, (1, 2, 3), (4, 5, 6)), 0));

    [Fact]
    public void ResampleBgra_NullBuffer_ReturnsNull() => Assert.Null(ImageDecoder.Resample(null!, 4, 4, 2));

    // ── CF_DIB conversion ───────────────────────────────────────────────────────────────────────

    private const uint BiRgb = 0;
    private const uint BiBitfields = 3;
    private const byte PadFill = 0xCD; // sentinel in the stride padding — must never reach the output

    /// <summary>
    /// Synthesises a packed CF_DIB (BITMAPINFOHEADER + optional mask block + rows, no BITMAPFILEHEADER)
    /// from a top-down straight-alpha BGRA buffer.
    /// </summary>
    internal static byte[] BuildDib(
        int width,
        int height,
        int bitCount,
        bool topDown,
        byte[] topDownBgra,
        uint compression = BiRgb
    )
    {
        int stride = ((width * bitCount + 31) / 32) * 4;
        int bpp = bitCount / 8;
        int maskBytes = compression == BiBitfields ? 12 : 0;
        var dib = new byte[40 + maskBytes + stride * height];

        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(0), 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), topDown ? -height : height);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), (ushort)bitCount);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), compression);
        if (maskBytes == 12)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(40), 0x00FF0000);
            BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(44), 0x0000FF00);
            BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(48), 0x000000FF);
        }

        int pixelOffset = 40 + maskBytes;
        for (int y = 0; y < height; y++)
        {
            int dibRow = topDown ? y : height - 1 - y;
            int rowStart = pixelOffset + dibRow * stride;
            for (int x = 0; x < width; x++)
            {
                int s = (y * width + x) * 4;
                dib[rowStart + x * bpp] = topDownBgra[s];
                dib[rowStart + x * bpp + 1] = topDownBgra[s + 1];
                dib[rowStart + x * bpp + 2] = topDownBgra[s + 2];
                if (bpp == 4)
                    dib[rowStart + x * bpp + 3] = topDownBgra[s + 3];
            }
            for (int p = width * bpp; p < stride; p++)
                dib[rowStart + p] = PadFill;
        }
        return dib;
    }

    private static byte[] BuildBmpFile(byte[] dib)
    {
        var bmp = new byte[14 + dib.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2), (uint)bmp.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10), 14 + 40);
        dib.CopyTo(bmp, 14);
        return bmp;
    }

    // 3 wide so a 24bpp row (9 bytes) needs 3 bytes of stride padding.
    private static readonly byte[] OpaqueBgr =
    [
        10,
        20,
        30,
        255,
        40,
        50,
        60,
        255,
        70,
        80,
        90,
        255,
        100,
        110,
        120,
        255,
        130,
        140,
        150,
        255,
        160,
        170,
        180,
        255,
    ];

    [Fact]
    public void ConvertDib_24Bpp_BottomUp_DropsStridePaddingAndFlipsRows()
    {
        var dib = BuildDib(3, 2, 24, topDown: false, OpaqueBgr);

        var converted = DibConverter.Convert(dib);

        Assert.NotNull(converted);
        Assert.Equal(3, converted!.Value.Width);
        Assert.Equal(2, converted.Value.Height);
        Assert.Equal(OpaqueBgr, converted.Value.Bgra);
        Assert.DoesNotContain(PadFill, converted.Value.Bgra);
    }

    [Fact]
    public void ConvertDib_24Bpp_TopDown_MatchesBottomUp()
    {
        var converted = DibConverter.Convert(BuildDib(3, 2, 24, topDown: true, OpaqueBgr));

        Assert.NotNull(converted);
        Assert.Equal(3, converted!.Value.Width);
        Assert.Equal(2, converted.Value.Height);
        Assert.Equal(OpaqueBgr, converted.Value.Bgra);
    }

    // Straight-alpha source; expected output is premultiplied via (c * a + 127) / 255.
    private static readonly byte[] StraightBgra =
    [
        255,
        128,
        64,
        128,
        10,
        20,
        30,
        255,
        200,
        100,
        50,
        0,
        90,
        180,
        240,
        64,
        1,
        2,
        3,
        1,
        255,
        255,
        255,
        255,
    ];

    private static readonly byte[] PremultipliedBgra =
    [
        128,
        64,
        32,
        128,
        10,
        20,
        30,
        255,
        0,
        0,
        0,
        0,
        23,
        45,
        60,
        64,
        0,
        0,
        0,
        1,
        255,
        255,
        255,
        255,
    ];

    [Fact]
    public void ConvertDib_32BppStraightAlpha_BottomUp_Premultiplies()
    {
        var converted = DibConverter.Convert(BuildDib(3, 2, 32, topDown: false, StraightBgra));

        Assert.NotNull(converted);
        Assert.Equal(3, converted!.Value.Width);
        Assert.Equal(2, converted.Value.Height);
        Assert.Equal(PremultipliedBgra, converted.Value.Bgra);
    }

    [Fact]
    public void ConvertDib_32BppStraightAlpha_TopDown_MatchesBottomUp()
    {
        var converted = DibConverter.Convert(BuildDib(3, 2, 32, topDown: true, StraightBgra));

        Assert.NotNull(converted);
        Assert.Equal(PremultipliedBgra, converted!.Value.Bgra);
    }

    [Fact]
    public void ConvertDib_32BppAllZeroAlpha_TreatedAsOpaque()
    {
        // 32bpp BI_RGB declares the fourth byte "reserved, must be zero" — an all-zero channel means
        // "no alpha", so the image must stay visible rather than premultiplying itself away.
        var zeroAlpha = (byte[])StraightBgra.Clone();
        for (int i = 3; i < zeroAlpha.Length; i += 4)
            zeroAlpha[i] = 0;

        var converted = DibConverter.Convert(BuildDib(3, 2, 32, topDown: true, zeroAlpha));

        Assert.NotNull(converted);
        for (int i = 0; i < zeroAlpha.Length; i += 4)
        {
            Assert.Equal(zeroAlpha[i], converted!.Value.Bgra[i]);
            Assert.Equal(zeroAlpha[i + 1], converted.Value.Bgra[i + 1]);
            Assert.Equal(zeroAlpha[i + 2], converted.Value.Bgra[i + 2]);
            Assert.Equal((byte)255, converted.Value.Bgra[i + 3]);
        }
    }

    [Fact]
    public void ConvertDib_32BppBitfields_SkipsMaskBlock()
    {
        var converted = DibConverter.Convert(BuildDib(3, 2, 32, topDown: true, StraightBgra, BiBitfields));

        Assert.NotNull(converted);
        Assert.Equal(PremultipliedBgra, converted!.Value.Bgra);
    }

    /// <summary>
    /// Synthesises a packed CF_DIB with a full BITMAPV4HEADER (biSize = 108, the masks living INSIDE
    /// the header at the same offset 40 a trailing mask block would use) rather than a 40-byte
    /// BITMAPINFOHEADER plus a separate 12-byte mask block. Pixel data starts immediately at offset
    /// 108 — there is no extra mask block to skip for this header size.
    /// </summary>
    private static byte[] BuildDibV4(int width, int height, bool topDown, byte[] topDownBgra)
    {
        const int headerSize = 108; // BITMAPV4HEADER
        int stride = ((width * 32 + 31) / 32) * 4;
        var dib = new byte[headerSize + stride * height];

        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(0), headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), topDown ? -height : height);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), BiBitfields);
        // bV4RedMask/bV4GreenMask/bV4BlueMask — offsets 40/44/48 inside the V4 header itself.
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(40), 0x00FF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(44), 0x0000FF00);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(48), 0x000000FF);

        for (int y = 0; y < height; y++)
        {
            int dibRow = topDown ? y : height - 1 - y;
            int rowStart = headerSize + dibRow * stride;
            for (int x = 0; x < width; x++)
            {
                int s = (y * width + x) * 4;
                dib[rowStart + x * 4] = topDownBgra[s];
                dib[rowStart + x * 4 + 1] = topDownBgra[s + 1];
                dib[rowStart + x * 4 + 2] = topDownBgra[s + 2];
                dib[rowStart + x * 4 + 3] = topDownBgra[s + 3];
            }
        }
        return dib;
    }

    [Fact]
    public void ConvertDib_V4Header_PixelDataStartsImmediatelyAfterFullHeader()
    {
        var converted = DibConverter.Convert(BuildDibV4(3, 2, topDown: true, StraightBgra));

        Assert.NotNull(converted);
        Assert.Equal(3, converted!.Value.Width);
        Assert.Equal(2, converted.Value.Height);
        Assert.Equal(PremultipliedBgra, converted.Value.Bgra);
    }

    [Fact]
    public void ConvertDib_NonStandardBitfieldMasks_ReturnsNull()
    {
        var dib = BuildDib(3, 2, 32, topDown: true, StraightBgra, BiBitfields);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(40), 0x000000FF); // swapped R/B

        Assert.Null(DibConverter.Convert(dib));
    }

    [Fact]
    public void ConvertDib_UnsupportedBitCount_ReturnsNull()
    {
        var dib = BuildDib(4, 2, 32, topDown: true, new byte[4 * 2 * 4]);
        BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14), 8);

        Assert.Null(DibConverter.Convert(dib));
    }

    [Fact]
    public void ConvertDib_UnsupportedCompression_ReturnsNull()
    {
        var dib = BuildDib(3, 2, 24, topDown: true, OpaqueBgr);
        BinaryPrimitives.WriteUInt32LittleEndian(dib.AsSpan(16), 1); // BI_RLE8

        Assert.Null(DibConverter.Convert(dib));
    }

    [Fact]
    public void ConvertDib_TruncatedPixelData_ReturnsNull()
    {
        var dib = BuildDib(3, 2, 24, topDown: true, OpaqueBgr);

        Assert.Null(DibConverter.Convert(dib.AsSpan(0, dib.Length - 1)));
    }

    [Fact]
    public void ConvertDib_ZeroHeight_ReturnsNull()
    {
        var dib = BuildDib(3, 2, 24, topDown: true, OpaqueBgr);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), 0);

        Assert.Null(DibConverter.Convert(dib));
    }

    [Fact]
    public void ConvertDib_Empty_ReturnsNull() => Assert.Null(DibConverter.Convert(ReadOnlySpan<byte>.Empty));

    [Fact]
    public void ConvertDib_ImplausibleDimensions_ReturnsNullWithoutThrowing()
    {
        // Clipboard bytes are untrusted: at these extremes stride * height overflows long, so an
        // unguarded size check would wrap and let the allocation through.
        var dib = BuildDib(3, 2, 32, topDown: true, StraightBgra);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), int.MaxValue);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), int.MaxValue);

        Assert.Null(DibConverter.Convert(dib));
    }
}
