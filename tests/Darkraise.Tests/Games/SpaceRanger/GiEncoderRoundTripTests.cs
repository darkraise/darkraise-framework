using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public class GiEncoderRoundTripTests
{
    private const int Width = 6;
    private const int Height = 4;

    // 0/255 channels survive 565 quantisation exactly. Pixel (5, 1) ends row 1 with a clear pixel and row 2
    // is fully clear, so a trailing skip and a skipped row both sit between written rows.
    private static byte[] Source()
    {
        var bgra = new byte[Width * Height * 4];
        for (int i = 0; i < Width * Height; i++)
        {
            int x = i % Width;
            int y = i / Width;
            if (y == 2 || (x == 5 && y == 1))
                continue;
            bgra[i * 4] = (byte)(i % 2 == 0 ? 255 : 0);
            bgra[i * 4 + 1] = (byte)(i % 3 == 0 ? 255 : 0);
            bgra[i * 4 + 2] = (byte)(i % 5 == 0 ? 255 : 0);
            bgra[i * 4 + 3] = 255;
        }
        return bgra;
    }

    private static RawBitmap RoundTrip(byte[] bgra, GiType type)
    {
        var raw = new RawBitmap(Width, Height, PixelFormat.Bgra32, bgra);
        var bytes = GiWriter.Write(GiEncoder.Encode(raw, new GiEncodingOptions(type, BitMasks.Rgb565)));
        Assert.True(GiReader.TryRead(bytes, out var gi));
        return GiBitmapConverter.ToRawBitmap(gi!);
    }

    [Theory]
    [InlineData(GiType.Encoded565)]
    [InlineData(GiType.Encoded565WithShadow)]
    public void EveryRow_DecodesAsEncoded(GiType type)
    {
        var source = Source();
        var decoded = RoundTrip(source, type);
        Assert.Equal(Width, decoded.Width);
        Assert.Equal(Height, decoded.Height);
        Assert.Equal(source, decoded.Pixels);
    }

    /// <summary>
    /// What a Type 2 file decodes to must encode back to the same pixels, or saving an image rewrites pixels
    /// nobody touched. Every channel value at every alpha the format stores (multiples of 4 below 256), plus
    /// opaque and clear rows: decoded once, then saved and decoded again.
    /// </summary>
    [Fact]
    public void ShadowType_ADecodedImage_SavesBackToTheSamePixels()
    {
        const int width = 256;
        const int height = 65;
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            byte alpha =
                y == 0 ? (byte)255
                : y == 64 ? (byte)0
                : (byte)(y * 4);
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                bgra[i] = (byte)x;
                bgra[i + 1] = (byte)(255 - x);
                bgra[i + 2] = (byte)(x * 7);
                bgra[i + 3] = alpha;
            }
        }

        RawBitmap Cycle(byte[] pixels)
        {
            var raw = new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
            var bytes = GiWriter.Write(
                GiEncoder.Encode(raw, new GiEncodingOptions(GiType.Encoded565WithShadow, BitMasks.Rgb565))
            );
            Assert.True(GiReader.TryRead(bytes, out var gi));
            return GiBitmapConverter.ToRawBitmap(gi!);
        }

        var opened = Cycle(bgra).Pixels;
        var saved = Cycle(opened).Pixels;
        int first = Enumerable
            .Range(0, width * height)
            .FirstOrDefault(p => !opened.AsSpan(p * 4, 4).SequenceEqual(saved.AsSpan(p * 4, 4)), -1);
        Assert.True(
            first < 0,
            first < 0
                ? ""
                : $"pixel ({first % width}, {first / width}) opened as {string.Join(",", opened.AsSpan(first * 4, 4).ToArray())} "
                    + $"and saved as {string.Join(",", saved.AsSpan(first * 4, 4).ToArray())}"
        );
    }

    [Fact]
    public void ShadowType_KeepsAPartialAlphaPixelOnALaterRow()
    {
        var source = Source();
        int partial = (3 * Width + 2) * 4;
        source[partial] = source[partial + 1] = source[partial + 2] = 255;
        source[partial + 3] = 128;
        var decoded = RoundTrip(source, GiType.Encoded565WithShadow);
        Assert.Equal(128, decoded.Pixels[partial + 3]);
        int opaque = 3 * Width * 4;
        Assert.Equal(source.AsSpan(opaque, 4).ToArray(), decoded.Pixels.AsSpan(opaque, 4).ToArray());
    }
}
