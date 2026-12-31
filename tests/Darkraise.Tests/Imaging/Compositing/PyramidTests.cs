using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class PyramidTests
{
    private static RasterLayer Raster(TileSurface surface) =>
        new(
            new LayerCommon(
                new LayerId(1),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            surface,
            new PointI(0, 0)
        );

    [Theory]
    [InlineData(1.0, 0)]
    [InlineData(0.5, 1)]
    [InlineData(0.25, 2)]
    [InlineData(0.1, 3)]
    [InlineData(0.01, 6)]
    [InlineData(0.001, 7)] // clamped to MaxLevel
    public void SelectLevel_MatchesLog2Rule(double scale, int expected) =>
        Assert.Equal(expected, PyramidLevels.SelectLevel(scale));

    [Fact]
    public void Downsample2x2_UniformTile_StaysUniform()
    {
        var src = new byte[TileFormat.Bgra8.BytesPerTile];
        src.AsSpan().Fill(0x64); // 100
        var dst = new byte[TileFormat.Bgra8.BytesPerTile];
        PyramidMath.Downsample2x2(src, dst, 0, 0, TileFormat.Bgra8);
        // top-left 128×128 quadrant is all 100; other quadrants untouched (0)
        Assert.Equal(0x64, dst[0]);
        Assert.Equal(0x64, dst[(127 * 256 + 127) * 4]);
    }

    [Fact]
    public void Downsample2x2_AveragesFourSamples_WithRounding()
    {
        var src = new byte[TileFormat.Bgra8.BytesPerTile];
        // rows alternate 0 / 200 → each 2×2 box averages (0+200+0+200+2)/4 = 100
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
            src[(y * 256 + x) * 4] = (byte)(y % 2 == 0 ? 0 : 200);
        var dst = new byte[TileFormat.Bgra8.BytesPerTile];
        PyramidMath.Downsample2x2(src, dst, 0, 0, TileFormat.Bgra8);
        Assert.Equal(100, dst[0]);
    }

    [Fact]
    public void CompositeTile_LevelOne_DerivesFromLevelZero()
    {
        var store = TileStore.CreateForTests(1L * 1024 * 1024 * 1024);
        var content = TileSurface.CreateUniform(new SizeI(2048, 2048), TileFormat.Bgra8, 0x64646464ul, store);
        var root = GroupLayer.NewRoot(new SizeI(2048, 2048)).WithChildren(ImmutableArray.Create<LayerNode>(Raster(content)));
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        var comp = new Compositor(new LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text), store);
        using var lease = comp.CompositeTile(
            rev,
            comp.TakeStamp(),
            1,
            new TileIndex(0, 0),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0x64, lease.Pixels[0]); // uniform downsample of a uniform surface
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Downsample2x2_ATransparentNeighbour_ThinsAPixelAndKeepsItsColour(bool wide)
    {
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        var src = new byte[format.BytesPerTile];
        int pixel = format.BytesPerPixel;
        for (int i = 0; i < 256 * 256; i += 2) // every second column is opaque red
            src.AsSpan((i * pixel) + (pixel / 2), pixel / 2).Fill(255);
        var dst = new byte[format.BytesPerTile];

        PyramidMath.Downsample2x2(src, dst, 0, 0, format);

        int[] first = wide ? [.. MemoryMarshal.Cast<byte, ushort>(dst)[..4]] : [.. dst[..4]];
        Assert.Equal(wide ? [0, 0, 65535, 32768] : [0, 0, 255, 128], first);
    }

    // The scalar path and both vector paths, against the definition in exact integers.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Downsample2x2_WeighsColourByAlpha_AtEveryWidth(bool wide)
    {
        var format = wide ? TileFormat.Bgra16 : TileFormat.Bgra8;
        int max = wide ? 65535 : 255;
        var random = new Random(8);
        var values = new int[256 * 256 * 4];
        for (int i = 0; i < 256 * 256; i++)
        {
            for (int c = 0; c < 3; c++)
                values[(i * 4) + c] = random.Next(max + 1);
            // Runs of one alpha, which take the fast path, between mixed ones.
            values[(i * 4) + 3] = (i % 256 / 32 % 5) switch
            {
                0 => max,
                1 => 0,
                2 => random.Next(max + 1),
                3 => max / 3,
                _ => random.Next(3) == 0 ? 0 : max,
            };
        }
        var src = new byte[format.BytesPerTile];
        for (int i = 0; i < values.Length; i++)
            if (wide)
                MemoryMarshal.Cast<byte, ushort>(src.AsSpan())[i] = (ushort)values[i];
            else
                src[i] = (byte)values[i];

        foreach (var width in Enum.GetValues<SimdWidth>())
        {
            if (width > SimdSupport.Detected)
                continue;
            var dst = new byte[format.BytesPerTile];
            PyramidMath.Downsample2x2(src, dst, 1, 1, format, width);
            for (int y = 0; y < 128; y++)
            for (int x = 0; x < 128; x++)
            for (int c = 0; c < 4; c++)
            {
                int[] box =
                [
                    ((2 * y * 256) + (2 * x)) * 4,
                    ((2 * y * 256) + (2 * x) + 1) * 4,
                    ((((2 * y) + 1) * 256) + (2 * x)) * 4,
                    ((((2 * y) + 1) * 256) + (2 * x) + 1) * 4,
                ];
                long alpha = box.Sum(p => (long)values[p + 3]);
                long expected =
                    c == 3 || alpha == 0
                        ? (box.Sum(p => (long)values[p + c]) + 2) / 4
                        : (box.Sum(p => (long)values[p + c] * values[p + 3]) + (alpha / 2)) / alpha;
                int at = ((((128 + y) * 256) + 128 + x) * 4) + c;
                int actual = wide ? MemoryMarshal.Cast<byte, ushort>(dst)[at] : dst[at];
                if (expected != actual)
                    Assert.Fail($"{width}: ({x}, {y}) channel {c} is {actual}, not {expected}");
            }
        }
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Downsample2x2_OpaqueWidePixels_CostFarLessThanMixedOnes()
    {
        var mixed = new byte[TileFormat.Bgra16.BytesPerTile];
        new Random(9).NextBytes(mixed);
        var opaque = (byte[])mixed.Clone();
        for (int i = 0; i < 256 * 256; i++)
            opaque.AsSpan((i * 8) + 6, 2).Fill(255);
        var dst = new byte[TileFormat.Bgra16.BytesPerTile];

        double Best(byte[] src) =>
            Enumerable
                .Range(0, 400)
                .Min(_ =>
                {
                    long start = Stopwatch.GetTimestamp();
                    PyramidMath.Downsample2x2(src, dst, 0, 0, TileFormat.Bgra16);
                    return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                });

        double weighted = Best(mixed),
            plain = Best(opaque);
        Assert.True(plain * 2 < weighted, $"opaque {plain} ms, mixed {weighted} ms");
    }
}
