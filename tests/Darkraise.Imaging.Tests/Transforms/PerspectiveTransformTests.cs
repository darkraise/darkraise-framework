using System.Collections.Immutable;
using System.IO;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;
using VRectI = Darkraise.Imaging.Testing.RectI;

namespace Darkraise.Imaging.Tests.Transforms;

// Distort & Perspective (doc 08 §Distort & Perspective, task X9): the TransformModel.Perspective sampling
// path (H⁻¹ inverse map, horizon divide-guard, per-tile Jacobian minification), the TransformSession
// Homography branch (four-corner solve, degenerate updates dropped, commit-without-valid-quad typed
// failure), the identity==affine dispatch check, geometric corner accuracy, the auto-Lanczos filter
// decision, and lifecycle (16-bit, pool balance, cancel/restore). A distinct fixture class from the X2
// TransformGeometry homography tests.
public sealed class PerspectiveTransformTests
{
    private const int Size = 128;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static LayerCommon Common(uint id) =>
        new(
            new LayerId(id),
            $"L{id}",
            true,
            1f,
            1f,
            BlendMode.Normal,
            LayerLocks.None,
            false,
            null,
            LayerEffectStack.Empty,
            id
        );

    private static Document DocWith(EngineRuntime engine, SizeI canvas, params LayerNode[] layers)
    {
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );
        return new Document(engine, DocumentId.New(), rev0);
    }

    // A fully-opaque procedural source: smooth R/G gradients plus a coarse checker in B for structure. One
    // function shared by the layer paint and the analytic reference, so both sample identical source values.
    private static (int R, int G, int B, int A) Grid(int x, int y)
    {
        int r = 30 + (x * 200) / (Size - 1);
        int g = 30 + (y * 200) / (Size - 1);
        int b = ((x / 16 + y / 16) % 2 == 0) ? 190 : 70;
        return (r, g, b, 255);
    }

    // A high-frequency source (2px checker): strongly minified, it aliases into moiré unless the resampler
    // widens its kernel by the local Jacobian — so a filtered result collapses toward a smooth mid-tone.
    private static (int R, int G, int B, int A) FineChecker(int x, int y) =>
        ((x / 2 + y / 2) % 2 == 0) ? (240, 240, 240, 255) : (15, 15, 15, 255);

    private static RasterLayer GridRaster(
        uint id,
        TileStore store,
        Func<int, int, (int R, int G, int B, int A)> grid
    )
    {
        const int T = TileFormat.TileSize;
        var surface = TileSurface.CreateUniform(
            new SizeI(Size, Size),
            TileFormat.Bgra8,
            0ul,
            store
        );
        using var writer = new SurfaceWriter(surface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            var (r, g, b, a) = grid(x, y);
            int i = (y * T + x) * 4;
            span[i] = (byte)b;
            span[i + 1] = (byte)g;
            span[i + 2] = (byte)r;
            span[i + 3] = (byte)a;
        }
        var built = writer.Complete(out var delta);
        delta.Dispose();
        return new RasterLayer(Common(id), built, new PointI(0, 0));
    }

    private static QuadD ContentQuad(double x, double y, double w, double h) =>
        new(new PointD(x, y), new PointD(x + w, y), new PointD(x + w, y + h), new PointD(x, y + h));

    // Reads the committed layer surface projected onto the canvas region [0,cw)×[0,ch): canvas (cx,cy) maps
    // to layer-local (cx-offset), or transparent if outside the layer. This is exactly the resampler output
    // the compositor would show over a transparent backdrop.
    private static PixelBuffer LayerCanvasBuffer(Document doc, LayerId id, int cw, int ch)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        var s = layer.Surface;
        int ox = layer.Offset.X,
            oy = layer.Offset.Y;
        var buf = PixelBuffer.Allocate(cw, ch, 4, BitDepth.Eight);
        const int T = TileFormat.TileSize;
        for (int cy = 0; cy < ch; cy++)
        for (int cx = 0; cx < cw; cx++)
        {
            int lx = cx - ox,
                ly = cy - oy;
            if ((uint)lx >= (uint)s.Size.Width || (uint)ly >= (uint)s.Size.Height)
                continue; // transparent
            using var lease = s.ReadTile(new TileIndex(lx / T, ly / T));
            var px = lease.Pixels;
            int i = ((ly % T) * T + (lx % T)) * 4;
            buf.SetSample(cx, cy, 0, px[i + 2]);
            buf.SetSample(cx, cy, 1, px[i + 1]);
            buf.SetSample(cx, cy, 2, px[i]);
            buf.SetSample(cx, cy, 3, px[i + 3]);
        }
        return buf;
    }

    // Independent re-derivation of the perspective resample (no call into Resampler, HomographySampler, or
    // ResampleKernels): for each canvas pixel, inverse-map through H, then sample the procedural source with
    // a locally re-typed filter kernel (RefRadius/RefWeights below). The minification kernel is widened by
    // the analytic inverse-Jacobian evaluated once at the destination-AABB centre — mirroring the
    // single-tile per-tile estimate the engine takes for a 128² fixture.
    private static PixelBuffer PerspectiveReference(
        in Homography h,
        int cw,
        int ch,
        int sw,
        int sh,
        Func<int, int, (int R, int G, int B, int A)> grid,
        ResampleFilter filter
    )
    {
        var inv = h.Invert();
        var (dbX, dbY, dbW, dbH) = ProjectedBounds(h, sw, sh);
        var center = new PointD(dbX + dbW / 2.0, dbY + dbH / 2.0);
        var (axisX, axisY) = InverseJacobianAxes(inv, center);
        double scaleX = Math.Max(1.0, axisX),
            scaleY = Math.Max(1.0, axisY);
        int cntX = (int)Math.Ceiling(2 * RefRadius(filter) * scaleX) + 2;
        int cntY = (int)Math.Ceiling(2 * RefRadius(filter) * scaleY) + 2;
        var wx = new double[cntX];
        var wy = new double[cntY];

        var buf = PixelBuffer.Allocate(cw, ch, 4, BitDepth.Eight);
        for (int cy = 0; cy < ch; cy++)
        for (int cx = 0; cx < cw; cx++)
        {
            double dx = cx + 0.5,
                dy = cy + 0.5;
            double w = inv.H31 * dx + inv.H32 * dy + inv.H33;
            if (Math.Abs(w) < 1e-9)
                continue; // horizon → transparent
            double invW = 1.0 / w;
            double spx = (inv.H11 * dx + inv.H12 * dy + inv.H13) * invW;
            double spy = (inv.H21 * dx + inv.H22 * dy + inv.H23) * invW;

            var (sx0, kx) = RefWeights(filter, spx - 0.5, scaleX, wx);
            var (sy0, ky) = RefWeights(filter, spy - 0.5, scaleY, wy);
            double accR = 0,
                accG = 0,
                accB = 0,
                accA = 0;
            for (int j = 0; j < ky; j++)
            {
                int iy = sy0 + j;
                if ((uint)iy >= (uint)sh)
                    continue;
                for (int i = 0; i < kx; i++)
                {
                    int ix = sx0 + i;
                    if ((uint)ix >= (uint)sw)
                        continue;
                    var (r, g, b, a) = grid(ix, iy);
                    double ww = wy[j] * wx[i];
                    double an = a / 255.0;
                    accR += ww * r * an;
                    accG += ww * g * an;
                    accB += ww * b * an;
                    accA += ww * a;
                }
            }
            int ia = (int)Math.Round(accA, MidpointRounding.AwayFromZero);
            if (ia <= 0)
                continue;
            if (ia > 255)
                ia = 255;
            double k = 255.0 / accA;
            buf.SetSample(
                cx,
                cy,
                0,
                ClampByte((int)Math.Round(accR * k, MidpointRounding.AwayFromZero))
            );
            buf.SetSample(
                cx,
                cy,
                1,
                ClampByte((int)Math.Round(accG * k, MidpointRounding.AwayFromZero))
            );
            buf.SetSample(
                cx,
                cy,
                2,
                ClampByte((int)Math.Round(accB * k, MidpointRounding.AwayFromZero))
            );
            buf.SetSample(cx, cy, 3, ia);
        }
        return buf;
    }

    private static int ClampByte(int v) => v < 0 ? 0 : (v > 255 ? 255 : v);

    // Locally re-typed filter kernels (doc 08 definitions: triangle, Catmull-Rom a=-0.5, Lanczos3) and the
    // center-aligned, minification-widened, sum-normalized weight construction — deliberately NOT calling
    // ResampleKernels, so the analytic reference stays independent of the engine's sampling internals.
    private static double RefRadius(ResampleFilter filter) =>
        filter switch
        {
            ResampleFilter.Bilinear => 1.0,
            ResampleFilter.Bicubic => 2.0,
            ResampleFilter.Lanczos3 => 3.0,
            _ => 1.0,
        };

    private static double RefKernel(ResampleFilter filter, double t)
    {
        t = Math.Abs(t);
        switch (filter)
        {
            case ResampleFilter.Bicubic:
            {
                const double a = -0.5;
                if (t < 1.0)
                    return (a + 2.0) * t * t * t - (a + 3.0) * t * t + 1.0;
                if (t < 2.0)
                    return a * t * t * t - 5.0 * a * t * t + 8.0 * a * t - 4.0 * a;
                return 0.0;
            }
            case ResampleFilter.Lanczos3:
            {
                if (t < 1e-9)
                    return 1.0;
                if (t >= 3.0)
                    return 0.0;
                double pt = Math.PI * t;
                return 3.0 * Math.Sin(pt) * Math.Sin(pt / 3.0) / (pt * pt);
            }
            default:
                return t < 1.0 ? 1.0 - t : 0.0;
        }
    }

    private static (int Start, int Count) RefWeights(
        ResampleFilter filter,
        double center,
        double scale,
        double[] weights
    )
    {
        double radius = RefRadius(filter) * scale;
        int start = (int)Math.Ceiling(center - radius);
        int end = (int)Math.Floor(center + radius);
        int count = end - start + 1;
        if (count > weights.Length)
            count = weights.Length;
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            double w = RefKernel(filter, (center - (start + i)) / scale);
            weights[i] = w;
            sum += w;
        }
        if (sum != 0)
            for (int i = 0; i < count; i++)
                weights[i] /= sum;
        return (start, count);
    }

    private static PixelBuffer Crop(in PixelBuffer src, VRectI region)
    {
        var buf = PixelBuffer.Allocate(region.Width, region.Height, src.Channels, src.Depth);
        for (int y = 0; y < region.Height; y++)
        for (int x = 0; x < region.Width; x++)
        for (int c = 0; c < src.Channels; c++)
            buf.SetSample(x, y, c, src.SampleAt(region.X + x, region.Y + y, c));
        return buf;
    }

    private static (double X, double Y, double W, double H) ProjectedBounds(
        in Homography h,
        int sw,
        int sh
    )
    {
        var p0 = Proj(h, 0, 0);
        var p1 = Proj(h, sw, 0);
        var p2 = Proj(h, sw, sh);
        var p3 = Proj(h, 0, sh);
        double minX = Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X));
        double minY = Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y));
        double maxX = Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X));
        double maxY = Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y));
        double ox = Math.Floor(minX),
            oy = Math.Floor(minY);
        return (ox, oy, Math.Max(1, Math.Ceiling(maxX) - ox), Math.Max(1, Math.Ceiling(maxY) - oy));
    }

    private static PointD Proj(in Homography h, double x, double y)
    {
        double w = h.H31 * x + h.H32 * y + h.H33;
        double invW = 1.0 / w;
        return new PointD(
            (h.H11 * x + h.H12 * y + h.H13) * invW,
            (h.H21 * x + h.H22 * y + h.H23) * invW
        );
    }

    // Analytic column norms of ∂source/∂dest for the inverse map (re-derived quotient rule).
    private static (double X, double Y) InverseJacobianAxes(in Homography h, PointD at)
    {
        double w = h.H31 * at.X + h.H32 * at.Y + h.H33;
        double nx = h.H11 * at.X + h.H12 * at.Y + h.H13;
        double ny = h.H21 * at.X + h.H22 * at.Y + h.H23;
        double iw2 = 1.0 / (w * w);
        double dxdu = (h.H11 * w - nx * h.H31) * iw2;
        double dxdv = (h.H12 * w - nx * h.H32) * iw2;
        double dydu = (h.H21 * w - ny * h.H31) * iw2;
        double dydv = (h.H22 * w - ny * h.H32) * iw2;
        return (Math.Sqrt(dxdu * dxdu + dydu * dydu), Math.Sqrt(dxdv * dxdv + dydv * dydv));
    }

    private static TransformDescriptor Perspective(uint id, ResampleFilter filter) =>
        new()
        {
            Target = TransformTarget.Layers([new LayerId(id)]),
            Kind = TransformKind.Homography,
            CommitFilter = filter,
        };

    // ── Brief Step 1: perspective commit of a known quad matches an analytic reference ────────────

    [Fact]
    public async Task Perspective_KnownQuad_MatchesAnalyticReference()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));

        // A keystone that magnifies (dest quad fully contains the canvas), so the whole canvas stays opaque.
        var destQuad = new QuadD(
            new PointD(-20, -10),
            new PointD(148, -10),
            new PointD(170, 150),
            new PointD(-42, 150)
        );
        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bicubic)))
        {
            s.Update(InteractiveInput.HomographyCorners(destQuad));
            var r = await s.CommitAsync(Ct);
            Assert.True(r.Succeeded);
        }

        var h = TransformGeometry.SolveHomography(ContentQuad(0, 0, Size, Size), destQuad);
        var filter = PerTypeTransform.CommitFilterFor(
            ResampleFilter.Bicubic,
            h,
            new PointD(Size / 2.0, Size / 2.0)
        );
        var expected = PerspectiveReference(h, Size, Size, Size, Size, Grid, filter);
        var actual = LayerCanvasBuffer(doc, new LayerId(1), Size, Size);

        var tol = VerificationAssets
            .Locate()
            .Tolerances.For("transforms", "perspective-keystone", BitDepth.Eight);
        var diff = ImageCompare.Diff(actual, expected, tol);
        Assert.True(diff.Pass, $"max={diff.MaxDelta} mean={diff.MeanDelta} ssim={diff.Ssim}");
    }

    // ── Brief Step 1: a degenerate (collinear) quad on commit fails typed ────────────────────────

    [Fact]
    public async Task Perspective_DegenerateQuadOnCommit_FailsTyped()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));

        // Collinear destination corners: SolveHomography throws DegenerateQuad, the Update is dropped, and the
        // commit — having no valid homography — fails typed rather than throwing.
        var collinear = new QuadD(
            new PointD(0, 0),
            new PointD(40, 40),
            new PointD(80, 80),
            new PointD(120, 120)
        );
        CommandResult result;
        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bicubic)))
        {
            s.Update(InteractiveInput.HomographyCorners(collinear));
            result = await s.CommitAsync(Ct);
        }

        Assert.False(result.Succeeded);
        Assert.Equal("InvalidTransformException", result.Failure!.Code);
    }

    // ── Identity homography reproduces the affine-identity commit bit-for-bit (dispatch parity) ──

    [Fact]
    public async Task Perspective_IdentityHomography_MatchesAffineIdentity()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);

        var affineDoc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));
        using (
            var s = affineDoc.BeginTransform(
                new TransformDescriptor { Target = TransformTarget.Layers([new LayerId(1)]) }
            )
        )
        {
            s.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Identity));
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        var perspectiveDoc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));
        using (var s = perspectiveDoc.BeginTransform(Perspective(1, ResampleFilter.Bicubic)))
        {
            s.Update(InteractiveInput.HomographyCorners(ContentQuad(0, 0, Size, Size)));
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(
            LayerSignature(affineDoc, new LayerId(1)),
            LayerSignature(perspectiveDoc, new LayerId(1))
        );
    }

    // ── Keystone corners land within ±1px of their projected positions ───────────────────────────

    [Fact]
    public async Task Perspective_KeystoneCorners_LandWithinOnePixel()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);

        // Distinct 3×3 markers at the four source corners; a shrinking keystone maps every dest corner on-canvas.
        var markers = new (PointI Src, ColorRgba Color)[]
        {
            (new PointI(1, 1), new ColorRgba(255, 0, 0, 255)),
            (new PointI(Size - 2, 1), new ColorRgba(0, 255, 0, 255)),
            (new PointI(Size - 2, Size - 2), new ColorRgba(0, 0, 255, 255)),
            (new PointI(1, Size - 2), new ColorRgba(255, 255, 0, 255)),
        };
        var doc = DocWith(engine, canvas, MarkedRaster(1, engine.Store, markers));

        var destQuad = new QuadD(
            new PointD(24, 20),
            new PointD(104, 30),
            new PointD(96, 108),
            new PointD(30, 100)
        );
        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bilinear)))
        {
            s.Update(InteractiveInput.HomographyCorners(destQuad));
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        var h = TransformGeometry.SolveHomography(ContentQuad(0, 0, Size, Size), destQuad);
        var buf = LayerCanvasBuffer(doc, new LayerId(1), Size, Size);
        Span<PointD> srcCorners =
        [
            new PointD(1.5, 1.5),
            new PointD(Size - 1.5, 1.5),
            new PointD(Size - 1.5, Size - 1.5),
            new PointD(1.5, Size - 1.5),
        ];
        for (int c = 0; c < 4; c++)
        {
            var expected = Proj(h, srcCorners[c].X, srcCorners[c].Y);
            var found = NearestOfColor(buf, markers[c].Color);
            Assert.True(
                found is { } f
                    && Math.Abs(f.X - expected.X) <= 1.0
                    && Math.Abs(f.Y - expected.Y) <= 1.0,
                $"corner {c}: expected ~({expected.X:F1},{expected.Y:F1}), found {found}"
            );
        }
    }

    // ── A degenerate update is dropped; the session stays usable and the next valid update commits ─

    [Fact]
    public async Task Perspective_DegenerateUpdate_Dropped_NextValidCommits()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));

        var destQuad = new QuadD(
            new PointD(20, 18),
            new PointD(110, 24),
            new PointD(104, 112),
            new PointD(24, 104)
        );
        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bilinear)))
        {
            // Degenerate first (collinear) → dropped silently, then a valid quad → commits.
            s.Update(
                InteractiveInput.HomographyCorners(
                    new QuadD(
                        new PointD(0, 0),
                        new PointD(10, 10),
                        new PointD(20, 20),
                        new PointD(30, 30)
                    )
                )
            );
            s.Update(InteractiveInput.HomographyCorners(destQuad));
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        // The valid transform took effect: the layer was resampled into the shrunk quad's AABB.
        var moved = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.True(moved.Offset.X >= 19 && moved.Offset.Y >= 17, $"offset {moved.Offset}");
        Assert.InRange(moved.Surface.Size.Width, 80, 96);
    }

    // ── Commit with no valid quad ever set fails typed (session drops the only, degenerate, input) ─

    [Fact]
    public async Task Perspective_CommitWithoutValidQuad_FailsTyped()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));

        CommandResult result;
        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bicubic)))
        {
            result = await s.CommitAsync(Ct); // no Update at all
        }

        Assert.False(result.Succeeded);
        Assert.Equal("InvalidTransformException", result.Failure!.Code);
        // The document stayed on its baseline (no transform applied).
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), layer.Offset);
        Assert.Equal(new SizeI(Size, Size), layer.Surface.Size);
    }

    // ── Strong minification engages the per-tile Jacobian kernel: no aliasing catastrophe ────────

    [Fact]
    public async Task Perspective_StrongMinification_FiltersToMatchReference()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, FineChecker));

        // Shrink the 128² source into a ~40px region (≈3× minification): the fine checker must be filtered,
        // not point-sampled, or it aliases into moiré and diverges from the (filtered) analytic reference.
        var destQuad = new QuadD(
            new PointD(46, 42),
            new PointD(86, 46),
            new PointD(82, 88),
            new PointD(44, 84)
        );

        var h = TransformGeometry.SolveHomography(ContentQuad(0, 0, Size, Size), destQuad);
        var filter = PerTypeTransform.CommitFilterFor(
            ResampleFilter.Bicubic,
            h,
            new PointD(Size / 2.0, Size / 2.0)
        );
        // The auto-Lanczos predicate must have upgraded the default under this ≥2× minification.
        Assert.Equal(ResampleFilter.Lanczos3, filter);

        using (var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bicubic)))
        {
            s.Update(InteractiveInput.HomographyCorners(destQuad));
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        var expected = PerspectiveReference(h, Size, Size, Size, Size, FineChecker, filter);
        var actual = LayerCanvasBuffer(doc, new LayerId(1), Size, Size);
        // Compare a central interior crop (fully opaque in both) where the aliasing signal lives; the ~1px
        // anti-aliased quad boundary is excluded, as sub-pixel coverage there is not what "no aliasing" tests.
        // Point-sampling the fine checker here would alias into moiré and diverge from the filtered reference.
        var region = new VRectI(58, 57, 14, 16);
        var diff = ImageCompare.Diff(
            Crop(actual, region),
            Crop(expected, region),
            VerificationAssets
                .Locate()
                .Tolerances.For("transforms", "perspective-keystone", BitDepth.Eight)
        );
        Assert.True(diff.Pass, $"max={diff.MaxDelta} mean={diff.MeanDelta} ssim={diff.Ssim}");
    }

    // ── 16-bit smoke: a perspective commit succeeds on a 16-bpc document ─────────────────────────

    [Fact]
    public async Task Perspective_16Bit_Smoke()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(Size, Size),
            72,
            ColorDepth.Bpc16,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        var destQuad = new QuadD(
            new PointD(-8, -4),
            new PointD(136, -4),
            new PointD(150, 140),
            new PointD(-20, 140)
        );
        CommandResult result;
        using (
            var s = doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.Layers([id]),
                    Kind = TransformKind.Homography,
                }
            )
        )
        {
            s.Update(InteractiveInput.HomographyCorners(destQuad));
            result = await s.CommitAsync(Ct);
        }

        Assert.True(result.Succeeded);
        Assert.Equal(PixelDepth.Unorm16, doc.CurrentRevision.Format.Depth);
    }

    // ── Pool balance: a perspective commit then close returns the tile pool to baseline (no leak) ─

    [Fact]
    public async Task Perspective_CommitThenClose_ReturnsPoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        var id = doc.CurrentRevision.Root.Children[^1].Id;

        using (
            var s = doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.Layers([id]),
                    Kind = TransformKind.Homography,
                }
            )
        )
        {
            s.Update(
                InteractiveInput.HomographyCorners(
                    new QuadD(
                        new PointD(10, 5),
                        new PointD(250, 20),
                        new PointD(240, 250),
                        new PointD(-5, 240)
                    )
                )
            );
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        Assert.True(pool.ResidentBytes > 0);
        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── Cancel restores the pinned baseline (no transform applied) ───────────────────────────────

    [Fact]
    public async Task Perspective_Cancel_RestoresBaseline()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));
        var before = doc.CurrentRevision;

        var s = doc.BeginTransform(Perspective(1, ResampleFilter.Bicubic));
        s.Update(
            InteractiveInput.HomographyCorners(
                new QuadD(
                    new PointD(10, 8),
                    new PointD(118, 14),
                    new PointD(110, 120),
                    new PointD(14, 112)
                )
            )
        );
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        Assert.Equal(new PointI(0, 0), layer.Offset);
        s.Dispose();
    }

    // ── Selection-pixels perspective is a documented follow-up: rejected typed at begin ──────────

    [Fact]
    public async Task BeginPerspective_SelectionPixels_ThrowsTargetNotTransformable()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(Size, Size);
        var mask = RectMask(canvas, new EngineRectI(10, 10, 20, 20), engine.Store);
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var root = GroupLayer
            .NewRoot(canvas)
            .WithChildren(ImmutableArray.Create<LayerNode>(GridRaster(1, engine.Store, Grid)));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        var doc = new Document(engine, DocumentId.New(), rev0);

        var ex = Assert.Throws<InvalidTransformException>(() =>
            doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.SelectionPixels(new LayerId(1)),
                    Kind = TransformKind.Homography,
                }
            )
        );
        Assert.Equal(TransformErrorReason.TargetNotTransformable, ex.Reason);
    }

    // ── Perspective on a TEXT layer is rejected typed (X9 Perspective model × T6 adapter seam) ───

    // A projective map cannot compose into an editable-text affine, so a homography gesture on a text layer
    // is refused typed (TargetNotTransformable) when it begins, before any preview could draw it, rather than
    // crashing. The layer stays parametric and the document takes a new gesture at once — the app offers a
    // rasterize; the refusal does not force one.
    [Fact]
    public async Task Perspective_OnTextLayer_FailsTargetNotTransformable()
    {
        await using var engine = NewEngine();
        var doc = await engine.Documents.CreateAsync(
            new SizeI(Size, Size),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        LayerId id;
        using (
            var t = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(
                    new PointD(20, 40),
                    new TextStyle
                    {
                        FontFamily = "Segoe UI",
                        Weight = new FontWeight(400),
                        Style = Darkraise.Imaging.Text.FontStyle.Normal,
                        SizePt = 40,
                        Color = new ColorRgba(0, 0, 0, 255),
                        Alignment = TextAlignment.Left,
                    }
                )
            )
        )
        {
            t.InsertText("Hg");
            Assert.True((await t.CommitAsync(Ct)).Succeeded);
            id = doc.CurrentRevision.Root.Children[^1].Id;
        }

        var ex = Assert.Throws<InvalidTransformException>(() =>
            doc.BeginTransform(
                new TransformDescriptor
                {
                    Target = TransformTarget.Layers([id]),
                    Kind = TransformKind.Homography,
                    CommitFilter = ResampleFilter.Bicubic,
                }
            )
        );

        Assert.Equal(TransformErrorReason.TargetNotTransformable, ex.Reason);
        Assert.Contains("rasteriz", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(id)); // baseline preserved, still parametric
        doc.BeginTransform(new TransformDescriptor { Target = TransformTarget.Layers([id]) })
            .Cancel();
    }

    // ── Dirty region: a perspective commit touches only the vacated ∪ arriving footprint ─────────

    [Fact]
    public async Task Perspective_Commit_DirtiesOnlyTheOldAndNewFootprint()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(4000, 3000);
        var doc = DocWith(engine, canvas, GridRaster(1, engine.Store, Grid));
        var homography = TransformGeometry.SolveHomography(
            ContentQuad(0, 0, Size, Size),
            new QuadD(
                new PointD(200, 200),
                new PointD(600, 220),
                new PointD(640, 640),
                new PointD(180, 600)
            )
        );
        EngineRectI dirty = default;
        doc.Changed += (_, e) => dirty = e.DirtyRegion;

        var result = await doc.ExecuteAsync(
            new LayerHomographyTransformCommand(
                [new LayerId(1)],
                homography,
                ResampleFilter.Bicubic
            ),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        var after = (RasterLayer)doc.CurrentRevision.FindLayer(new LayerId(1))!;
        var arrived = new EngineRectI(
            after.Offset.X,
            after.Offset.Y,
            after.Surface.Size.Width,
            after.Surface.Size.Height
        );
        // Vacated is the pre-commit placement at the origin; arrived is the projected AABB. Marking only
        // one of the two leaves the other's pixels stale.
        Assert.Equal(EngineRectI.Union(new EngineRectI(0, 0, Size, Size), arrived), dirty);
        Assert.True(dirty.Width < canvas.Width && dirty.Height < canvas.Height);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static RasterLayer MarkedRaster(
        uint id,
        TileStore store,
        (PointI Src, ColorRgba Color)[] markers
    )
    {
        const int T = TileFormat.TileSize;
        var surface = TileSurface.CreateUniform(
            new SizeI(Size, Size),
            TileFormat.Bgra8,
            0ul,
            store
        );
        using var writer = new SurfaceWriter(surface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        // Faint opaque base so the whole quad is covered, then bright 3×3 corner markers.
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            int i = (y * T + x) * 4;
            span[i] = 40;
            span[i + 1] = 40;
            span[i + 2] = 40;
            span[i + 3] = 255;
        }
        foreach (var (src, color) in markers)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = src.X + dx,
                    y = src.Y + dy;
                if ((uint)x >= (uint)Size || (uint)y >= (uint)Size)
                    continue;
                int i = (y * T + x) * 4;
                span[i] = color.B;
                span[i + 1] = color.G;
                span[i + 2] = color.R;
                span[i + 3] = 255;
            }
        var built = writer.Complete(out var delta);
        delta.Dispose();
        return new RasterLayer(Common(id), built, new PointI(0, 0));
    }

    private static PointD? NearestOfColor(in PixelBuffer buf, ColorRgba color)
    {
        // Centroid of pixels whose RGB is close to the marker color (tolerant to filtered edges).
        double sx = 0,
            sy = 0;
        int n = 0;
        for (int y = 0; y < buf.Height; y++)
        for (int x = 0; x < buf.Width; x++)
        {
            if (buf.SampleAt(x, y, 3) < 96)
                continue;
            int dr = buf.SampleAt(x, y, 0) - color.R;
            int dg = buf.SampleAt(x, y, 1) - color.G;
            int db = buf.SampleAt(x, y, 2) - color.B;
            if (dr * dr + dg * dg + db * db <= 60 * 60)
            {
                sx += x + 0.5;
                sy += y + 0.5;
                n++;
            }
        }
        return n == 0 ? null : new PointD(sx / n, sy / n);
    }

    private static MaskSurface RectMask(SizeI canvas, EngineRectI rect, TileStore store)
    {
        const int T = TileFormat.TileSize;
        var baseSurface = TileSurface.CreateUniform(canvas, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = rect.Y; y < rect.Bottom; y++)
        for (int x = rect.X; x < rect.Right; x++)
            span[y * T + x] = 255;
        var surface = writer.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(surface);
    }

    private static byte[] LayerSignature(Document doc, LayerId id)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        var s = layer.Surface;
        using var ms = new MemoryStream();

        void W(int v)
        {
            ms.WriteByte((byte)(v & 0xFF));
            ms.WriteByte((byte)((v >> 8) & 0xFF));
            ms.WriteByte((byte)((v >> 16) & 0xFF));
            ms.WriteByte((byte)((v >> 24) & 0xFF));
        }

        W(layer.Offset.X);
        W(layer.Offset.Y);
        W(s.Size.Width);
        W(s.Size.Height);
        var (tilesX, tilesY) = TileMath.TileCount(s.Size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            var tile = new TileIndex(tx, ty);
            if (s.TryGetUniform(tile, out ulong u))
            {
                ms.WriteByte(0);
                for (int k = 0; k < 8; k++)
                    ms.WriteByte((byte)((u >> (k * 8)) & 0xFF));
            }
            else
            {
                ms.WriteByte(1);
                using var lease = s.ReadTile(tile);
                foreach (var by in lease.Pixels)
                    ms.WriteByte(by);
            }
        }
        return ms.ToArray();
    }
}
