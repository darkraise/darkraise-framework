using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class MipChainTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void DisposeAll(IReadOnlyList<PixelBuffer> levels)
    {
        foreach (PixelBuffer level in levels)
            level.Dispose();
    }

    [Fact]
    public void A_full_chain_halves_down_to_one_pixel_and_starts_with_the_source()
    {
        using PixelBuffer source = TextureImages.Smooth(20, 6);
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(source, cancellationToken: Ct);
        try
        {
            Assert.Equal(
                [(20, 6), (10, 3), (5, 1), (2, 1), (1, 1)],
                levels.Select(level => (level.Width, level.Height)).ToArray()
            );
            Assert.Equal(5, MipChain.LevelCount(20, 6));
            Assert.Equal(TextureImages.Bytes(source), TextureImages.Bytes(levels[0]));
            Assert.NotSame(source, levels[0]);
            Assert.All(levels, level => Assert.Equal(PixelFormat.Rgba8, level.Format));
        }
        finally
        {
            DisposeAll(levels);
        }
    }

    [Fact]
    public void Max_levels_cuts_the_chain_short()
    {
        using PixelBuffer source = TextureImages.Smooth(16, 16);
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(source, new MipOptions { MaxLevels = 2 }, Ct);
        try
        {
            Assert.Equal(2, levels.Count);
            Assert.Equal(8, levels[1].Width);
        }
        finally
        {
            DisposeAll(levels);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => MipChain.Generate(source, new MipOptions { MaxLevels = 0 }, Ct));
        Assert.Throws<ArgumentOutOfRangeException>(() => MipChain.Generate(source, new MipOptions { AlphaCutoff = 2f }, Ct));
    }

    [Fact]
    public void Every_filter_keeps_a_constant_image_constant()
    {
        using PixelBuffer source = TextureImages.Solid(13, 9, 90, 160, 30, 200);
        foreach (MipFilter filter in Enum.GetValues<MipFilter>())
        {
            foreach (bool wrap in new[] { false, true })
            {
                var options = new MipOptions
                {
                    Filter = filter,
                    Wrap = wrap,
                    SrgbCorrect = true,
                };
                IReadOnlyList<PixelBuffer> levels = MipChain.Generate(source, options, Ct);
                try
                {
                    foreach (PixelBuffer level in levels)
                    {
                        (int r, int g, int b, int a) = TextureImages.At(level, level.Width - 1, level.Height - 1);
                        Assert.InRange(r, 89, 91);
                        Assert.InRange(g, 159, 161);
                        Assert.InRange(b, 29, 31);
                        Assert.Equal(200, a);
                    }
                }
                finally
                {
                    DisposeAll(levels);
                }
            }
        }
    }

    [Fact]
    public void Srgb_correct_averages_in_linear_light()
    {
        // Black and white in equal parts: 128 when the stored values are averaged, 188 when the light is.
        using PixelBuffer source = TextureImages.Make(4, 4, (x, y) => (x + y) % 2 == 0 ? White : Black);

        IReadOnlyList<PixelBuffer> stored = MipChain.Generate(source, new MipOptions(), Ct);
        IReadOnlyList<PixelBuffer> linear = MipChain.Generate(source, new MipOptions { SrgbCorrect = true }, Ct);
        try
        {
            Assert.Equal(128, TextureImages.At(stored[1], 0, 0).R);
            Assert.InRange(TextureImages.At(linear[1], 0, 0).R, 187, 188);
        }
        finally
        {
            DisposeAll(stored);
            DisposeAll(linear);
        }
    }

    private static readonly (byte, byte, byte, byte) White = (255, 255, 255, 255);
    private static readonly (byte, byte, byte, byte) Black = (0, 0, 0, 255);

    [Fact]
    public void Alpha_coverage_is_kept_down_the_chain()
    {
        // A quarter of the pixels are opaque, in thin lines the average dissolves below the cutoff.
        using PixelBuffer source = TextureImages.Make(32, 32, (x, _) => (20, 200, 20, (byte)(x % 4 == 0 ? 255 : 0)));
        IReadOnlyList<PixelBuffer> plain = MipChain.Generate(source, new MipOptions { MaxLevels = 3 }, Ct);
        IReadOnlyList<PixelBuffer> kept = MipChain.Generate(
            source,
            new MipOptions { MaxLevels = 3, PreserveAlphaCoverage = true },
            Ct
        );
        try
        {
            Assert.Equal(0.0, Coverage(plain[2]));
            Assert.InRange(Coverage(kept[2]), 0.2, 1.0);
        }
        finally
        {
            DisposeAll(plain);
            DisposeAll(kept);
        }

        static double Coverage(PixelBuffer level)
        {
            int passing = 0;
            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    if (TextureImages.At(level, x, y).A > 127)
                        passing++;
                }
            }
            return passing / (double)(level.Width * level.Height);
        }
    }

    [Fact]
    public void Normal_map_levels_stay_unit_length()
    {
        // Normals leaning hard left and right alternate; their plain average is far shorter than one.
        using PixelBuffer source = TextureImages.Make(8, 8, (x, _) => ((byte)(x % 2 == 0 ? 230 : 26), 128, 180, 255));
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(source, new MipOptions { NormalMap = true }, Ct);
        try
        {
            (int r, int g, int b, _) = TextureImages.At(levels[1], 1, 1);
            double x = (r / 127.5) - 1;
            double y = (g / 127.5) - 1;
            double z = (b / 127.5) - 1;
            Assert.InRange(Math.Sqrt((x * x) + (y * y) + (z * z)), 0.97, 1.03);
            Assert.InRange(b, 250, 255);
        }
        finally
        {
            DisposeAll(levels);
        }
    }

    [Fact]
    public void Other_formats_keep_their_format()
    {
        using PixelBuffer rgba = TextureImages.Smooth(8, 8);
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
            IReadOnlyList<PixelBuffer> levels = MipChain.Generate(source, new MipOptions { Filter = MipFilter.Kaiser }, Ct);
            try
            {
                Assert.Equal(4, levels.Count);
                Assert.All(levels, level => Assert.Equal(format, level.Format));
            }
            finally
            {
                DisposeAll(levels);
            }
        }

        using PixelBuffer planar = PixelBuffer.Allocate(8, 8, PixelFormat.YCbCr420Planar8);
        Assert.Throws<NotSupportedException>(() => MipChain.Generate(planar, null, Ct));
    }

    [Theory]
    [InlineData(255, 0.5f)]
    [InlineData(255, 0.1f)]
    [InlineData(100, 0.5f)]
    [InlineData(100, 0.2f)]
    public void An_even_alpha_stays_as_it_is_down_the_chain(byte alpha, float cutoff)
    {
        using PixelBuffer source = TextureImages.Solid(8, 8, 20, 200, 20, alpha);
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(
            source,
            new MipOptions { PreserveAlphaCoverage = true, AlphaCutoff = cutoff },
            Ct
        );
        try
        {
            Assert.All(levels, level => Assert.Equal(alpha, TextureImages.At(level, 0, 0).A));
        }
        finally
        {
            DisposeAll(levels);
        }
    }

    [Fact]
    public void Alpha_coverage_leaves_the_opaque_inside_of_a_leaf_opaque()
    {
        // A leaf of 18 columns whose edges fall inside a pixel of the third level.
        using PixelBuffer source = TextureImages.Make(32, 32, (x, _) => (20, 200, 20, (byte)(x is >= 7 and < 25 ? 255 : 0)));
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(
            source,
            new MipOptions { MaxLevels = 3, PreserveAlphaCoverage = true },
            Ct
        );
        try
        {
            Assert.InRange(TextureImages.At(levels[1], 8, 8).A, 250, 255);
            Assert.InRange(TextureImages.At(levels[2], 4, 4).A, 250, 255);
        }
        finally
        {
            DisposeAll(levels);
        }
    }

    [Theory]
    [InlineData(0.5f)]
    [InlineData(0.25f)]
    [InlineData(0.8f)]
    public void Alpha_coverage_holds_in_the_stored_bytes(float cutoff)
    {
        byte[] alpha = new byte[64 * 64];
        new Random(5).NextBytes(alpha);
        using PixelBuffer source = TextureImages.Make(64, 64, (x, y) => (20, 200, 20, alpha[(y * 64) + x]));
        IReadOnlyList<PixelBuffer> levels = MipChain.Generate(
            source,
            new MipOptions
            {
                MaxLevels = 3,
                PreserveAlphaCoverage = true,
                AlphaCutoff = cutoff,
            },
            Ct
        );
        try
        {
            double wanted = Share(levels[0], cutoff);
            Assert.All(levels, level => Assert.InRange(Share(level, cutoff), wanted, wanted + 0.05));
        }
        finally
        {
            DisposeAll(levels);
        }
    }

    private static double Share(PixelBuffer level, float cutoff)
    {
        int passing = 0;
        for (int y = 0; y < level.Height; y++)
        for (int x = 0; x < level.Width; x++)
        {
            if (TextureImages.At(level, x, y).A / 255f > cutoff)
                passing++;
        }
        return passing / (double)(level.Width * level.Height);
    }
}
