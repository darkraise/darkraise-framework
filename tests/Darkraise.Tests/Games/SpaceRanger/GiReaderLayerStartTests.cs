using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger;

public class GiReaderLayerStartTests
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

    private static GiImage EncodeAndRead(GiType type, int startX, int startY)
    {
        var masks = type == GiType.Uncompressed ? BitMasks.Bgra32 : BitMasks.Rgb565;
        var bytes = GiWriter.Write(GiEncoder.Encode(Opaque(6, 4), new GiEncodingOptions(type, masks, startX, startY)));
        Assert.True(GiReader.TryRead(bytes, out var gi));
        return gi!;
    }

    [Theory]
    [InlineData(GiType.Uncompressed)]
    [InlineData(GiType.Encoded565)]
    [InlineData(GiType.Encoded565WithShadow)]
    public void ANegativeLayerStart_IsKept(GiType type)
    {
        var gi = EncodeAndRead(type, -7, -3);
        foreach (var layer in gi.Layers)
        {
            Assert.Equal(-7, layer.StartX);
            Assert.Equal(-3, layer.StartY);
        }

        var atOrigin = GiBitmapConverter.ToRawBitmap(EncodeAndRead(type, 0, 0));
        var offset = GiBitmapConverter.ToRawBitmap(gi);
        Assert.Equal(atOrigin.Width, offset.Width);
        Assert.Equal(atOrigin.Height, offset.Height);
        Assert.Equal(atOrigin.Pixels, offset.Pixels);
    }

    [Theory]
    [InlineData(0x40000000)]
    [InlineData(unchecked((int)0xCDCDCDCD))]
    public void AnImplausibleLayerStart_StillReadsAsZero(int value)
    {
        var gi = EncodeAndRead(GiType.Uncompressed, 0, 0);
        var corrupted = gi with { Layers = gi.Layers.Select(l => l with { StartX = value, StartY = value }).ToArray() };

        Assert.True(GiReader.TryRead(GiWriter.Write(corrupted), out var back));
        foreach (var layer in back!.Layers)
        {
            Assert.Equal(0, layer.StartX);
            Assert.Equal(0, layer.StartY);
        }
    }
}
