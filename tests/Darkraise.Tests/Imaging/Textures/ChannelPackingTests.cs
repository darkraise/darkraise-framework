using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class ChannelPackingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Occlusion_roughness_metallic_fill_red_green_blue()
    {
        using PixelBuffer occlusion = TextureImages.Gray(4, 4, (_, _) => 200);
        using PixelBuffer roughness = TextureImages.Gray(4, 4, (x, _) => (byte)(x * 60));
        using PixelBuffer metallic = TextureImages.Gray(4, 4, (_, y) => (byte)(y * 80));

        using PixelBuffer orm = ChannelPacking.PackOcclusionRoughnessMetallic(occlusion, roughness, metallic, Ct);
        Assert.Equal(PixelFormat.Rgba8, orm.Format);
        Assert.Equal((200, 120, 240, 255), TextureImages.At(orm, 2, 3));

        // Missing maps take their neutral values: occlusion 1, roughness 1, metallic 0.
        using PixelBuffer roughOnly = ChannelPacking.PackOcclusionRoughnessMetallic(null, roughness, null, Ct);
        Assert.Equal((255, 60, 0, 255), TextureImages.At(roughOnly, 1, 0));
        Assert.Throws<ArgumentException>(() => ChannelPacking.PackOcclusionRoughnessMetallic(null, null, null, Ct));
    }

    [Fact]
    public void Unity_variants_store_smoothness_in_alpha()
    {
        using PixelBuffer metallic = TextureImages.Gray(2, 2, (_, _) => 255);
        using PixelBuffer roughness = TextureImages.Gray(2, 2, (_, _) => 51);
        using PixelBuffer occlusion = TextureImages.Gray(2, 2, (_, _) => 180);

        using PixelBuffer standard = ChannelPacking.PackUnityMetallicSmoothness(metallic, roughness, Ct);
        Assert.Equal((255, 255, 255, 204), TextureImages.At(standard, 0, 0));

        using PixelBuffer mask = ChannelPacking.PackUnityMaskMap(metallic, occlusion, null, roughness, Ct);
        Assert.Equal((255, 180, 255, 204), TextureImages.At(mask, 1, 1));
    }

    [Fact]
    public void Selectors_pick_the_channel_and_defaults_fill_the_gaps()
    {
        using PixelBuffer colour = TextureImages.Solid(3, 3, 10, 20, 30, 40);
        var options = new ChannelPackOptions
        {
            Red = new PackedChannel(TextureChannel.Blue),
            Green = new PackedChannel(TextureChannel.Alpha, Invert: true),
            Blue = new PackedChannel(TextureChannel.Red, 0.5f),
            Alpha = new PackedChannel(TextureChannel.Green),
        };

        using PixelBuffer packed = ChannelPacking.Pack(colour, colour, null, colour, options, Ct);

        Assert.Equal((30, 215, 128, 20), TextureImages.At(packed, 1, 1));
    }

    [Fact]
    public void A_smaller_map_is_stretched_to_the_largest()
    {
        using PixelBuffer large = TextureImages.Gray(8, 8, (_, _) => 100);
        using PixelBuffer small = TextureImages.Gray(2, 2, (_, _) => 60);

        using PixelBuffer packed = ChannelPacking.Pack(large, small, null, null, cancellationToken: Ct);

        Assert.Equal((8, 8), (packed.Width, packed.Height));
        Assert.Equal((100, 60, 0, 255), TextureImages.At(packed, 7, 7));
    }

    [Fact]
    public void Unpack_takes_one_channel_out_as_gray()
    {
        using PixelBuffer colour = TextureImages.Make(2, 2, (x, y) => ((byte)(x * 100), (byte)(y * 100), 7, (byte)(50 + x)));

        using PixelBuffer green = ChannelPacking.Unpack(colour, TextureChannel.Green, Ct);
        using PixelBuffer alpha = ChannelPacking.Unpack(colour, TextureChannel.Alpha, Ct);
        using PixelBuffer luminance = ChannelPacking.Unpack(colour, TextureChannel.Luminance, Ct);

        Assert.Equal(PixelFormat.Gray8, green.Format);
        Assert.Equal(new byte[] { 0, 0, 100, 100 }, TextureImages.Bytes(green));
        Assert.Equal(new byte[] { 50, 51, 50, 51 }, TextureImages.Bytes(alpha));
        // 0.2126 x 100 + 0.7152 x 100 + 0.0722 x 7.
        Assert.InRange(TextureImages.Bytes(luminance)[3], 93, 94);
        Assert.Throws<ArgumentOutOfRangeException>(() => ChannelPacking.Unpack(colour, (TextureChannel)9, Ct));
    }

    [Fact]
    public void A_stretched_map_keeps_the_colour_of_transparent_pixels()
    {
        using PixelBuffer metallic = TextureImages.Solid(4, 4, 200, 0, 0, 0);
        using PixelBuffer roughness = TextureImages.Gray(8, 8, (_, _) => 55);

        using PixelBuffer packed = ChannelPacking.PackUnityMetallicSmoothness(metallic, roughness, Ct);

        Assert.Equal((200, 200, 200, 200), TextureImages.At(packed, 0, 0));
        Assert.Equal((200, 200, 200, 200), TextureImages.At(packed, 7, 7));
    }

    [Fact]
    public void A_stretched_channel_does_not_depend_on_the_alpha()
    {
        using PixelBuffer opaque = TextureImages.Make(4, 4, (x, y) => ((byte)(x * 60), (byte)(y * 60), 9, 255));
        using PixelBuffer varied = TextureImages.Make(4, 4, (x, y) => ((byte)(x * 60), (byte)(y * 60), 9, (byte)(x * y * 28)));
        using PixelBuffer size = TextureImages.Gray(9, 9, (_, _) => 0);

        using PixelBuffer expected = ChannelPacking.Pack(opaque, size, null, null, cancellationToken: Ct);
        using PixelBuffer actual = ChannelPacking.Pack(varied, size, null, null, cancellationToken: Ct);

        Assert.Equal(TextureImages.Bytes(expected), TextureImages.Bytes(actual));
    }
}
