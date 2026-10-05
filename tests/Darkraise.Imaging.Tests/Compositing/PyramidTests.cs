using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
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
        var content = TileSurface.CreateUniform(
            new SizeI(2048, 2048),
            TileFormat.Bgra8,
            0x64646464ul,
            store
        );
        var root = GroupLayer
            .NewRoot(new SizeI(2048, 2048))
            .WithChildren(ImmutableArray.Create<LayerNode>(Raster(content)));
        var rev = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        var comp = new Compositor(new LayerTreeCompositeProvider(), store);
        using var lease = comp.CompositeTile(
            rev,
            comp.TakeStamp(),
            1,
            new TileIndex(0, 0),
            TestContext.Current.CancellationToken
        );
        Assert.Equal(0x64, lease.Pixels[0]); // uniform downsample of a uniform surface
    }
}
