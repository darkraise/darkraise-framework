using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class TilingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Offset_wraps_and_the_opposite_offset_restores()
    {
        using PixelBuffer source = TextureImages.Make(5, 4, (x, y) => ((byte)x, (byte)y, (byte)(x * y), 255));

        using PixelBuffer shifted = Tiling.Offset(source, 2, -1);
        Assert.Equal((0, 1, 0, 255), TextureImages.At(shifted, 2, 0));
        Assert.Equal((4, 0, 0, 255), TextureImages.At(shifted, 1, 3));

        using PixelBuffer back = Tiling.Offset(shifted, -2, 1);
        Assert.Equal(TextureImages.Bytes(source), TextureImages.Bytes(back));

        // A whole turn, or several, is no shift at all.
        using PixelBuffer turn = Tiling.Offset(source, 15, -8);
        Assert.Equal(TextureImages.Bytes(source), TextureImages.Bytes(turn));
    }

    [Fact]
    public void Offset_moves_any_interleaved_format_as_stored()
    {
        using PixelBuffer rgba = TextureImages.Smooth(6, 3);
        using PixelBuffer deep = TextureImages.Convert(rgba, PixelFormat.Rgba16);
        using PixelBuffer shifted = Tiling.Offset(deep, 2, 1);
        using PixelBuffer back = Tiling.Offset(shifted, 4, 2);
        Assert.NotEqual(TextureImages.Bytes(deep), TextureImages.Bytes(shifted));
        Assert.Equal(TextureImages.Bytes(deep), TextureImages.Bytes(back));

        using PixelBuffer planar = PixelBuffer.Allocate(4, 4, PixelFormat.YCbCr444Planar8);
        Assert.Throws<NotSupportedException>(() => Tiling.Offset(planar, 1, 1));
    }

    [Fact]
    public void Make_seamless_matches_opposite_edges_and_leaves_the_middle()
    {
        using PixelBuffer source = TextureImages.Make(32, 24, (x, y) => ((byte)(x * 8), (byte)(y * 10), 90, 255));

        using PixelBuffer seamless = Tiling.MakeSeamless(source, 6, Ct);

        for (int y = 0; y < 24; y++)
            Assert.Equal(TextureImages.At(seamless, 0, y), TextureImages.At(seamless, 31, y));
        for (int x = 0; x < 32; x++)
            Assert.Equal(TextureImages.At(seamless, x, 0), TextureImages.At(seamless, x, 23));
        Assert.Equal(TextureImages.At(source, 16, 12), TextureImages.At(seamless, 16, 12));
        Assert.Equal(TextureImages.At(source, 6, 6), TextureImages.At(seamless, 6, 6));
        Assert.NotEqual(TextureImages.At(source, 0, 12), TextureImages.At(seamless, 0, 12));
        Assert.Throws<ArgumentOutOfRangeException>(() => Tiling.MakeSeamless(source, 0, Ct));
    }
}
