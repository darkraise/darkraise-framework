using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Rendering;
using Darkraise.Imaging.Tiles;
using Xunit;
using ColorDepth = Darkraise.Imaging.Color.ColorDepth;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Vector;

// FR-TXT-06/07 shape model, FR-TOOL-06 gradient types (doc 07 §Shape model, §Vector rasterization; doc 05
// §Bucket fill & gradient). Self-referential regression basis: the deterministic integer rasterizer and
// hash-dithered gradient pin their own render. A missing golden bootstraps (writes then compares).
public sealed class ShapeRasterTests
{
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba Red = new(220, 40, 40, 255);
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);

    // --- Step 1 brief tests -------------------------------------------------

    [Fact]
    public void RasterizedCircle_CoverageSum_WithinPointTwoPercentOfPiRSquared()
    {
        var content = new ShapeContent(
            new EllipseGeometry(new RectD(10, 10, 200, 200)),
            new SolidPaint(White),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var buf = RenderContent(new ShapeParametricContent(content), new SizeI(256, 256), 1.0);
        double covered = CoverageSum(buf),
            expected = Math.PI * 100 * 100;
        Assert.True(
            Math.Abs(covered - expected) / expected < 0.002,
            $"covered={covered} expected={expected}"
        );
    }

    [Fact]
    public void OutsideStroke_Width_MeasuredFromCrossSection_MatchesRequested()
    {
        // A rectangle with no fill, stroked width=8 Outside: the opaque band sits entirely OUTSIDE the
        // right edge (x=200). A cross-section scanning outward from the edge is ~8 px thick.
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(50, 50, 150, 100), 0),
            Fill: null,
            new ShapeStroke(
                new SolidPaint(Black),
                8,
                StrokeAlignment.Outside,
                ImmutableArray<double>.Empty,
                0
            ),
            Matrix3x2D.Identity
        );
        var buf = RenderContent(new ShapeParametricContent(content), new SizeI(256, 192), 1.0);

        // Inner side of the right edge (fill area) is transparent; outer side carries the 8 px band.
        Assert.True(buf.SampleAt(198, 100, 3) < 40, "interior just inside the edge must be clear");
        int band = ContiguousAlphaBandX(buf, y: 100, xStart: 201, alphaThreshold: 128);
        Assert.InRange(band, 7, 9);
    }

    [Fact]
    public void GradientFill_At8Bit_WithDither_HasNoLongFlatRuns()
    {
        // A slow mid-gray ramp (each 8-bit level spans ~16 px) bands into long flat runs without dither.
        // Dither breaks those runs substantially; the un-dithered render proves the banding is real.
        var spec = new GradientSpec(
            ImmutableArray.Create(
                new ColorStop(0f, new ColorRgba(64, 64, 64, 255), 0.5f),
                new ColorStop(1f, new ColorRgba(192, 192, 192, 255), 0.5f)
            ),
            ImmutableArray<AlphaStop>.Empty
        );
        var dithered = RenderGradient(
            spec,
            LinearPlacement(new PointD(0, 32), new PointD(2048, 32), dither: true),
            new RectD(0, 0, 256, 64),
            new SizeI(256, 64),
            ColorDepth.Bpc8
        );
        var flat = RenderGradient(
            spec,
            LinearPlacement(new PointD(0, 32), new PointD(2048, 32), dither: false),
            new RectD(0, 0, 256, 64),
            new SizeI(256, 64),
            ColorDepth.Bpc8
        );
        int flatRun = MaxEqualRunX(flat, y: 32, channel: 0);
        int flatTransitions = TransitionsX(flat, y: 32, channel: 0);
        int ditherTransitions = TransitionsX(dithered, y: 32, channel: 0);
        // Un-dithered ramp bands into a few wide plateaus (long max run, few transitions).
        Assert.True(flatRun >= 10, $"un-dithered flat run should be long: {flatRun}");
        // Dither injects deterministic per-pixel noise, multiplying the value transitions across the
        // ramp — the anti-banding effect (max-run is plateau-bound for any point dither, so transition
        // density is the faithful metric).
        Assert.True(
            ditherTransitions > flatTransitions * 3,
            $"dither should add high-frequency variation: {ditherTransitions} vs {flatTransitions}"
        );
    }

    // --- Rasterizer: even-odd vs nonzero ------------------------------------

    [Fact]
    public void Rasterizer_EvenOddVsNonzero_FillSelfIntersectingCenterDifferently()
    {
        // A {5/2} pentagram: the central pentagon has winding number 2 -> filled under nonzero, empty
        // under even-odd.
        var edges = Pentagram(cx: 64, cy: 66, radius: 55);
        var region = new EngineRectI(0, 0, 128, 128);
        var nz = new byte[128 * 128];
        var eo = new byte[128 * 128];
        ScanlineRasterizer.Rasterize(edges, region, FillRule.NonZero, nz);
        ScanlineRasterizer.Rasterize(edges, region, FillRule.EvenOdd, eo);
        int center = 66 * 128 + 64;
        Assert.Equal(255, nz[center]);
        Assert.True(eo[center] < 40, $"even-odd center = {eo[center]}");
    }

    // --- Corner radius golden -----------------------------------------------

    [Fact]
    public void RoundedRectangle_CornerRadius_MatchesGolden()
    {
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(20, 20, 200, 140), 36),
            new SolidPaint(Blue),
            new ShapeStroke(
                new SolidPaint(Black),
                6,
                StrokeAlignment.Center,
                ImmutableArray<double>.Empty,
                0
            ),
            Matrix3x2D.Identity
        );
        RunContentGolden("corner", "fill", content, new SizeI(256, 192));
    }

    [Fact]
    public void RoundedRectangle_CornerRadius_ArcCoverage_IsBetweenSquareAndInscribed()
    {
        // A 100x100 square, corner radius 30: the rounded fill covers less than the full square but more
        // than a square shrunk by the four clipped corners (each r^2 - pi/4 r^2).
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(10, 10, 100, 100), 30),
            new SolidPaint(White),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var buf = RenderContent(new ShapeParametricContent(content), new SizeI(128, 128), 1.0);
        double covered = CoverageSum(buf);
        double square = 100 * 100;
        double rounded = square - 4 * (30.0 * 30.0 - Math.PI / 4 * 30.0 * 30.0);
        Assert.True(covered < square - 100, $"corners not clipped: {covered}");
        Assert.True(
            Math.Abs(covered - rounded) / rounded < 0.02,
            $"covered={covered} expected~{rounded}"
        );
    }

    // --- Arrowhead golden ---------------------------------------------------

    [Fact]
    public void LineWithArrowheads_MatchesGolden()
    {
        var content = new ShapeContent(
            new LineGeometry(
                new PointD(30, 96),
                new PointD(220, 96),
                new ArrowheadSpec(ArrowheadKind.Open, 4, 3),
                new ArrowheadSpec(ArrowheadKind.Triangle, 4, 3)
            ),
            Fill: null,
            new ShapeStroke(
                new SolidPaint(Red),
                6,
                StrokeAlignment.Center,
                ImmutableArray<double>.Empty,
                0
            ),
            Matrix3x2D.Identity
        );
        RunContentGolden("arrow", "stroke", content, new SizeI(256, 192));
    }

    [Fact]
    public void TriangleArrowhead_AddsCoverage_NearLineTip()
    {
        var withHead = LineTipCoverage(new ArrowheadSpec(ArrowheadKind.Triangle, 5, 4));
        var noHead = LineTipCoverage(ArrowheadSpec.None);
        Assert.True(withHead > noHead * 1.5, $"withHead={withHead} noHead={noHead}");
    }

    // --- Dash walk ----------------------------------------------------------

    [Fact]
    public void DashPattern_WalkLengths_AlongHorizontalLine()
    {
        // Dash 20 on / 12 off, offset 0, along a horizontal line. Measured on-run lengths ~= 20 px.
        var content = new ShapeContent(
            new LineGeometry(
                new PointD(10, 48),
                new PointD(246, 48),
                ArrowheadSpec.None,
                ArrowheadSpec.None
            ),
            Fill: null,
            new ShapeStroke(
                new SolidPaint(Black),
                4,
                StrokeAlignment.Center,
                ImmutableArray.Create(20.0, 12.0),
                0
            ),
            Matrix3x2D.Identity
        );
        var buf = RenderContent(new ShapeParametricContent(content), new SizeI(256, 96), 1.0);
        var runs = OnRunsX(buf, y: 48, alphaThreshold: 128);
        Assert.True(runs.Count >= 4, $"expected several dashes, got {runs.Count}");
        // The first fully-interior dash length should be ~20 px (butt caps, +/-1 for AA rounding).
        Assert.InRange(runs[1], 18, 22);
    }

    // --- Gradient midpoint skew --------------------------------------------

    [Fact]
    public void MidpointSkew_FiftyPercentColor_LandsAtMidpointDistance()
    {
        // stop midpoint 0.25 => the halfway (128) color lands at 25% of the axis, not 50%.
        var spec = new GradientSpec(
            ImmutableArray.Create(new ColorStop(0f, Black, 0.25f), new ColorStop(1f, White, 0.5f)),
            ImmutableArray<AlphaStop>.Empty
        );
        var buf = RenderGradient(
            spec,
            LinearPlacement(new PointD(0, 8), new PointD(200, 8), dither: false),
            new RectD(0, 0, 200, 16),
            new SizeI(200, 16),
            ColorDepth.Bpc8
        );
        Assert.InRange(buf.SampleAt(50, 8, 0), 122, 134); // 25% distance -> ~128
        // With the 50% color pulled to 25%, the 50%-distance sample is well past midtone (~170).
        Assert.True(
            buf.SampleAt(100, 8, 0) > 155,
            $"50% distance sample: {buf.SampleAt(100, 8, 0)}"
        );
    }

    // --- Gradient units -----------------------------------------------------

    [Fact]
    public void BoundsRelative_MatchesEquivalentDocumentUnits()
    {
        var spec = LinearBlackWhite(0.5f);
        var bounds = new RectD(20, 10, 160, 40);
        var doc = RenderGradient(
            spec,
            LinearPlacement(new PointD(20, 30), new PointD(180, 30), dither: false),
            bounds,
            new SizeI(200, 64),
            ColorDepth.Bpc8
        );
        var rel = RenderGradient(
            spec,
            new GradientPlacement
            {
                Shape = GradientShape.Linear,
                Start = new PointD(0, 0.5),
                End = new PointD(1, 0.5),
                Units = GradientUnits.BoundsRelative,
                Dither = false,
            },
            bounds,
            new SizeI(200, 64),
            ColorDepth.Bpc8
        );
        Assert.Equal(Hash(doc), Hash(rel));
    }

    // --- 16-bit smoke: no dither -------------------------------------------

    [Fact]
    public void Gradient16Bit_NoDither_IsMonotonic()
    {
        var spec = LinearBlackWhite(0.5f);
        var buf = RenderGradient(
            spec,
            LinearPlacement(new PointD(0, 8), new PointD(256, 8), dither: true),
            new RectD(0, 0, 256, 16),
            new SizeI(256, 16),
            ColorDepth.Bpc16
        );
        // Dither is suppressed at 16-bit, so a black->white ramp is monotonic non-decreasing in R.
        int prev = -1;
        for (int x = 0; x < 256; x++)
        {
            int r = buf.SampleAt(x, 8, 0);
            Assert.True(r >= prev, $"non-monotonic at x={x}: {r} < {prev}");
            prev = r;
        }
    }

    // --- Radial radius ------------------------------------------------------

    [Fact]
    public void RadialGradient_ReachesEndColor_AtEndRadius()
    {
        var spec = LinearBlackWhite(0.5f);
        var buf = RenderGradient(
            spec,
            new GradientPlacement
            {
                Shape = GradientShape.Radial,
                Start = new PointD(64, 64),
                End = new PointD(114, 64), // radius 50
                Units = GradientUnits.Document,
                Dither = false,
            },
            new RectD(0, 0, 128, 128),
            new SizeI(128, 128),
            ColorDepth.Bpc8
        );
        Assert.True(buf.SampleAt(64, 64, 0) < 8, "center ~ first stop (black)");
        Assert.True(buf.SampleAt(113, 64, 0) > 247, "at end radius ~ last stop (white)");
        Assert.True(buf.SampleAt(126, 64, 0) > 247, "beyond radius clamps to last stop");
    }

    // --- Fill / stroke / gradient goldens -----------------------------------

    [Fact]
    public void FilledShapes_MatchGolden()
    {
        var content = new ShapeContent(
            new EllipseGeometry(new RectD(24, 24, 200, 140)),
            new SolidPaint(Blue),
            Stroke: null,
            Matrix3x2D.Identity
        );
        RunContentGolden("fill", "fill", content, new SizeI(256, 192));
    }

    [Fact]
    public void StrokedShapes_MatchGolden()
    {
        var content = new ShapeContent(
            new EllipseGeometry(new RectD(24, 24, 200, 140)),
            Fill: null,
            new ShapeStroke(
                new SolidPaint(Red),
                10,
                StrokeAlignment.Inside,
                ImmutableArray.Create(24.0, 16.0),
                4
            ),
            Matrix3x2D.Identity
        );
        RunContentGolden("stroke", "stroke", content, new SizeI(256, 192));
    }

    [Fact]
    public void LinearGradientFill_MatchesGolden()
    {
        var spec = new GradientSpec(
            ImmutableArray.Create(
                new ColorStop(0f, Blue, 0.5f),
                new ColorStop(0.5f, White, 0.5f),
                new ColorStop(1f, Red, 0.5f)
            ),
            ImmutableArray<AlphaStop>.Empty
        );
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(16, 16, 224, 160), 12),
            new GradientPaint(
                spec,
                new GradientPlacement
                {
                    Shape = GradientShape.Linear,
                    Start = new PointD(0, 0),
                    End = new PointD(1, 1),
                    Units = GradientUnits.BoundsRelative,
                    Dither = true,
                }
            ),
            Stroke: null,
            Matrix3x2D.Identity
        );
        RunContentGolden("gradient", "gradient", content, new SizeI(256, 192));
    }

    // T5 hard-ledger fix (T4 review adjudication a): a gradient-filled shape on a 16-bit document must
    // render true 16-bit — no 8-bit-composite-then-*257 banding, no dither baked in. The 16-bit adapter path
    // samples straight through GradientSampler.Sample16, so the golden captures a smooth 16-bit ramp.
    [Fact]
    public void GradientShapeFill_At16Bit_MatchesGolden()
    {
        var spec = new GradientSpec(
            ImmutableArray.Create(
                new ColorStop(0f, Blue, 0.5f),
                new ColorStop(0.5f, White, 0.5f),
                new ColorStop(1f, Red, 0.5f)
            ),
            ImmutableArray<AlphaStop>.Empty
        );
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(16, 16, 224, 160), 12),
            new GradientPaint(
                spec,
                new GradientPlacement
                {
                    Shape = GradientShape.Linear,
                    Start = new PointD(0, 0),
                    End = new PointD(1, 1),
                    Units = GradientUnits.BoundsRelative,
                    Dither = true, // suppressed at 16-bit; the golden must be dither-free
                }
            ),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var actual = RunContentGolden16("gradient", "gradient", content, new SizeI(256, 192));

        // Direct non-banding guard: the depth-16 tolerance envelope (maxPerChannelDelta 514, meanDelta
        // 128.5) is wider than simulated 8-bit-composite-then-*257 banding error against this same golden
        // (maxDelta 128, meanDelta 35.05 — reviewer measurement, task-T5-review.md), so a regression to
        // banding would pass the golden comparison above silently. Banded output can only ever emit
        // multiples of 257 per channel (<=256 distinct raw ushort values); true 16-bit interpolation over
        // this diagonal ramp spans far more. Measured on this render's interior (away from AA edges and
        // rounded corners), R channel: 1,451 distinct raw values. The 800 threshold below keeps ~1.8x
        // margin under that measurement while sitting more than 3x above the 256-value banding ceiling.
        var interior = new EngineRectI(50, 50, 150, 90);
        int distinctR = CountDistinctValues(actual, interior, channel: 0);
        Assert.True(
            distinctR > 800,
            $"expected far more than 256 distinct 16-bit values (banding signature); got {distinctR}"
        );
    }

    // The cheap path is kept for solid fills because *257 expansion is exactly lossless: a fully-covered
    // interior pixel is the 8-bit color times 257 with no rounding drift.
    [Fact]
    public void SolidShapeFill_At16Bit_IsExactLosslessExpansion()
    {
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(40, 40, 160, 100), 0),
            new SolidPaint(Blue),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var buf = RenderContent16(new ShapeParametricContent(content), new SizeI(256, 192), 1.0);
        Assert.Equal(Blue.R * 257, buf.SampleAt(120, 90, 0));
        Assert.Equal(Blue.G * 257, buf.SampleAt(120, 90, 1));
        Assert.Equal(Blue.B * 257, buf.SampleAt(120, 90, 2));
        Assert.Equal(255 * 257, buf.SampleAt(120, 90, 3));
    }

    // --- Determinism --------------------------------------------------------

    [Fact]
    public void ShapeRender_IsDeterministic_AcrossTwoRuns()
    {
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(16, 16, 200, 140), 24),
            new SolidPaint(Blue),
            new ShapeStroke(
                new SolidPaint(Black),
                8,
                StrokeAlignment.Outside,
                ImmutableArray.Create(18.0, 10.0),
                3
            ),
            Matrix3x2D.Identity
        );
        var a = RenderContent(new ShapeParametricContent(content), new SizeI(256, 192), 1.0);
        var b = RenderContent(new ShapeParametricContent(content), new SizeI(256, 192), 1.0);
        Assert.Equal(Hash(a), Hash(b));
    }

    [Fact]
    public void ContentBounds_IncludesStrokeInflation()
    {
        var content = new ShapeContent(
            new RectangleGeometry(new RectD(50, 50, 100, 80), 0),
            new SolidPaint(Blue),
            new ShapeStroke(
                new SolidPaint(Black),
                10,
                StrokeAlignment.Outside,
                ImmutableArray<double>.Empty,
                0
            ),
            Matrix3x2D.Identity
        );
        var b = new ShapeParametricContent(content).ContentBoundsDoc;
        // Outside stroke of width 10 inflates the 50..150 x extent to ~40..160.
        Assert.True(b.X <= 41 && b.X >= 39, $"bounds.X={b.X}");
        Assert.True(b.X + b.Width >= 159 && b.X + b.Width <= 161, $"bounds right={b.X + b.Width}");
    }

    // --- Helpers ------------------------------------------------------------

    private static GradientSpec LinearBlackWhite(float midpoint) =>
        new(
            ImmutableArray.Create(
                new ColorStop(0f, Black, midpoint),
                new ColorStop(1f, White, midpoint)
            ),
            ImmutableArray<AlphaStop>.Empty
        );

    private static GradientPlacement LinearPlacement(PointD start, PointD end, bool dither) =>
        new()
        {
            Shape = GradientShape.Linear,
            Start = start,
            End = end,
            Units = GradientUnits.Document,
            Dither = dither,
        };

    private static List<Edge> Pentagram(double cx, double cy, double radius)
    {
        var pts = new PointD[5];
        for (int k = 0; k < 5; k++)
        {
            double a = (-Math.PI / 2) + (k * 4 * Math.PI / 5);
            pts[k] = new PointD(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a));
        }
        var edges = new List<Edge>(5);
        for (int i = 0; i < 5; i++)
            edges.Add(new Edge(pts[i], pts[(i + 1) % 5]));
        return edges;
    }

    private static double LineTipCoverage(ArrowheadSpec endCap)
    {
        var content = new ShapeContent(
            new LineGeometry(new PointD(20, 48), new PointD(120, 48), ArrowheadSpec.None, endCap),
            Fill: null,
            new ShapeStroke(
                new SolidPaint(Black),
                4,
                StrokeAlignment.Center,
                ImmutableArray<double>.Empty,
                0
            ),
            Matrix3x2D.Identity
        );
        var buf = RenderContent(new ShapeParametricContent(content), new SizeI(160, 96), 1.0);
        // Coverage inside a box around the tip (x in [104,132], y in [30,66]).
        double sum = 0;
        for (int y = 30; y < 66; y++)
        for (int x = 104; x < 132; x++)
            sum += buf.SampleAt(x, y, 3) / 255.0;
        return sum;
    }

    private static void RunContentGolden(string name, string op, ShapeContent content, SizeI size)
    {
        var actual = RenderContent(new ShapeParametricContent(content), size, 1.0);
        var assets = VerificationAssets.Locate();
        var dir = Path.Combine(assets.Root, "shapes");
        var path = Path.Combine(dir, $"{name}-8.png");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, path);
            return;
        }
        var expected = Png.Decode(path);
        var tol = assets.Tolerances.For("shapes", op, BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"shapes/{name}: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
    }

    private static PixelBuffer RunContentGolden16(
        string name,
        string op,
        ShapeContent content,
        SizeI size
    )
    {
        var actual = RenderContent16(new ShapeParametricContent(content), size, 1.0);
        var assets = VerificationAssets.Locate();
        var dir = Path.Combine(assets.Root, "shapes");
        var path = Path.Combine(dir, $"{name}-16.png");
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(dir);
            Png.Encode(actual, path);
            return actual;
        }
        var expected = Png.Decode(path);
        var tol = assets.Tolerances.For("shapes", op, BitDepth.Sixteen);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(
            diff.Pass,
            $"shapes/{name}-16: maxDelta={diff.MaxDelta} meanDelta={diff.MeanDelta}"
        );
        return actual;
    }

    // Distinct raw sample count over an interior region — the direct discriminator between true 16-bit
    // interpolation and 8-bit-composite-then-*257 banding (banding can only emit 257-multiples, capping
    // the count at 256 regardless of region size).
    private static int CountDistinctValues(in PixelBuffer buf, in EngineRectI region, int channel)
    {
        var seen = new HashSet<int>();
        for (int y = region.Y; y < region.Y + region.Height; y++)
        for (int x = region.X; x < region.X + region.Width; x++)
            seen.Add(buf.SampleAt(x, y, channel));
        return seen.Count;
    }

    private static double CoverageSum(in PixelBuffer buf)
    {
        double sum = 0;
        for (int y = 0; y < buf.Height; y++)
        for (int x = 0; x < buf.Width; x++)
            sum += buf.SampleAt(x, y, 3) / 255.0;
        return sum;
    }

    private static int ContiguousAlphaBandX(
        in PixelBuffer buf,
        int y,
        int xStart,
        int alphaThreshold
    )
    {
        int count = 0;
        for (int x = xStart; x < buf.Width; x++)
        {
            if (buf.SampleAt(x, y, 3) >= alphaThreshold)
                count++;
            else if (count > 0)
                break;
        }
        return count;
    }

    private static int MaxEqualRunX(in PixelBuffer buf, int y, int channel)
    {
        int best = 1,
            run = 1;
        int prev = buf.SampleAt(0, y, channel);
        for (int x = 1; x < buf.Width; x++)
        {
            int v = buf.SampleAt(x, y, channel);
            if (v == prev)
                run++;
            else
            {
                best = Math.Max(best, run);
                run = 1;
                prev = v;
            }
        }
        return Math.Max(best, run);
    }

    private static int TransitionsX(in PixelBuffer buf, int y, int channel)
    {
        int count = 0;
        int prev = buf.SampleAt(0, y, channel);
        for (int x = 1; x < buf.Width; x++)
        {
            int v = buf.SampleAt(x, y, channel);
            if (v != prev)
                count++;
            prev = v;
        }
        return count;
    }

    private static List<int> OnRunsX(in PixelBuffer buf, int y, int alphaThreshold)
    {
        var runs = new List<int>();
        int run = 0;
        for (int x = 0; x < buf.Width; x++)
        {
            if (buf.SampleAt(x, y, 3) >= alphaThreshold)
                run++;
            else if (run > 0)
            {
                runs.Add(run);
                run = 0;
            }
        }
        if (run > 0)
            runs.Add(run);
        return runs;
    }

    private static PixelBuffer RenderContent(IParametricContent content, SizeI size, double scale)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        TileSurface result;
        using (var writer = new SurfaceWriter(surface, store))
        {
            content.Rasterize(
                new ContentRasterRequest(
                    new EngineRectI(0, 0, size.Width, size.Height),
                    scale,
                    writer,
                    CancellationToken.None
                )
            );
            result = writer.Complete(out var delta);
            delta.Dispose();
        }
        return ReadSurface(result, size, ColorDepth.Bpc8);
    }

    private static PixelBuffer RenderContent16(IParametricContent content, SizeI size, double scale)
    {
        var store = TileStore.CreateForTests(1L << 30);
        var surface = TileSurface.CreateUniform(size, TileFormat.Bgra16, 0ul, store);
        TileSurface result;
        using (var writer = new SurfaceWriter(surface, store))
        {
            content.Rasterize(
                new ContentRasterRequest(
                    new EngineRectI(0, 0, size.Width, size.Height),
                    scale,
                    writer,
                    CancellationToken.None
                )
            );
            result = writer.Complete(out var delta);
            delta.Dispose();
        }
        return ReadSurface(result, size, ColorDepth.Bpc16);
    }

    private static PixelBuffer RenderGradient(
        GradientSpec spec,
        GradientPlacement placement,
        RectD bounds,
        SizeI size,
        ColorDepth depth
    )
    {
        var store = TileStore.CreateForTests(1L << 30);
        var format = depth == ColorDepth.Bpc8 ? TileFormat.Bgra8 : TileFormat.Bgra16;
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        TileSurface result;
        using (var writer = new SurfaceWriter(surface, store))
        {
            GradientRenderer.Render(spec, placement, bounds, writer);
            result = writer.Complete(out var delta);
            delta.Dispose();
        }
        return ReadSurface(result, size, depth);
    }

    private static PixelBuffer ReadSurface(TileSurface surface, SizeI size, ColorDepth depth)
    {
        bool wide = depth == ColorDepth.Bpc16;
        var buffer = PixelBuffer.Allocate(
            size.Width,
            size.Height,
            4,
            wide ? BitDepth.Sixteen : BitDepth.Eight
        );
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            var span = lease.Pixels;
            var span16 = wide ? MemoryMarshal.Cast<byte, ushort>(span) : default;
            int baseX = tx * TileFormat.TileSize,
                baseY = ty * TileFormat.TileSize;
            for (int py = 0; py < TileFormat.TileSize; py++)
            for (int px = 0; px < TileFormat.TileSize; px++)
            {
                int x = baseX + px,
                    y = baseY + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                int i = py * TileFormat.TileSize + px;
                if (wide)
                {
                    buffer.SetSample(x, y, 0, span16[i * 4 + 2]);
                    buffer.SetSample(x, y, 1, span16[i * 4 + 1]);
                    buffer.SetSample(x, y, 2, span16[i * 4]);
                    buffer.SetSample(x, y, 3, span16[i * 4 + 3]);
                }
                else
                {
                    buffer.SetSample(x, y, 0, span[i * 4 + 2]);
                    buffer.SetSample(x, y, 1, span[i * 4 + 1]);
                    buffer.SetSample(x, y, 2, span[i * 4]);
                    buffer.SetSample(x, y, 3, span[i * 4 + 3]);
                }
            }
        }
        return buffer;
    }

    private static string Hash(in PixelBuffer buffer) =>
        Convert.ToHexString(SHA256.HashData(buffer.Data));
}
