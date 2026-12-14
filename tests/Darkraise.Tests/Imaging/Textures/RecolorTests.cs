using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class RecolorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Tint_multiplies_in_linear_light_and_keeps_alpha()
    {
        using PixelBuffer source = TextureImages.Make(
            2,
            1,
            (x, _) => x == 0 ? ((byte)255, 255, 255, 90) : ((byte)188, 188, 188, 255)
        );
        var dye = new ColorRgba(200, 100, 50, 255);

        using PixelBuffer full = Recolor.Tint(source, dye, cancellationToken: Ct);
        // White takes the dye itself.
        (int r, int g, int b, int a) = TextureImages.At(full, 0, 0);
        Assert.InRange(r, 199, 201);
        Assert.InRange(g, 99, 101);
        Assert.InRange(b, 49, 51);
        Assert.Equal(90, a);
        // A gray of half the light (188 stored) halves the light of the dye: red 200 stores as about 145.
        Assert.InRange(TextureImages.At(full, 1, 0).R, 143, 147);

        using PixelBuffer none = Recolor.Tint(source, dye, 0f, Ct);
        Assert.True(TextureImages.MaxDifference(source, none) <= 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => Recolor.Tint(source, dye, 1.5f, Ct));
    }

    [Fact]
    public void Hue_shift_rotates_hues_and_scales_saturation_and_value()
    {
        using PixelBuffer source = TextureImages.Solid(2, 2, 200, 40, 40, 120);

        using PixelBuffer green = Recolor.HueShift(source, 120f, cancellationToken: Ct);
        Assert.Equal((40, 200, 40, 120), TextureImages.At(green, 0, 0));

        using PixelBuffer turn = Recolor.HueShift(source, 360f, cancellationToken: Ct);
        Assert.True(TextureImages.MaxDifference(source, turn) <= 1);

        using PixelBuffer gray = Recolor.HueShift(source, 0f, saturationScale: 0f, cancellationToken: Ct);
        Assert.Equal((200, 200, 200, 120), TextureImages.At(gray, 1, 1));

        using PixelBuffer dark = Recolor.HueShift(source, 0f, valueScale: 0.5f, cancellationToken: Ct);
        Assert.Equal((100, 20, 20, 120), TextureImages.At(dark, 1, 1));
        Assert.Throws<ArgumentException>(() => Recolor.HueShift(source, float.NaN, cancellationToken: Ct));
    }

    [Fact]
    public void Replace_hue_moves_only_the_hues_in_reach()
    {
        // Red, blue, and a gray that has no hue to move.
        using PixelBuffer source = TextureImages.Make(
            3,
            1,
            (x, _) =>
                x switch
                {
                    0 => (220, 30, 30, 200),
                    1 => (30, 30, 220, 255),
                    _ => (128, 128, 128, 255),
                }
        );

        using PixelBuffer result = Recolor.ReplaceHue(source, 0f, 40f, 120f, Ct);

        Assert.Equal((30, 220, 30, 200), TextureImages.At(result, 0, 0));
        Assert.Equal((30, 30, 220, 255), TextureImages.At(result, 1, 0));
        Assert.Equal((128, 128, 128, 255), TextureImages.At(result, 2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Recolor.ReplaceHue(source, 0f, 0f, 120f, Ct));
    }

    [Fact]
    public void Colorize_by_mask_dyes_the_masked_part_and_keeps_the_shading()
    {
        using PixelBuffer shaded = TextureImages.Make(
            4,
            1,
            (x, _) => ((byte)(60 + (x * 40)), (byte)(60 + (x * 40)), (byte)(60 + (x * 40)), (byte)(100 + x))
        );
        using PixelBuffer mask = TextureImages.Gray(4, 1, (x, _) => x < 2 ? (byte)255 : (byte)0);
        var red = new ColorRgba(255, 0, 0, 255);

        using PixelBuffer dyed = Recolor.ColorizeByMask(shaded, mask, red, Ct);

        // Masked: the red hue at the pixel's own lightness, brighter where the base is brighter.
        (int r0, int g0, int b0, int a0) = TextureImages.At(dyed, 0, 0);
        (int r1, _, _, _) = TextureImages.At(dyed, 1, 0);
        Assert.True(r0 > g0 && g0 == b0, $"{r0},{g0},{b0}");
        Assert.True(r1 > r0, $"{r1} against {r0}");
        Assert.Equal(100, a0);
        // Unmasked: untouched.
        Assert.Equal(TextureImages.At(shaded, 2, 0), TextureImages.At(dyed, 2, 0));
        Assert.Equal(TextureImages.At(shaded, 3, 0), TextureImages.At(dyed, 3, 0));

        // The colour's alpha scales the mask: at 0 nothing changes.
        using PixelBuffer untouched = Recolor.ColorizeByMask(shaded, mask, new ColorRgba(255, 0, 0, 0), Ct);
        Assert.Equal(TextureImages.Bytes(shaded), TextureImages.Bytes(untouched));
    }

    [Fact]
    public void Other_formats_come_back_in_their_own_format()
    {
        using PixelBuffer rgba = TextureImages.Smooth(6, 4);
        using PixelBuffer mask = TextureImages.Gray(3, 2, (_, _) => 255);
        var colour = new ColorRgba(40, 90, 200, 255);
        PixelFormat[] formats =
        [
            PixelFormat.Bgra8,
            PixelFormat.Rgb8,
            PixelFormat.Gray8,
            PixelFormat.Rgba16,
            PixelFormat.RgbaFloat,
        ];
        foreach (PixelFormat format in formats)
        {
            using PixelBuffer source = TextureImages.Convert(rgba, format);
            using PixelBuffer tinted = Recolor.Tint(source, colour, 0.5f, Ct);
            using PixelBuffer shifted = Recolor.HueShift(source, 45f, 1.1f, 0.9f, Ct);
            using PixelBuffer replaced = Recolor.ReplaceHue(source, 30f, 60f, 200f, Ct);
            using PixelBuffer dyed = Recolor.ColorizeByMask(source, mask, colour, Ct);

            foreach (PixelBuffer result in new[] { tinted, shifted, replaced, dyed })
                Assert.Equal((6, 4, format), (result.Width, result.Height, result.Format));
        }

        // A Bgra8 image is recoloured as the colours it shows, not as its bytes.
        using PixelBuffer bgra = TextureImages.Convert(rgba, PixelFormat.Bgra8);
        using PixelBuffer viaBgra = Recolor.HueShift(bgra, 90f, cancellationToken: Ct);
        using PixelBuffer viaRgba = Recolor.HueShift(rgba, 90f, cancellationToken: Ct);
        using PixelBuffer compared = TextureImages.Convert(viaBgra, PixelFormat.Rgba8);
        Assert.Equal(TextureImages.Bytes(viaRgba), TextureImages.Bytes(compared));
    }
}
