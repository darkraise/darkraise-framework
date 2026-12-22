using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class NormalMapsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_flat_height_map_gives_normals_straight_up()
    {
        using PixelBuffer height = TextureImages.Gray(6, 6, (_, _) => 90);
        using PixelBuffer normals = NormalMaps.FromHeight(height, 4f, cancellationToken: Ct);

        Assert.Equal(PixelFormat.Rgba8, normals.Format);
        Assert.Equal((128, 128, 255, 255), TextureImages.At(normals, 2, 3));
    }

    [Fact]
    public void A_slope_leans_the_normal_away_from_the_rise()
    {
        // Height rises to the right: the normal leans left, so red drops below the middle.
        using PixelBuffer rightward = TextureImages.Gray(8, 8, (x, _) => (byte)(x * 30));
        using PixelBuffer leanLeft = NormalMaps.FromHeight(rightward, 1f, wrap: false, cancellationToken: Ct);
        (int r, int g, int b, _) = TextureImages.At(leanLeft, 4, 4);
        Assert.True(r < 100, $"red is {r}");
        Assert.Equal(128, g);
        Assert.True(b > 128);

        // Height rises down the image: OpenGL's green (up) grows, DirectX's (down) shrinks, by the same amount.
        using PixelBuffer downward = TextureImages.Gray(8, 8, (_, y) => (byte)(y * 30));
        using PixelBuffer openGl = NormalMaps.FromHeight(downward, 1f, wrap: false, NormalMapConvention.OpenGL, Ct);
        using PixelBuffer directX = NormalMaps.FromHeight(downward, 1f, wrap: false, NormalMapConvention.DirectX, Ct);
        int up = TextureImages.At(openGl, 4, 4).G;
        int down = TextureImages.At(directX, 4, 4).G;
        Assert.True(up > 150, $"OpenGL green is {up}");
        Assert.InRange(up + down, 255, 256);

        // A stronger slope leans further; a wrapped edge sees the drop from the last column to the first.
        using PixelBuffer strong = NormalMaps.FromHeight(rightward, 4f, wrap: false, cancellationToken: Ct);
        Assert.True(TextureImages.At(strong, 4, 4).R < r);
        using PixelBuffer wrapped = NormalMaps.FromHeight(rightward, 1f, wrap: true, cancellationToken: Ct);
        Assert.True(TextureImages.At(wrapped, 0, 4).R > 128);
    }

    [Fact]
    public void Renormalize_gives_unit_vectors_and_keeps_alpha()
    {
        using PixelBuffer source = TextureImages.Make(
            2,
            1,
            (x, _) => x == 0 ? ((byte)160, 128, 160, 77) : ((byte)128, 128, 128, 255)
        );
        using PixelBuffer result = NormalMaps.Renormalize(source, Ct);

        (int r, int g, int b, int a) = TextureImages.At(result, 0, 0);
        double x = (r / 127.5) - 1;
        double z = (b / 127.5) - 1;
        Assert.InRange(Math.Sqrt((x * x) + (z * z)), 0.98, 1.02);
        Assert.Equal(r, b);
        Assert.InRange(g, 127, 130);
        Assert.Equal(77, a);
        // A vector too short to have a direction becomes straight up.
        using PixelBuffer zero = PixelBuffer.Allocate(1, 1, PixelFormat.RgbaFloat);
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(zero.GetRow(0, 0)).Fill(0.5f);
        using PixelBuffer up = NormalMaps.Renormalize(zero, Ct);
        Assert.Equal(1f, System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(up.GetRow(0, 0))[2]);
    }

    [Fact]
    public void Flip_green_inverts_green_only_and_undoes_itself()
    {
        using PixelBuffer source = TextureImages.Make(
            3,
            2,
            (x, y) => ((byte)(x * 80), (byte)(40 + (y * 100)), 200, (byte)(90 + x))
        );
        using PixelBuffer flipped = NormalMaps.FlipGreen(source, Ct);
        using PixelBuffer back = NormalMaps.FlipGreen(flipped, Ct);

        Assert.Equal((80, 255 - 140, 200, 91), TextureImages.At(flipped, 1, 1));
        Assert.Equal(TextureImages.Bytes(source), TextureImages.Bytes(back));
    }

    [Fact]
    public void Reconstruct_z_fills_blue_from_red_and_green()
    {
        // What a BC5 normal map decodes to: red and green, blue 0.
        using PixelBuffer rgba = TextureImages.Make(2, 1, (x, _) => ((byte)(x == 0 ? 128 : 204), 128, 0, 255));
        using PixelBuffer twoChannel = TextureImages.Convert(rgba, PixelFormat.Rgb8);
        using PixelBuffer full = NormalMaps.ReconstructZ(twoChannel, Ct);

        Assert.Equal(PixelFormat.Rgb8, full.Format);
        ReadOnlySpan<byte> row = full.GetRow(0, 0);
        Assert.InRange(row[2], 254, 255);
        // x = 0.6 gives z = 0.8, stored as 0.9 x 255.
        Assert.InRange(row[5], 229, 230);
        Assert.Equal(204, row[3]);
    }

    [Fact]
    public void Blending_a_flat_detail_map_keeps_the_base()
    {
        using PixelBuffer height = TextureImages.Gray(8, 8, (x, y) => (byte)((x * 20) + (y * 9)));
        using PixelBuffer baseMap = NormalMaps.FromHeight(height, 1f, cancellationToken: Ct);
        using PixelBuffer flat = TextureImages.Solid(2, 2, 128, 128, 255);
        using PixelBuffer blended = NormalMaps.Blend(baseMap, flat, Ct);
        Assert.True(TextureImages.MaxDifference(baseMap, blended) <= 2);

        // A detail map that leans right adds its lean to a flat base.
        using PixelBuffer lean = TextureImages.Solid(2, 2, 200, 128, 220);
        using PixelBuffer flatBase = TextureImages.Solid(4, 4, 128, 128, 255);
        using PixelBuffer leaning = NormalMaps.Blend(flatBase, lean, Ct);
        Assert.True(TextureImages.At(leaning, 3, 3).R > 180);
    }
}
