using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public class GiEncoderPlacementTests
{
    private static RawBitmap Opaque(int width, int height)
    {
        var bgra = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            bgra[i * 4] = (byte)(i % 2 == 0 ? 255 : 0);
            bgra[i * 4 + 1] = (byte)(i % 3 == 0 ? 255 : 0);
            bgra[i * 4 + 2] = (byte)(i % 5 == 0 ? 255 : 0);
            bgra[i * 4 + 3] = 255;
        }
        return new RawBitmap(width, height, PixelFormat.Bgra32, bgra);
    }

    private static (GiImage Image, RawBitmap Decoded) RoundTrip(GiType type, int startX, int startY)
    {
        var masks = type == GiType.Uncompressed ? BitMasks.Bgra32 : BitMasks.Rgb565;
        var bytes = GiWriter.Write(GiEncoder.Encode(Opaque(6, 4), new GiEncodingOptions(type, masks, startX, startY)));
        Assert.True(GiReader.TryRead(bytes, out var gi));
        return (gi!, GiBitmapConverter.ToRawBitmap(gi!));
    }

    [Theory]
    [InlineData(GiType.Uncompressed)]
    [InlineData(GiType.Encoded565)]
    [InlineData(GiType.Encoded565WithShadow)]
    public void AnOffset_DecodesTheSamePixelsAsNoOffset(GiType type)
    {
        var (_, atOrigin) = RoundTrip(type, 0, 0);
        var (_, offset) = RoundTrip(type, 37, 11);
        Assert.Equal(atOrigin.Width, offset.Width);
        Assert.Equal(atOrigin.Height, offset.Height);
        Assert.Equal(atOrigin.Pixels, offset.Pixels);
    }

    [Theory]
    [InlineData(GiType.Uncompressed)]
    [InlineData(GiType.Encoded565)]
    [InlineData(GiType.Encoded565WithShadow)]
    public void EveryLayer_SpansTheFrameRect(GiType type)
    {
        var (gi, _) = RoundTrip(type, 37, 11);
        foreach (var layer in gi.Layers)
        {
            Assert.Equal(gi.StartX, layer.StartX);
            Assert.Equal(gi.StartY, layer.StartY);
            Assert.Equal(gi.FinishX, layer.FinishX);
            Assert.Equal(gi.FinishY, layer.FinishY);
        }
    }
}
