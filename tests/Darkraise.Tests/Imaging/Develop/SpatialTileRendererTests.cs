using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class SpatialTileRendererTests
{
    private const int S = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters Control(string name)
    {
        var d = DevelopParameters.Defaults;
        return name switch
        {
            "luminance" => d with
            {
                Detail = new DetailSettings { NoiseReduction = new NoiseReductionSettings { Luminance = 60 } },
            },
            "color" => d with { Detail = new DetailSettings { NoiseReduction = new NoiseReductionSettings { Color = 60 } } },
            "sharpen" => d with
            {
                Detail = new DetailSettings
                {
                    Sharpening = new SharpeningSettings
                    {
                        Amount = 120,
                        Radius = 1.5,
                        Masking = 20,
                    },
                },
            },
            "clarity" => d with { Presence = new PresenceSettings { Clarity = 60 } },
            "dehaze" => d with { Presence = new PresenceSettings { Dehaze = 50 } },
            "negative" => d with
            {
                Presence = new PresenceSettings { Clarity = -40, Dehaze = -30 },
            },
            "all" => d with
            {
                Tone = new ToneSettings { ExposureEv = 0.3, Contrast = 20 },
                Presence = new PresenceSettings { Clarity = 40, Dehaze = 30 },
                Detail = new DetailSettings
                {
                    Sharpening = new SharpeningSettings { Amount = 80, Masking = 10 },
                    NoiseReduction = new NoiseReductionSettings { Luminance = 40, Color = 30 },
                },
            },
            "texture" => d with { Presence = new PresenceSettings { Texture = 70 } },
            "texture-negative" => d with { Presence = new PresenceSettings { Texture = -70 } },
            "luminance-detail" => d with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Luminance = 60, LuminanceDetail = 10 },
                },
            },
            "luminance-contrast" => d with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Luminance = 60, LuminanceContrast = 80 },
                },
            },
            "color-detail" => d with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Color = 60, ColorDetail = 90 },
                },
            },
            "color-smoothness" => d with
            {
                Detail = new DetailSettings
                {
                    NoiseReduction = new NoiseReductionSettings { Color = 60, ColorSmoothness = 85 },
                },
            },
            "everything-new" => d with
            {
                Tone = new ToneSettings { ExposureEv = 0.3, Contrast = 20 },
                Presence = new PresenceSettings
                {
                    Texture = 50,
                    Clarity = 40,
                    Dehaze = 30,
                },
                Detail = new DetailSettings
                {
                    Sharpening = new SharpeningSettings { Amount = 80, Masking = 10 },
                    NoiseReduction = new NoiseReductionSettings
                    {
                        Luminance = 40,
                        Color = 30,
                        LuminanceDetail = 25,
                        LuminanceContrast = 40,
                        ColorDetail = 25,
                        ColorSmoothness = 75,
                    },
                },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }

    private static CompiledDevelopPlan Plan(DevelopParameters p) =>
        CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz);

    private static CompiledDevelopPlan Plan(DevelopParameters p, SharpeningPreview preview) =>
        CompiledDevelopPlan.Compile(p, PixelDepth.Unorm8, Matrix3.SRgbToXyz, preview: preview);

    private static CoarseResult? Coarse(CompiledDevelopPlan plan, IDevelopLevelSource source) =>
        plan.Spatial.HasCoarse ? CoarsePass.Build(plan, source, new PlanePool(), Ct) : null;

    private static byte[] Whole(
        CompiledDevelopPlan plan,
        DevelopSourcePyramid source,
        CoarseResult? coarse,
        int level,
        out int width,
        out int height
    )
    {
        width = CoarseLevel.CeilShift(source.Size.Width, level);
        height = CoarseLevel.CeilShift(source.Size.Height, level);
        var dst = new byte[width * height * 4];
        SpatialTileRenderer.RenderRegion(
            plan,
            source,
            coarse,
            level,
            new RectI(0, 0, width, height),
            dst,
            width * 4,
            new PlanePool(),
            Ct
        );
        return dst;
    }

    private static void AssertSeamless(
        int imageWidth,
        int imageHeight,
        string control,
        int level,
        SharpeningPreview preview = SharpeningPreview.None
    )
    {
        using var h = DevelopTestHarness.WithPaintedSource(imageWidth, imageHeight);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control(control), preview);
        var coarse = Coarse(plan, pyramid);
        var whole = Whole(plan, pyramid, coarse, level, out int w, out int hgt);
        var tile = new byte[S * S * 4];

        for (int ty = 0; ty * S < hgt; ty++)
        for (int tx = 0; tx * S < w; tx++)
        {
            SpatialTileRenderer.RenderTile(plan, pyramid, coarse, level, new TileIndex(tx, ty), tile, new PlanePool(), Ct);
            for (int y = 0; y < S && ty * S + y < hgt; y++)
            for (int x = 0; x < S && tx * S + x < w; x++)
            {
                int t = (y * S + x) * 4,
                    o = ((ty * S + y) * w + tx * S + x) * 4;
                Assert.True(
                    tile.AsSpan(t, 4).SequenceEqual(whole.AsSpan(o, 4)),
                    $"{control} at level {level}: pixel ({tx * S + x}, {ty * S + y}) differs"
                );
            }
        }
    }

    [Theory]
    [InlineData("luminance")]
    [InlineData("color")]
    [InlineData("sharpen")]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("negative")]
    [InlineData("all")]
    [InlineData("texture")]
    [InlineData("texture-negative")]
    [InlineData("luminance-detail")]
    [InlineData("luminance-contrast")]
    [InlineData("color-detail")]
    [InlineData("color-smoothness")]
    [InlineData("everything-new")]
    public void TileByTile_EqualsOneBuffer_AtLevel0(string control) => AssertSeamless(768, 768, control, 0);

    [Theory]
    [InlineData("luminance")]
    [InlineData("color")]
    [InlineData("sharpen")]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("all")]
    [InlineData("texture")]
    [InlineData("texture-negative")]
    [InlineData("luminance-detail")]
    [InlineData("luminance-contrast")]
    [InlineData("color-detail")]
    [InlineData("color-smoothness")]
    [InlineData("everything-new")]
    public void TileByTile_EqualsOneBuffer_AtLevel2(string control) => AssertSeamless(2304, 1280, control, 2);

    // 1600x1200 has coarse level 2, so a level-0 tile reads the coefficients by interpolation between
    // coarse pixel centres, and a level-3 tile reads a copy averaged down from them.
    [Theory]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("all")]
    [InlineData("texture")]
    [InlineData("texture-negative")]
    [InlineData("luminance-detail")]
    [InlineData("luminance-contrast")]
    [InlineData("color-detail")]
    [InlineData("color-smoothness")]
    [InlineData("everything-new")]
    public void TileByTile_EqualsOneBuffer_FinerThanTheCoarseLevel(string control) => AssertSeamless(1600, 1200, control, 0);

    [Theory]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("all")]
    public void TileByTile_EqualsOneBuffer_CoarserThanTheCoarseLevel(string control) => AssertSeamless(2304, 1280, control, 3);

    [Theory]
    [InlineData("all")]
    [InlineData("sharpen")]
    [InlineData("texture")]
    [InlineData("texture-negative")]
    [InlineData("luminance-detail")]
    [InlineData("luminance-contrast")]
    [InlineData("color-detail")]
    [InlineData("color-smoothness")]
    [InlineData("everything-new")]
    public void APartPaddingEdge_IsSeamlessToo(string control) => AssertSeamless(2303, 1279, control, 2);

    [Theory]
    [InlineData("luminance")]
    [InlineData("color")]
    [InlineData("sharpen")]
    [InlineData("clarity")]
    [InlineData("dehaze")]
    [InlineData("all")]
    public void ThePreviewAtLevel2_IsTheBakeDownsampled(string control)
    {
        using var h = DevelopTestHarness.WithPaintedSource(1024, 1024);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control(control));
        var coarse = Coarse(plan, pyramid);
        var bake = Whole(plan, pyramid, coarse, 0, out int bw, out _);
        var preview = Whole(plan, pyramid, coarse, 2, out int pw, out int ph);

        var differences = new List<int>();
        for (int y = 0; y < ph; y++)
        for (int x = 0; x < pw; x++)
        for (int c = 0; c < 3; c++)
        {
            int sum = 0;
            for (int j = 0; j < 4; j++)
            for (int i = 0; i < 4; i++)
                sum += bake[((y * 4 + j) * bw + x * 4 + i) * 4 + c];
            differences.Add(Math.Abs((sum + 8) / 16 - preview[(y * pw + x) * 4 + c]));
        }
        differences.Sort();
        double mean = differences.Average();
        int p99 = differences[(int)(0.99 * (differences.Count - 1))];
        Assert.True(mean <= 2.0, $"{control}: mean difference {mean:F2} of 255");
        Assert.True(p99 <= 8, $"{control}: 99th-percentile difference {p99} of 255");
    }

    [Fact]
    public void TheStepsRun_InTheirPinnedOrder()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("all"));
        var steps = new List<string>();

        SpatialTileRenderer.RenderRegion(
            plan,
            pyramid,
            Coarse(plan, pyramid),
            0,
            new RectI(0, 0, S, S),
            new byte[S * S * 4],
            S * 4,
            new PlanePool(),
            Ct,
            steps.Add
        );

        Assert.Equal(["front", "noise", "dehaze", "clarity", "sharpen", "back"], steps);
    }

    [Theory]
    [InlineData(SharpeningPreview.Amount, 0)]
    [InlineData(SharpeningPreview.Amount, 2)]
    [InlineData(SharpeningPreview.Radius, 0)]
    [InlineData(SharpeningPreview.Radius, 2)]
    [InlineData(SharpeningPreview.Detail, 0)]
    [InlineData(SharpeningPreview.Detail, 2)]
    [InlineData(SharpeningPreview.Masking, 0)]
    [InlineData(SharpeningPreview.Masking, 2)]
    public void TileByTile_EqualsOneBuffer_ForEachPreview(SharpeningPreview preview, int level) =>
        AssertSeamless(level == 0 ? 1600 : 2303, level == 0 ? 1200 : 1279, "everything-new", level, preview);

    [Fact]
    public void APreviewFrame_IsGreyInsideTheCanvas()
    {
        using var h = DevelopTestHarness.WithPaintedSource(600, 400);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("everything-new"), SharpeningPreview.Masking);
        var whole = Whole(plan, pyramid, Coarse(plan, pyramid), 0, out int w, out int hgt);

        for (int i = 0; i < w * hgt; i++)
        {
            Assert.Equal(whole[i * 4], whole[i * 4 + 1]);
            Assert.Equal(whole[i * 4 + 1], whole[i * 4 + 2]);
        }
    }

    [Fact]
    public void APreviewFrame_WritesTheGreyWithoutBack()
    {
        // Detail at Amount 0 is exactly 0.5 everywhere; Back's exposure would lift it.
        using var h = DevelopTestHarness.WithPaintedSource(600, 400);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(
            DevelopParameters.Defaults with
            {
                Tone = new ToneSettings { ExposureEv = 1.0 },
            },
            SharpeningPreview.Detail
        );
        var whole = Whole(plan, pyramid, Coarse(plan, pyramid), 0, out int w, out int hgt);
        byte grey = Depth8.FromUnit(0.5f);

        for (int i = 0; i < w * hgt; i++)
            Assert.Equal(grey, whole[i * 4 + 2]);
    }

    [Fact]
    public void Texture_RunsInsideNoiseReduction_BeforeDehazeClarityAndSharpening()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("everything-new"));
        var coarse = Coarse(plan, pyramid);
        var trace = new List<string>();
        var dst = new byte[S * S * 4];

        SpatialTileRenderer.RenderRegion(
            plan,
            pyramid,
            coarse,
            0,
            new RectI(0, 0, S, S),
            dst,
            S * 4,
            new PlanePool(),
            Ct,
            trace.Add
        );

        Assert.Equal(["front", "noise", "dehaze", "clarity", "sharpen", "back"], trace);
    }

    [Fact]
    public void ACancelledRender_ReturnsEveryPlane()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("all"));
        var coarse = Coarse(plan, pyramid);
        var pool = new PlanePool();
        using var cts = new CancellationTokenSource();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            SpatialTileRenderer.RenderRegion(
                plan,
                pyramid,
                coarse,
                0,
                new RectI(0, 0, S, S),
                new byte[S * S * 4],
                S * 4,
                pool,
                cts.Token,
                step =>
                {
                    if (step == "noise")
                        cts.Cancel();
                }
            )
        );
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void AFailingRender_ReturnsEveryPlane()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("all"));
        var coarse = Coarse(plan, pyramid);
        var pool = new PlanePool();

        Assert.Throws<InvalidOperationException>(() =>
            SpatialTileRenderer.RenderRegion(
                plan,
                pyramid,
                coarse,
                0,
                new RectI(0, 0, S, S),
                new byte[S * S * 4],
                S * 4,
                pool,
                Ct,
                step =>
                {
                    if (step == "dehaze")
                        throw new InvalidOperationException("boom");
                }
            )
        );
        Assert.Equal(0, pool.Outstanding);
    }

    private sealed class CountingSource(IDevelopLevelSource inner) : IDevelopLevelSource
    {
        public HashSet<TileIndex> Read { get; } = [];

        public TileFormat Format => inner.Format;

        public SizeI Size => inner.Size;

        public TileReadLease GetTile(int level, TileIndex tile, CancellationToken ct)
        {
            lock (Read)
                Read.Add(tile);
            return inner.GetTile(level, tile, ct);
        }
    }

    [Theory]
    [InlineData("clarity", 1)]
    [InlineData("sharpen", 9)]
    public void ATileReadsOnlyTheNeighboursItsMarginReaches(string control, int tiles)
    {
        using var h = DevelopTestHarness.WithPaintedSource(768, 768);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control(control));
        var coarse = Coarse(plan, pyramid);
        var counting = new CountingSource(pyramid);

        SpatialTileRenderer.RenderTile(plan, counting, coarse, 0, new TileIndex(1, 1), new byte[S * S * 4], new PlanePool(), Ct);

        Assert.Equal(tiles, counting.Read.Count);
    }

    [Fact]
    public void WithEveryAmountAtZero_ATileReadsNoMargin()
    {
        using var h = DevelopTestHarness.WithPaintedSource(768, 768);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(
            DevelopParameters.Defaults with
            {
                Detail = new DetailSettings
                {
                    Sharpening = new SharpeningSettings { Radius = 3.0, Masking = 50 },
                },
            }
        );
        var counting = new CountingSource(pyramid);

        SpatialTileRenderer.RenderTile(plan, counting, null, 0, new TileIndex(1, 1), new byte[S * S * 4], new PlanePool(), Ct);

        Assert.False(plan.HasSpatial);
        Assert.Equal(0, SpatialTileRenderer.MarginAt(plan.Spatial, 0));
        Assert.Equal(new TileIndex(1, 1), Assert.Single(counting.Read));
    }

    [Fact]
    public void ASixteenBitTile_WritesChannelsAndAlphaAsTheRowLoopDoes()
    {
        using var h = DevelopTestHarness.WithPaintedSource(300, 300, (_, _) => (40, 120, 200), sixteenBit: true);
        using var pyramid = h.CreateSourcePyramid();
        var plan = CompiledDevelopPlan.Compile(Control("clarity"), PixelDepth.Unorm16, Matrix3.SRgbToXyz);
        var tile = new byte[S * S * 8];
        SpatialTileRenderer.RenderTile(plan, pyramid, Coarse(plan, pyramid), 0, new TileIndex(0, 0), tile, new PlanePool(), Ct);

        // On a flat picture clarity finds no detail, so the spatial path must land within a hair of
        // the row loop: a swapped channel or a lost alpha would be off by thousands.
        using var lease = pyramid.GetTile(0, new TileIndex(0, 0), Ct);
        var expected = new byte[8];
        for (int y = 0; y < 64; y++)
        for (int x = 0; x < 64; x++)
        {
            int o = (y * S + x) * 8;
            plan.ProcessRow(lease.Pixels.Slice(o, 8), expected);
            for (int c = 0; c < 3; c++)
            {
                int want = BitConverter.ToUInt16(expected, c * 2);
                int got = BitConverter.ToUInt16(tile, o + c * 2);
                Assert.True(Math.Abs(want - got) <= 64, $"pixel ({x}, {y}) channel {c}: {got} vs {want}");
            }
            Assert.Equal(BitConverter.ToUInt16(expected, 6), BitConverter.ToUInt16(tile, o + 6));
        }
    }

    [Fact]
    public void PixelsPastTheCanvas_KeepTheRowLoopsOutput()
    {
        using var h = DevelopTestHarness.WithPaintedSource(300, 300);
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("sharpen"));
        var tile = new byte[S * S * 4];
        SpatialTileRenderer.RenderTile(plan, pyramid, null, 0, new TileIndex(1, 1), tile, new PlanePool(), Ct);

        using var lease = pyramid.GetTile(0, new TileIndex(1, 1), Ct);
        var expected = new byte[4];
        for (int y = 0; y < S; y++)
        for (int x = 300 - S; x < S; x++)
        {
            int o = (y * S + x) * 4;
            plan.ProcessRow(lease.Pixels.Slice(o, 4), expected);
            Assert.True(tile.AsSpan(o, 4).SequenceEqual(expected), $"pixel ({x}, {y})");
        }
    }

    // WriteBack packs 8-bit runs on lanes; a flat source leaves sharpening nothing to do, so the row loop's answer
    // for each source pixel is the oracle for the colour, and the source's own alpha for the alpha, across a
    // region that is not tile aligned and crosses both tile boundaries.
    [Fact]
    public void ARegionOfATranslucentFlatSource_KeepsItsAlpha_AndTheRowLoopsColour()
    {
        using var h = DevelopTestHarness.WithPaintedSource(
            300,
            300,
            (_, _) => (40, 120, 200),
            alpha: (x, y) => (byte)(x * 7 + y * 3)
        );
        using var pyramid = h.CreateSourcePyramid();
        var plan = Plan(Control("sharpen"));
        var region = new RectI(200, 200, 90, 80);
        var dst = new byte[region.Width * region.Height * 4];

        SpatialTileRenderer.RenderRegion(plan, pyramid, null, 0, region, dst, region.Width * 4, new PlanePool(), Ct);

        var expected = new byte[4];
        for (int y = 0; y < region.Height; y++)
        for (int x = 0; x < region.Width; x++)
        {
            byte alpha = (byte)((region.X + x) * 7 + (region.Y + y) * 3);
            plan.ProcessRow([40, 120, 200, alpha], expected);
            Assert.True(
                dst.AsSpan((y * region.Width + x) * 4, 4).SequenceEqual(expected),
                $"pixel ({region.X + x}, {region.Y + y})"
            );
        }
    }

    [Fact]
    public void APartPaddingColumn_ReadsAsItsInnerNeighbour()
    {
        // Past the canvas a painted source stays transparent, so level 1's last column (half picture,
        // half padding) differs from the one inside it; a checker source fills edge to edge and cannot.
        using var h = DevelopTestHarness.WithPaintedSource(301, 3, (x, _) => ((byte)x, 90, 160));
        using var pyramid = h.CreateSourcePyramid();
        using var pixels = new LevelPixels(pyramid, 1, Ct);

        Assert.False(pixels.Pixel(150, 0).SequenceEqual(pixels.Pixel(149, 0)));
        Assert.True(pixels.ClampedPixel(150, 0).SequenceEqual(pixels.Pixel(149, 0)));
        Assert.True(pixels.ClampedPixel(500, -4).SequenceEqual(pixels.Pixel(149, 0)));
    }
}
