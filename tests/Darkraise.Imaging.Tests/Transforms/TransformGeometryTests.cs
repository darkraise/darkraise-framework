using System.Collections.Immutable;
using System.Linq;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

internal static class TestQuads
{
    internal static QuadD UnitSquare =>
        new(new PointD(0, 0), new PointD(1, 0), new PointD(1, 1), new PointD(0, 1));
}

public sealed class TransformGeometryTests
{
    private static double Deg2Rad(double deg) => deg * Math.PI / 180.0;

    private static double Dist(PointD a, PointD b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double RelativeAreaError(RectD actual, RectD oracle)
    {
        double actualArea = actual.Width * actual.Height;
        double oracleArea = oracle.Width * oracle.Height;
        return Math.Abs(actualArea - oracleArea) / oracleArea;
    }

    // Independent oracle: rasterizes the θ-rotated canvas silhouette on a supersampled grid (a point
    // is inside iff rotating it back by -θ lands within the axis-aligned canvas half-extents), then
    // brute-force scans centered axis-aligned rectangles via a summed-area table. This never calls
    // TransformGeometry.LargestInscribedRect — it re-derives the answer from the raw geometric
    // definition of "inside a rotated rectangle".
    private static RectD RasterInscribedOracle(int canvasW, int canvasH, double angleDeg)
    {
        const int supersample = 4;
        int gridW = canvasW * supersample,
            gridH = canvasH * supersample;
        double theta = Deg2Rad(angleDeg);
        double cos = Math.Cos(theta),
            sin = Math.Sin(theta);
        double cx = gridW / 2.0,
            cy = gridH / 2.0;

        var outsideSum = new int[gridH + 1, gridW + 1];
        for (int y = 0; y < gridH; y++)
        for (int x = 0; x < gridW; x++)
        {
            double px = x + 0.5 - cx,
                py = y + 0.5 - cy;
            double rx = px * cos + py * sin;
            double ry = -px * sin + py * cos;
            bool inside = Math.Abs(rx) <= cx && Math.Abs(ry) <= cy;
            int v = inside ? 0 : 1;
            outsideSum[y + 1, x + 1] =
                v + outsideSum[y, x + 1] + outsideSum[y + 1, x] - outsideSum[y, x];
        }

        bool FullyInside(int x0, int y0, int x1, int y1)
        {
            if (x0 < 0 || y0 < 0 || x1 >= gridW || y1 >= gridH)
                return false;
            int sum =
                outsideSum[y1 + 1, x1 + 1]
                - outsideSum[y0, x1 + 1]
                - outsideSum[y1 + 1, x0]
                + outsideSum[y0, x0];
            return sum == 0;
        }

        int maxA = gridW / 2,
            maxB = gridH / 2;
        int bestArea = 0,
            bestA = 0,
            bestB = 0;
        for (int a = 1; a <= maxA; a++)
        {
            int cxi = (int)cx,
                cyi = (int)cy;
            int b = 0;
            for (int candidate = 1; candidate <= maxB; candidate++)
            {
                if (FullyInside(cxi - a, cyi - candidate, cxi + a - 1, cyi + candidate - 1))
                    b = candidate;
                else if (b > 0)
                    break;
            }
            int area = a * b;
            if (area > bestArea)
            {
                bestArea = area;
                bestA = a;
                bestB = b;
            }
        }

        double w = bestA * 2.0 / supersample,
            h = bestB * 2.0 / supersample;
        return new RectD(canvasW / 2.0 - w / 2.0, canvasH / 2.0 - h / 2.0, w, h);
    }

    [Fact]
    public void SolveHomography_RoundTripsKnownProjection_Within1e9()
    {
        var from = TestQuads.UnitSquare;
        var known = new QuadD(new(2, 1), new(9, 0), new(10, 7), new(1, 8));
        var h = TransformGeometry.SolveHomography(from, known);
        foreach (var (src, dst) in from.Zip(known))
            Assert.True(Dist(h.Project(src), dst) <= 1e-9);
    }

    // DocumentLimits.MaxAxisPixels — the largest coordinate SolveHomography must support. Before
    // Hartley normalization, the un-normalized DLT's global pivot floor rose above legitimate O(1)
    // pivots at this scale and falsely threw DegenerateQuad (task-X2-review.md Finding 1).
    private const double MaxCanvasScale = 32_768.0;

    // Scale-relative error bound: the unit-square case above holds corner error to ~1e-9 (that
    // system's coordinates are O(1)). Normalizing before the solve keeps the same relative
    // precision regardless of input scale, so at MaxCanvasScale the absolute bound scales linearly
    // to 1e-9 * MaxCanvasScale ≈ 3.3e-5 — well inside the brief's 1e-6..3e-5 acceptable range.
    private static double ScaleRelativeBound(double scale) => 1e-9 * scale;

    [Fact]
    public void SolveHomography_PerspectiveQuadAtMaxCanvasScale_RoundTrips()
    {
        var from = new QuadD(
            new(0, 0),
            new(MaxCanvasScale, 0),
            new(MaxCanvasScale, MaxCanvasScale),
            new(0, MaxCanvasScale)
        );
        // Independently perturbed corners (not derived from any single affine matrix) so the
        // solved homography has genuine perspective terms (H31, H32 non-negligible).
        var to = new QuadD(new(1000, 500), new(31000, 2000), new(32000, 31500), new(2000, 32000));

        var h = TransformGeometry.SolveHomography(from, to);

        double bound = ScaleRelativeBound(MaxCanvasScale);
        foreach (var (src, dst) in from.Zip(to))
        {
            double err = Dist(h.Project(src), dst);
            Assert.True(err <= bound, $"src={src} dst={dst} err={err} bound={bound}");
        }
    }

    [Fact]
    public void SolveHomography_FullCanvasAffineQuadAtMaxCanvasScale_RoundTrips()
    {
        var from = new QuadD(
            new(0, 0),
            new(MaxCanvasScale, 0),
            new(MaxCanvasScale, MaxCanvasScale),
            new(0, MaxCanvasScale)
        );

        // A genuine affine map (H31 = H32 = 0) applied to a full-canvas quad — the review's second
        // reproduction case ("full-canvas affine" at scale 32768).
        PointD Affine(PointD p) =>
            new(1.05 * p.X + 0.02 * p.Y + 100, -0.01 * p.X + 0.98 * p.Y + 250);

        var to = new QuadD(
            Affine(from.TopLeft),
            Affine(from.TopRight),
            Affine(from.BottomRight),
            Affine(from.BottomLeft)
        );

        var h = TransformGeometry.SolveHomography(from, to);

        double bound = ScaleRelativeBound(MaxCanvasScale);
        foreach (var (src, dst) in from.Zip(to))
        {
            double err = Dist(h.Project(src), dst);
            Assert.True(err <= bound, $"src={src} dst={dst} err={err} bound={bound}");
        }
    }

    [Fact]
    public void SolveHomography_TinyCoordinateQuad_Solves()
    {
        const double tiny = 1e-3;
        var from = new QuadD(new(0, 0), new(tiny, 0), new(tiny, tiny), new(0, tiny));
        var to = new QuadD(
            new(0.10 * tiny, 0.05 * tiny),
            new(0.90 * tiny, 0.02 * tiny),
            new(0.95 * tiny, 0.93 * tiny),
            new(0.05 * tiny, 0.90 * tiny)
        );

        var h = TransformGeometry.SolveHomography(from, to);

        double bound = ScaleRelativeBound(tiny);
        foreach (var (src, dst) in from.Zip(to))
        {
            double err = Dist(h.Project(src), dst);
            Assert.True(err <= bound, $"src={src} dst={dst} err={err} bound={bound}");
        }
    }

    [Fact]
    public void LargestInscribedRect_MatchesRasterOracle_AcrossAngleGrid()
    {
        foreach (var deg in new[] { 5, 12, 30, 45 })
        {
            var r = TransformGeometry.LargestInscribedRect(
                new SizeD(400, 300),
                Deg2Rad(deg),
                aspectRatio: null
            );
            var oracle = RasterInscribedOracle(400, 300, deg);
            Assert.True(
                RelativeAreaError(r, oracle) < 0.01,
                $"deg={deg} actual={r.Width}x{r.Height} oracle={oracle.Width}x{oracle.Height}"
            );
        }
    }

    [Fact]
    public void LargestInscribedRect_AngleZero_ReturnsFullCanvas()
    {
        var r = TransformGeometry.LargestInscribedRect(new SizeD(400, 300), 0, aspectRatio: null);
        Assert.Equal(new RectD(0, 0, 400, 300), r);
    }

    [Fact]
    public void LargestInscribedRect_AngleZeroWithMismatchedAspectRatio_ReturnsConstrainedRect()
    {
        // 16:9 requested on a 400x300 (4:3) canvas at zero rotation must NOT return the full
        // canvas: the largest 16:9 rect that fits is full-width, height-constrained to 400x225,
        // centered (task-X2-review.md Finding 2).
        var r = TransformGeometry.LargestInscribedRect(
            new SizeD(400, 300),
            0,
            aspectRatio: 16.0 / 9.0
        );
        const double eps = 1e-9;
        Assert.True(Math.Abs(r.Width - 400) < eps, $"Width={r.Width}");
        Assert.True(Math.Abs(r.Height - 225) < eps, $"Height={r.Height}");
        Assert.True(Math.Abs(r.X - 0) < eps, $"X={r.X}");
        Assert.True(Math.Abs(r.Y - 37.5) < eps, $"Y={r.Y}");
    }

    [Fact]
    public void LargestInscribedRect_WithFixedAspectRatio_FitsAndMatchesRatio()
    {
        const double aspect = 1.5;
        var canvas = new SizeD(400, 300);
        double angle = Deg2Rad(20);
        var r = TransformGeometry.LargestInscribedRect(canvas, angle, aspectRatio: aspect);

        Assert.True(Math.Abs(r.Width / r.Height - aspect) < 1e-9);

        // Every corner of the result, rotated back by -angle about the canvas center, must lie
        // within the (unrotated) canvas half-extents — i.e. the rect truly fits inside the rotated
        // canvas silhouette.
        double cx = canvas.Width / 2.0,
            cy = canvas.Height / 2.0;
        double cos = Math.Cos(angle),
            sin = Math.Sin(angle);
        PointD[] corners =
        {
            new(r.X, r.Y),
            new(r.X + r.Width, r.Y),
            new(r.X + r.Width, r.Y + r.Height),
            new(r.X, r.Y + r.Height),
        };
        foreach (var c in corners)
        {
            double px = c.X - cx,
                py = c.Y - cy;
            double rx = px * cos + py * sin;
            double ry = -px * sin + py * cos;
            Assert.True(Math.Abs(rx) <= cx + 1e-6);
            Assert.True(Math.Abs(ry) <= cy + 1e-6);
        }
    }

    [Theory]
    [InlineData(0, 0, 5, 0, 10, 0, 3, 3)] // 3 collinear points on the "from" quad (y=0 line)
    public void SolveHomography_CollinearFromPoints_ThrowsDegenerateQuad(
        double x0,
        double y0,
        double x1,
        double y1,
        double x2,
        double y2,
        double x3,
        double y3
    )
    {
        var from = new QuadD(new(x0, y0), new(x1, y1), new(x2, y2), new(x3, y3));
        var to = new QuadD(new(0, 0), new(1, 0), new(1, 1), new(0, 1));
        var ex = Assert.Throws<InvalidTransformException>(() =>
            TransformGeometry.SolveHomography(from, to)
        );
        Assert.Equal(TransformErrorReason.DegenerateQuad, ex.Reason);
    }

    [Fact]
    public void SolveHomography_DuplicatePoints_ThrowsDegenerateQuad()
    {
        var from = new QuadD(new(0, 0), new(0, 0), new(1, 1), new(0, 1));
        var to = new QuadD(new(0, 0), new(1, 0), new(1, 1), new(0, 1));
        var ex = Assert.Throws<InvalidTransformException>(() =>
            TransformGeometry.SolveHomography(from, to)
        );
        Assert.Equal(TransformErrorReason.DegenerateQuad, ex.Reason);
    }

    [Fact]
    public void Homography_InvertThenProject_ComposesToIdentityOnSamplePoints()
    {
        var h = new Homography(2, 0.3, 5, -0.1, 1.5, -2, 0.0001, 0.0002, 1);
        var hInv = h.Invert();

        PointD[] samples = { new(0, 0), new(10, -5), new(-3, 7), new(2.5, 2.5) };
        foreach (var p in samples)
        {
            var roundTrip = hInv.Project(h.Project(p));
            Assert.True(Dist(roundTrip, p) < 1e-9, $"p={p} roundTrip={roundTrip}");
        }
    }

    [Fact]
    public void Homography_OperatorMultiply_MatchesSequentialProject()
    {
        var a = new Homography(1.2, 0, 3, 0, 0.8, -2, 0, 0, 1);
        var bTransform = new Homography(0.9, 0.1, -1, -0.2, 1.1, 4, 0.00005, 0, 1);
        var composed = a * bTransform;

        PointD[] samples = { new(0, 0), new(5, 5), new(-2, 3), new(10, -4) };
        foreach (var p in samples)
        {
            var expected = a.Project(bTransform.Project(p));
            var actual = composed.Project(p);
            Assert.True(
                Dist(actual, expected) < 1e-9,
                $"p={p} actual={actual} expected={expected}"
            );
        }
    }

    [Fact]
    public void Homography_Project_NearVanishingW_ThrowsNonInvertibleMatrix()
    {
        // H31=1, H32=0, H33=0 gives w = x for a point at x=0, i.e. w=0 — the documented guard
        // (|w| < 1e-12) must reject this rather than divide by ~0.
        var h = new Homography(1, 0, 0, 0, 1, 0, 1, 0, 0);
        var ex = Assert.Throws<InvalidTransformException>(() => h.Project(new PointD(0, 0)));
        Assert.Equal(TransformErrorReason.NonInvertibleMatrix, ex.Reason);
    }

    [Theory]
    [InlineData(MeasureUnit.Pixels, 96.0)]
    [InlineData(MeasureUnit.Inches, 72.0)]
    [InlineData(MeasureUnit.Inches, 300.0)]
    [InlineData(MeasureUnit.Centimeters, 150.0)]
    [InlineData(MeasureUnit.Centimeters, 96.0)]
    public void UnitMath_RoundTrips_AtVariousPpi(MeasureUnit unit, double ppi)
    {
        const double px = 1234.5;
        double converted = UnitMath.PixelsToUnit(px, unit, ppi);
        double back = UnitMath.UnitToPixels(converted, unit, ppi);
        Assert.True(Math.Abs(back - px) < 1e-9, $"unit={unit} ppi={ppi} back={back}");
    }

    [Fact]
    public void MapQuad_AffineRotation_MapsCornersThroughMatrix()
    {
        var model = TransformModel.Affine(Matrix3x2D.Rotation(Math.PI / 2, new PointD(0, 0)));
        var bounds = new RectD(0, 0, 2, 4);
        var quad = TransformGeometry.MapQuad(model, bounds);

        Assert.True(Dist(quad.TopLeft, new PointD(0, 0)) < 1e-9);
        Assert.True(Dist(quad.TopRight, new PointD(0, 2)) < 1e-9);
        Assert.True(Dist(quad.BottomRight, new PointD(-4, 2)) < 1e-9);
        Assert.True(Dist(quad.BottomLeft, new PointD(-4, 0)) < 1e-9);
    }

    private static TileStore NewStore() => TileStore.CreateForTests(256L * 1024 * 1024);

    private static RasterLayer Raster(LayerId id, TileSurface surface, PointI offset) =>
        new(
            new LayerCommon(
                id,
                "Layer",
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
            offset
        );

    private static DocumentRevision BuildRevision(
        params (LayerId Id, PointI Offset, SizeI Size)[] layers
    )
    {
        var store = NewStore();
        var children = ImmutableArray.CreateBuilder<LayerNode>();
        foreach (var (id, offset, size) in layers)
        {
            var surface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
            children.Add(Raster(id, surface, offset));
        }
        var root = GroupLayer.NewRoot(new SizeI(1000, 1000)).WithChildren(children.ToImmutable());
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(1000, 1000),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    [Fact]
    public void GetContentBounds_UnionsOffsetLayers()
    {
        var id1 = new LayerId(1);
        var id2 = new LayerId(2);
        var revision = BuildRevision(
            (id1, new PointI(0, 0), new SizeI(100, 100)),
            (id2, new PointI(50, 50), new SizeI(100, 100))
        );

        var bounds = TransformGeometry.GetContentBounds(revision, ImmutableArray.Create(id1, id2));

        Assert.Equal(new RectD(0, 0, 150, 150), bounds);
    }

    [Fact]
    public void GetContentBounds_EmptyTargetArray_ThrowsEmptyTarget()
    {
        var revision = BuildRevision((new LayerId(1), new PointI(0, 0), new SizeI(10, 10)));
        var ex = Assert.Throws<InvalidTransformException>(() =>
            TransformGeometry.GetContentBounds(revision, ImmutableArray<LayerId>.Empty)
        );
        Assert.Equal(TransformErrorReason.EmptyTarget, ex.Reason);
    }

    [Fact]
    public void GetContentBounds_TargetWithNoRasterContent_ThrowsEmptyTarget()
    {
        var emptyGroupId = new LayerId(7);
        var emptyGroup = new GroupLayer(
            new LayerCommon(
                emptyGroupId,
                "Empty Group",
                true,
                1f,
                1f,
                BlendMode.PassThrough,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            ImmutableArray<LayerNode>.Empty
        );
        var root = GroupLayer
            .NewRoot(new SizeI(1000, 1000))
            .WithChildren(ImmutableArray.Create<LayerNode>(emptyGroup));
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(1000, 1000),
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );

        var ex = Assert.Throws<InvalidTransformException>(() =>
            TransformGeometry.GetContentBounds(revision, ImmutableArray.Create(emptyGroupId))
        );
        Assert.Equal(TransformErrorReason.EmptyTarget, ex.Reason);
    }
}
