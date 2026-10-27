using System;
using System.Buffers.Binary;
using Darkraise.Games.DontStarve.Formats;
using Xunit;

namespace Darkraise.Tests.Games.DontStarve;

public class KtexEncoderTests
{
    // Opaque, so premultiplying on write and demultiplying on read are both exact.
    private static byte[] Pattern(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i++)
            rgba[i] = i % 4 == 3 ? (byte)255 : (byte)(i * 37 % 256);
        return rgba;
    }

    private static byte[] RawRgbaKtex(byte[] pixels, int width, int height)
    {
        var bytes = new byte[18 + pixels.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 0x5845544B);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), ((uint)KtexPixelFormat.Rgba << 4) | (1u << 9) | (1u << 13));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), (ushort)height);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), (ushort)(width * 4));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), (uint)pixels.Length);
        pixels.CopyTo(bytes, 18);
        return bytes;
    }

    [Fact]
    public void Decoding_TurnsTheStoredPremultipliedColourIntoStraightColour()
    {
        // Stored red first: half-transparent red premultiplied to 128.
        Assert.True(KtexDecoder.TryDecode(RawRgbaKtex([128, 0, 0, 128], 1, 1), out var image));
        Assert.Equal(new byte[] { 255, 0, 0, 128 }, image!.Rgba);
    }

    [Fact]
    public void Encoding_StoresColourPremultipliedByAlpha()
    {
        var bytes = KtexEncoder.Encode([255, 0, 0, 128], 1, 1, KtexPixelFormat.Rgba);
        Assert.Equal(new byte[] { 128, 0, 0, 128 }, bytes.AsSpan(18, 4).ToArray());
    }

    [Fact]
    public void AStoredPremultipliedPixel_SurvivesDecodeAndEncodeUnchanged()
    {
        var stored = new byte[] { 3, 7, 10, 10, 40, 0, 90, 200, 0, 0, 0, 0, 1, 1, 1, 1 };
        Assert.True(KtexDecoder.TryDecode(RawRgbaKtex(stored, 4, 1), out var image));
        var bytes = KtexEncoder.Encode(image!.Rgba, 4, 1, KtexPixelFormat.Rgba);
        Assert.Equal(stored, bytes.AsSpan(18).ToArray());
    }

    private static (int Width, int Height, int Pitch, uint DataSize) MipHeader(byte[] ktex) =>
        (
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(8)),
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(10)),
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(12)),
            BinaryPrimitives.ReadUInt32LittleEndian(ktex.AsSpan(14))
        );

    // Black and white only, opaque: both are exact in 565 and are the colour-range ends of every block,
    // so a DXT encoder that reads its input reproduces them within rounding.
    private static byte[] BlackWhiteBlocks(bool withAlpha)
    {
        var rgba = new byte[8 * 8 * 4];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                bool white = (x / 4, y / 4) switch
                {
                    (0, 0) => x % 4 >= 2, // vertical split
                    (1, 0) => true, // all white
                    (0, 1) => y % 4 < 2, // horizontal split
                    _ => (x + y) % 2 == 0, // checker
                };
                int i = (y * 8 + x) * 4;
                byte v = white ? (byte)255 : (byte)0;
                rgba[i] = v;
                rgba[i + 1] = v;
                rgba[i + 2] = v;
                rgba[i + 3] = withAlpha && (x + 2 * y) % 3 == 0 ? (byte)0 : (byte)255;
            }
        }
        return rgba;
    }

    [Fact]
    public void RawRgba_RoundTripsByteForByte_AtASizeThatIsNotAMultipleOfFour()
    {
        var rgba = Pattern(5, 3);
        var bytes = KtexEncoder.Encode(rgba, 5, 3, KtexPixelFormat.Rgba);
        Assert.True(KtexDecoder.TryDecode(bytes, out var image));
        Assert.Equal(KtexPixelFormat.Rgba, image!.Format);
        Assert.Equal(5, image.Width);
        Assert.Equal(3, image.Height);
        Assert.Equal(rgba, image.Rgba);
        Assert.Equal((5, 3, 20, 60u), MipHeader(bytes));
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt3)]
    [InlineData(KtexPixelFormat.Rgb)]
    [InlineData(KtexPixelFormat.Unknown)]
    public void FormatsTheDecoderCannotOpen_AreRefused(KtexPixelFormat format)
    {
        Assert.Throws<NotSupportedException>(() => KtexEncoder.Encode(Pattern(4, 4), 4, 4, format));
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt1, 16384)]
    [InlineData(KtexPixelFormat.Dxt5, 16380)]
    [InlineData(KtexPixelFormat.Rgba, 16383)]
    public void MaxWidth_IsTheWidestRowWhosePitchFitsSixteenBits(KtexPixelFormat format, int expected)
    {
        Assert.Equal(expected, KtexEncoder.MaxWidth(format));
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt1, 16384, 32768)]
    [InlineData(KtexPixelFormat.Dxt5, 16380, 65520)]
    [InlineData(KtexPixelFormat.Rgba, 16383, 65532)]
    public void AtMaxWidth_ThePitchIsWrittenExactly(KtexPixelFormat format, int width, int pitch)
    {
        var bytes = KtexEncoder.Encode(new byte[width * 4], width, 1, format);
        var header = MipHeader(bytes);
        Assert.Equal(width, header.Width);
        Assert.Equal(1, header.Height);
        Assert.Equal(pitch, header.Pitch);
        Assert.Equal((uint)(bytes.Length - 18), header.DataSize);
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt5, 16381, 1)]
    [InlineData(KtexPixelFormat.Rgba, 16384, 1)]
    [InlineData(KtexPixelFormat.Dxt1, 16385, 1)]
    [InlineData(KtexPixelFormat.Rgba, 1, 16385)]
    [InlineData(KtexPixelFormat.Rgba, 0, 1)]
    public void ASizeOutsideTheFormatsRange_IsRefused(KtexPixelFormat format, int width, int height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            KtexEncoder.Encode(new byte[Math.Max(1, width) * Math.Max(1, height) * 4], width, height, format)
        );
    }

    private static int MipCount(byte[] ktex) => (int)((BinaryPrimitives.ReadUInt32LittleEndian(ktex.AsSpan(4)) >> 13) & 0x1F);

    private static (int Width, int Height, int Pitch, uint DataSize) MipHeader(byte[] ktex, int level)
    {
        int at = 8 + level * 10;
        return (
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(at)),
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(at + 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(ktex.AsSpan(at + 4)),
            BinaryPrimitives.ReadUInt32LittleEndian(ktex.AsSpan(at + 6))
        );
    }

    [Fact]
    public void AMipChain_HasOneHeaderPerHalvedLevel_AndKeepsTheFullSizeImage()
    {
        var rgba = Pattern(8, 4);
        var bytes = KtexEncoder.Encode(rgba, 8, 4, KtexPixelFormat.Rgba, mipCount: 4);
        Assert.Equal(4, MipCount(bytes));
        Assert.Equal((8, 4, 32, 128u), MipHeader(bytes, 0));
        Assert.Equal((4, 2, 16, 32u), MipHeader(bytes, 1));
        Assert.Equal((2, 1, 8, 8u), MipHeader(bytes, 2));
        Assert.Equal((1, 1, 4, 4u), MipHeader(bytes, 3));
        Assert.Equal(8 + 4 * 10 + 128 + 32 + 8 + 4, bytes.Length);
        Assert.True(KtexDecoder.TryDecode(bytes, out var image));
        Assert.Equal(rgba, image!.Rgba);
    }

    [Fact]
    public void LevelsBeyondAOneByOnePixel_AreNotWritten()
    {
        var bytes = KtexEncoder.Encode(Pattern(4, 4), 4, 4, KtexPixelFormat.Dxt5, mipCount: 10);
        Assert.Equal(3, MipCount(bytes));
        Assert.Equal((1, 1), (MipHeader(bytes, 2).Width, MipHeader(bytes, 2).Height));
    }

    [Fact]
    public void ASmallerLevel_WeighsColourByAlpha()
    {
        // One opaque red pixel among three transparent black ones: the halved pixel stays red rather than darkening,
        // which premultiplied storage writes as red 64 at alpha 64.
        var rgba = new byte[] { 255, 0, 0, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        var bytes = KtexEncoder.Encode(rgba, 2, 2, KtexPixelFormat.Rgba, mipCount: 2);
        int level1 = 8 + 2 * 10 + 16;
        // Raw KTEX pixels are RGBA.
        Assert.Equal(new byte[] { 64, 0, 0, 64 }, bytes.AsSpan(level1, 4).ToArray());
    }

    [Theory]
    [InlineData(KtexPixelFormat.Dxt1, false)]
    [InlineData(KtexPixelFormat.Dxt5, true)]
    public void DxtFormats_EncodeTheirInputPixels(KtexPixelFormat format, bool withAlpha)
    {
        var source = BlackWhiteBlocks(withAlpha);
        var bytes = KtexEncoder.Encode(source, 8, 8, format);
        Assert.True(KtexDecoder.TryDecode(bytes, out var image));
        Assert.Equal(format, image!.Format);
        Assert.Equal(
            (8, 8, format == KtexPixelFormat.Dxt1 ? 16 : 32),
            (MipHeader(bytes).Width, MipHeader(bytes).Height, MipHeader(bytes).Pitch)
        );
        for (int i = 0; i < source.Length; i += 4)
        {
            Assert.InRange(image.Rgba[i + 3], source[i + 3] - 8, source[i + 3] + 8);
            if (source[i + 3] == 0)
                continue; // a fully transparent pixel's colour is not specified by DXT5
            for (int c = 0; c < 3; c++)
                Assert.InRange(image.Rgba[i + c], source[i + c] - 8, source[i + c] + 8);
        }
    }
}
