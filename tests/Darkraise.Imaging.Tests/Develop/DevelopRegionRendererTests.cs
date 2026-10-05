using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopRegionRendererTests
{
    private const int S = TileFormat.TileSize;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CompiledDevelopPlan Plan(DevelopParameters p) =>
        CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);

    private static DevelopParameters Sharpened =>
        DevelopParameters.Defaults with
        {
            Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 60 } },
        };

    private static byte[] Render(
        DevelopTestHarness h,
        DevelopSourcePyramid pyramid,
        DevelopParameters p,
        DevelopGeometry g,
        int level,
        RectI region
    )
    {
        var dst = new byte[region.Width * region.Height * 4];
        DevelopRegionRenderer.Render(
            Plan(p),
            pyramid,
            null,
            g,
            new RectD(0, 0, 1, 1),
            level,
            region,
            dst,
            region.Width * 4,
            PlanePool.Shared,
            Ct
        );
        return dst;
    }

    private static byte[] Flatten(TileSurface surface)
    {
        int w = surface.Size.Width,
            h = surface.Size.Height;
        var all = new byte[w * h * 4];
        for (int ty = 0; ty * S < h; ty++)
        for (int tx = 0; tx * S < w; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            for (int y = 0; y < S && ty * S + y < h; y++)
            for (int x = 0; x < S && tx * S + x < w; x++)
                lease
                    .Pixels.Slice((y * S + x) * 4, 4)
                    .CopyTo(all.AsSpan(((ty * S + y) * w + tx * S + x) * 4, 4));
        }
        return all;
    }

    private static ReadOnlySpan<byte> At(byte[] image, int width, int x, int y) =>
        image.AsSpan((y * width + x) * 4, 4);

    [Fact]
    public void AtIdentity_AWholeTileIsTodaysTile()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 0.7 },
            }
        );
        var expected = new byte[S * S * 4];
        using (var lease = pyramid.GetTile(0, new TileIndex(1, 0), Ct))
            for (int y = 0; y < S; y++)
                plan.ProcessRow(
                    lease.Pixels.Slice(y * S * 4, S * 4),
                    expected.AsSpan(y * S * 4, S * 4)
                );
        var actual = Render(
            h,
            pyramid,
            plan.Parameters,
            DevelopGeometry.Identity,
            0,
            new RectI(S, 0, S, S)
        );
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AtIdentity_TheSpatialStageIsTodaysTile()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Sharpened);
        var expected = new byte[S * S * 4];
        SpatialTileRenderer.RenderTile(
            plan,
            pyramid,
            null,
            0,
            new TileIndex(1, 1),
            expected,
            PlanePool.Shared,
            Ct
        );
        var actual = Render(
            h,
            pyramid,
            Sharpened,
            DevelopGeometry.Identity,
            0,
            new RectI(S, S, S, S)
        );
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AWholePixelOffset_CopiesTheShiftedSource_AndLeavesTheRestTransparent()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var source = Flatten(h.BaseSurface);
        var g = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(37, -11));
        var region = new RectI(0, 0, 300, 200);
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 0, region);
        for (int y = 0; y < region.Height; y++)
        for (int x = 0; x < region.Width; x++)
        {
            int sx = x - 37,
                sy = y + 11;
            if (sx < 0)
                Assert.Equal(new byte[4], At(actual, region.Width, x, y).ToArray());
            else
                Assert.Equal(
                    At(source, 512, sx, sy).ToArray(),
                    At(actual, region.Width, x, y).ToArray()
                );
        }
    }

    [Fact]
    public void AQuarterTurn_PermutesExactly()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 384);
        using var pyramid = h.CreateSourcePyramid();
        var source = Flatten(h.BaseSurface);
        var g = new DevelopGeometry(DevelopOrientation.Rotate90, 0, new PointD(0, 0));
        var region = new RectI(0, 0, 384, 512);
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 0, region);
        for (int y = 0; y < 512; y += 7)
        for (int x = 0; x < 384; x += 5)
            Assert.Equal(At(source, 512, y, 383 - x).ToArray(), At(actual, 384, x, y).ToArray());
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(-12.5)]
    public void AStraighten_EqualsTheEditorsResampler(double degrees)
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 384);
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, degrees, new PointD(-20, 15));
        var region = new RectI(0, 0, 400, 300);
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 0, region);

        var expected = Resampler.Resample(
            h.BaseSurface,
            TransformModel.Affine(g.ToDocument(new SizeI(512, 384))),
            ResampleFilter.Bicubic,
            region,
            h.Store,
            out var delta,
            null,
            Ct
        );
        var flattened = Flatten(expected);
        delta.ReleaseAfters();
        delta.Dispose();
        Assert.Equal(flattened, actual);
    }

    [Fact]
    public void AStraightenOfATranslucentSource_EqualsTheEditorsResampler()
    {
        using var h = DevelopTestHarness.WithPaintedSource(
            512,
            384,
            DevelopTestHarness.Texture,
            alpha: (x, y) => (byte)(((x / 16) + (y / 16)) % 2 == 0 ? 255 : 64)
        );
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, 4, new PointD(-20, 15));
        var region = new RectI(0, 0, 400, 300);
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 0, region);

        var expected = Resampler.Resample(
            h.BaseSurface,
            TransformModel.Affine(g.ToDocument(new SizeI(512, 384))),
            ResampleFilter.Bicubic,
            region,
            h.Store,
            out var delta,
            null,
            Ct
        );
        var flattened = Flatten(expected);
        delta.ReleaseAfters();
        delta.Dispose();
        Assert.Equal(flattened, actual);
    }

    [Fact]
    public void ARegionOffTheSource_IsTransparent()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, 3, new PointD(4000, 4000));
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 0, new RectI(0, 0, S, S));
        Assert.All(actual, b => Assert.Equal(0, b));
    }

    [Fact]
    public void AtALevel_TheOffsetShrinks()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, 0, new PointD(64, 32));
        var region = new RectI(0, 0, S, S);
        var actual = Render(h, pyramid, DevelopParameters.Defaults, g, 1, region);
        using var lease = pyramid.GetTile(1, new TileIndex(0, 0), Ct);
        for (int y = 16; y < S; y += 3)
        for (int x = 32; x < S; x += 3)
            Assert.Equal(
                lease.Pixels.Slice(((y - 16) * S + (x - 32)) * 4, 4).ToArray(),
                At(actual, S, x, y).ToArray()
            );
    }

    [Fact]
    public void AStraightenedSpatialRender_DoesNotDependOnTheRegionsGrid()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var g = new DevelopGeometry(DevelopOrientation.Normal, 4, new PointD(10, -6));
        var whole = Render(h, pyramid, Sharpened, g, 0, new RectI(0, 0, 400, 400));
        var part = Render(h, pyramid, Sharpened, g, 0, new RectI(133, 71, 150, 150));
        for (int y = 0; y < 150; y++)
            Assert.Equal(
                whole.AsSpan(((71 + y) * 400 + 133) * 4, 150 * 4).ToArray(),
                part.AsSpan(y * 150 * 4, 150 * 4).ToArray()
            );
    }
}
