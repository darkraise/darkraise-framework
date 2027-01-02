using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

file static class ModifyTestDoc
{
    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    public static Task<Document> CreateAsync(int width, int height)
    {
        var engine = NewEngine();
        return engine.Documents.CreateAsync(
            new SizeI(width, height),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
    }

    // The selection mask is built on the engine's own store (via `build`), so the modify writers rent
    // and release from the same pool — cross-pool tile leases would otherwise corrupt accounting.
    public static (EngineRuntime Engine, Document Document) CreateWithSelection(
        int width,
        int height,
        Func<TileStore, MaskSurface> build
    )
    {
        var engine = NewEngine();
        var size = new SizeI(width, height);
        var format = ColorMapping.ToTileFormat(ColorDepth.Bpc8);
        var content = TileSurface.CreateUniform(
            size,
            format,
            ColorMapping.ResolveFill(BackgroundFill.White, format),
            engine.Store
        );
        var background = new RasterLayer(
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
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background));
        var selection = new DocumentSelection(SelectionState.FromMask(build(engine.Store), 1), null, null);
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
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
        return (engine, new Document(engine, DocumentId.New(), rev0));
    }
}

// Cancels its token once the wrapped command has begun, so only the command's own checks can stop it.
file sealed class CancelledOnceStartedCommand(DocumentCommand inner, CancellationTokenSource stop) : DocumentCommand
{
    public override string DisplayName => inner.DisplayName;

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        stop.Cancel();
        return inner.Apply(ctx);
    }
}

public sealed class ModifyOpsTests
{
    private static TileStore Store() => TileStore.CreateForTests(64L * 1024 * 1024);

    // Run an op keeping its freshly-written After tiles alive (Dispose releases only the Before
    // pre-images), so the result mask can be sampled — matching the S4 selection fixtures.
    private static MaskSurface Run(Func<Action<TileDeltaSet>, MaskSurface> op)
    {
        var deltas = new List<TileDeltaSet>();
        var mask = op(deltas.Add);
        foreach (var d in deltas)
            d.Dispose();
        return mask;
    }

    private static MaskSurface Expand(MaskSurface m, int n, TileStore store) =>
        Run(rec => ModifyOps.ExpandContract(m, MaskCombine.TightBounds(m), n, store, rec));

    private static MaskSurface Contract(MaskSurface m, int n, TileStore store) =>
        Run(rec => ModifyOps.ExpandContract(m, MaskCombine.TightBounds(m), -n, store, rec));

    private static MaskSurface Border(MaskSurface m, int w, TileStore store) =>
        Run(rec => ModifyOps.Border(m, MaskCombine.TightBounds(m), w, store, rec));

    private static MaskSurface Smooth(MaskSurface m, int r, TileStore store) =>
        Run(rec => ModifyOps.Smooth(m, MaskCombine.TightBounds(m), r, store, rec));

    private static MaskSurface Feather(MaskSurface m, double radius, TileStore store) =>
        Run(rec => ModifyOps.Feather(m, MaskCombine.TightBounds(m), radius, store, rec));

    private static int Sample(MaskSurface m, int x, int y)
    {
        var tile = new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize);
        if (m.Surface.TryGetUniform(tile, out var v))
            return (byte)v;
        using var lease = m.Surface.ReadTile(tile);
        return lease.Pixels[((y % TileFormat.TileSize) * TileFormat.TileSize) + (x % TileFormat.TileSize)];
    }

    private static MaskSurface Paint(TileStore store, SizeI size, Func<int, int, byte> src)
    {
        var start = MaskSurface.CreateUniform(size, 0);
        using var w = new SurfaceWriter(start.Surface, store);
        var (tilesX, tilesY) = TileMath.TileCount(size);
        for (int ty = 0; ty < tilesY; ty++)
        for (int tx = 0; tx < tilesX; tx++)
        {
            int tx0 = tx * TileFormat.TileSize,
                ty0 = ty * TileFormat.TileSize;
            int cols = Math.Min(TileFormat.TileSize, size.Width - tx0);
            int rows = Math.Min(TileFormat.TileSize, size.Height - ty0);
            bool touched = false;
            for (int r = 0; r < rows && !touched; r++)
            for (int c = 0; c < cols && !touched; c++)
                if (src(tx0 + c, ty0 + r) != 0)
                    touched = true;
            if (!touched)
                continue;
            var span = w.GetTileSpan(new TileIndex(tx, ty));
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                span[(r * TileFormat.TileSize) + c] = src(tx0 + c, ty0 + r);
        }
        var mask = MaskSurface.FromSurface(w.Complete(out var d));
        d.Dispose();
        return mask;
    }

    private static MaskSurface HardDisc(TileStore store, SizeI size, double cx, double cy, double r)
    {
        double r2 = r * r;
        return Paint(
            store,
            size,
            (x, y) =>
            {
                double dx = x - cx,
                    dy = y - cy;
                return (dx * dx) + (dy * dy) <= r2 ? (byte)255 : (byte)0;
            }
        );
    }

    private static MaskSurface AntiAliasedDisc(TileStore store, SizeI size, double cx, double cy, double r)
    {
        const int ss = 8;
        return Paint(
            store,
            size,
            (x, y) =>
            {
                int inside = 0;
                for (int j = 0; j < ss; j++)
                for (int i = 0; i < ss; i++)
                {
                    double sx = x + ((i + 0.5) / ss) - cx,
                        sy = y + ((j + 0.5) / ss) - cy;
                    if ((sx * sx) + (sy * sy) <= r * r)
                        inside++;
                }
                return (byte)Math.Round(inside / (double)(ss * ss) * 255.0);
            }
        );
    }

    // Sub-pixel radius where coverage falls through 128 moving out along +x from the centre.
    private static double CrossingRadius(MaskSurface m, int cx, int cy)
    {
        for (int x = cx; x < m.Size.Width - 1; x++)
        {
            int a = Sample(m, x, cy),
                b = Sample(m, x + 1, cy);
            if (a >= 128 && b < 128)
            {
                double t = (a - 128.0) / (a - b);
                return (x + t) - cx;
            }
        }
        return -1;
    }

    [Fact]
    public void Edt2D_SingleSite_ExactEuclideanDistances()
    {
        int w = 8,
            h = 8;
        var f = new double[w * h];
        for (int i = 0; i < f.Length; i++)
            f[i] = 1e18;
        int sx = 1,
            sy = 1;
        f[(sy * w) + sx] = 0;
        var site = new int[w * h];
        ModifyOps.Edt2D(f, site, w, h);

        Assert.Equal(0.0, Math.Sqrt(f[(sy * w) + sx]), 6); // on the site
        Assert.Equal(1.0, Math.Sqrt(f[(sy * w) + sx + 1]), 6); // orthogonal
        Assert.Equal(Math.Sqrt(2), Math.Sqrt(f[((sy + 1) * w) + sx + 1]), 6); // diagonal
        Assert.Equal(2.0, Math.Sqrt(f[(sy * w) + sx + 2]), 6); // two out
        Assert.Equal(5.0, Math.Sqrt(f[((sy + 4) * w) + sx + 3]), 6); // 3-4-5 triangle
        for (int i = 0; i < site.Length; i++)
            Assert.Equal((sy * w) + sx, site[i]); // single site is everyone's nearest
    }

    [Fact]
    public void SignedDistanceField_HalfCoveragePixel_SitsOnContour()
    {
        var size = new SizeI(32, 16);
        // Columns 0..14 fully inside, column 15 at 50% coverage (128), columns 16+ outside.
        var mask = Paint(Store(), size, (x, y) => x < 15 ? (byte)255 : (x == 15 ? (byte)128 : (byte)0));
        var sdf = ModifyOps.SignedDistanceField(mask, new RectI(0, 0, 32, 16));
        double at15 = sdf[(8 * 32) + 15];
        Assert.True(Math.Abs(at15) < 0.05, $"128-coverage pixel sdf = {at15}"); // on the contour
        Assert.True(sdf[(8 * 32) + 10] < -1, "deep interior is negative (inside)");
        Assert.True(sdf[(8 * 32) + 25] > 1, "deep exterior is positive (outside)");
    }

    [Fact]
    public void Expand_Disc_GrowsRadiusByN()
    {
        var store = Store();
        // Anti-aliased disc: the sub-pixel contour is well defined, so the shift is measured cleanly.
        var disc = AntiAliasedDisc(store, new SizeI(64, 64), 32, 32, 20);
        double r0 = CrossingRadius(disc, 32, 32);
        var grown = Expand(disc, 3, store);
        double r1 = CrossingRadius(grown, 32, 32);
        Assert.InRange(r1 - r0, 2.5, 3.5);
        Assert.Equal(255, Sample(grown, 32, 32)); // interior stays selected
    }

    [Fact]
    public void Contract_Disc_ShrinksRadiusByN()
    {
        var store = Store();
        var disc = AntiAliasedDisc(store, new SizeI(64, 64), 32, 32, 20);
        double r0 = CrossingRadius(disc, 32, 32);
        var shrunk = Contract(disc, 3, store);
        double r2 = CrossingRadius(shrunk, 32, 32);
        Assert.InRange(r0 - r2, 2.5, 3.5);
        Assert.Equal(255, Sample(shrunk, 32, 32)); // core survives a small contract
    }

    [Fact]
    public void ExpandContract_HardDisc_ShiftsRadiusByN()
    {
        var store = Store();
        // A hard (binary) 20-px circle: its 50% contour is anisotropic between axis and diagonal, so the
        // axial 128-crossing carries ~±1 px of rasterization quantization — the op still tracks ~3 px.
        var disc = HardDisc(store, new SizeI(64, 64), 32, 32, 20);
        double r0 = CrossingRadius(disc, 32, 32);
        double grown = CrossingRadius(Expand(disc, 3, store), 32, 32);
        double shrunk = CrossingRadius(Contract(disc, 3, store), 32, 32);
        Assert.InRange(grown - r0, 2.0, 4.0);
        Assert.InRange(r0 - shrunk, 2.0, 4.0);
    }

    [Fact]
    public void ExpandThenContract_ApproxIdentity_OnConvexDisc()
    {
        var store = Store();
        var disc = AntiAliasedDisc(store, new SizeI(128, 128), 64, 64, 40);
        var grown = Expand(disc, 6, store);
        var back = Contract(grown, 6, store);

        var sdf = ModifyOps.SignedDistanceField(disc, new RectI(0, 0, 128, 128));
        int maxDelta = 0;
        for (int y = 0; y < 128; y++)
        for (int x = 0; x < 128; x++)
        {
            if (Math.Abs(sdf[(y * 128) + x]) <= 1.0)
                continue; // ignore the 1-px band straddling the contour
            int delta = Math.Abs(Sample(disc, x, y) - Sample(back, x, y));
            if (delta > maxDelta)
                maxDelta = delta;
        }
        Assert.True(maxDelta <= 2, $"max delta outside contour band = {maxDelta}");
    }

    [Fact]
    public void Contract_SelectAll_ErodesFromCanvasEdge()
    {
        var store = Store();
        var size = new SizeI(64, 64);
        // A full select-all has no interior contour at all — its only edge is the canvas boundary. A
        // Contract must still erode it inward from that edge (regression for the canvas-edge SDF fix).
        var selectAll = MaskSurface.CreateUniform(size, 255);
        var eroded = Contract(selectAll, 3, store);

        double crossing = -1;
        for (int x = 0; x < size.Width - 1; x++)
        {
            int a = Sample(eroded, x, 32),
                b = Sample(eroded, x + 1, 32);
            if (a < 128 && b >= 128)
            {
                crossing = x + ((128.0 - a) / (b - a));
                break;
            }
        }
        Assert.InRange(crossing, 2.0, 4.0); // ~3px inward from the left canvas edge, ±1px
    }

    [Fact]
    public void Border_EdgeGluedSelection_BandFollowsCanvasEdge()
    {
        var store = Store();
        var size = new SizeI(64, 64);
        // Left half selected: its left edge is glued to the canvas boundary, its right edge (x≈32) is a
        // genuine interior contour. Border must band both — not just the interior one.
        var leftHalf = Paint(store, size, (x, y) => x < 32 ? (byte)255 : (byte)0);
        var band = Border(leftHalf, 4, store);

        Assert.True(Sample(band, 0, 32) >= 128, "band should follow the canvas-glued left edge, not just the interior contour");
        Assert.Equal(0, Sample(band, 10, 32)); // deep interior, away from both contours, stays emptied
    }

    [Fact]
    public void Border_Rect_ProducesCenteredBandOfWidthW()
    {
        var store = Store();
        var rect = Paint(store, new SizeI(96, 96), (x, y) => (x >= 20 && x < 60 && y >= 20 && y < 60) ? (byte)255 : (byte)0);
        var band = Border(rect, 4, store);

        Assert.Equal(0, Sample(band, 40, 40)); // interior emptied
        int width = 0;
        for (int x = 15; x <= 25; x++)
            if (Sample(band, x, 40) >= 128)
                width++;
        Assert.InRange(width, 3, 5); // ~4-px band centred on the contour
    }

    [Fact]
    public void Smooth_RemovesDust_FillsHoles_PreservesLargeRegions()
    {
        var store = Store();
        var mask = Paint(
            store,
            new SizeI(64, 64),
            (x, y) =>
            {
                if (x == 20 && y == 20)
                    return 0; // single-pixel hole inside the block
                if (x >= 10 && x < 30 && y >= 10 && y < 30)
                    return 255; // solid block
                if (x == 50 && y == 50)
                    return 255; // single-pixel dust
                return 0;
            }
        );
        var smoothed = Smooth(mask, 1, store);
        Assert.Equal(255, Sample(smoothed, 20, 20)); // hole filled by median
        Assert.Equal(0, Sample(smoothed, 50, 50)); // dust removed by median
        Assert.Equal(255, Sample(smoothed, 15, 15)); // block interior preserved
        Assert.Equal(0, Sample(smoothed, 45, 45)); // empty region preserved
    }

    [Fact]
    public void Feather_SigmaMapping_MonotoneFalloff()
    {
        var store = Store();
        // Step edge: x < 32 selected, x >= 32 clear.
        var edge = Paint(store, new SizeI(64, 64), (x, y) => x < 32 ? (byte)255 : (byte)0);
        var f = Feather(edge, 10, store); // sigma = 5

        int prev = 256;
        for (int x = 20; x <= 44; x++)
        {
            int v = Sample(f, x, 32);
            Assert.True(v <= prev, $"non-monotone at x={x}: {v} > {prev}");
            prev = v;
        }
        Assert.True(Sample(f, 24, 32) > Sample(f, 40, 32)); // an actual ramp, not a plateau
    }

    [Fact]
    public async Task Modify_NoActiveSelection_FailsTyped()
    {
        var doc = await ModifyTestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var r = await doc.ExecuteAsync(
            new ModifySelectionCommand(new ExpandModification(5)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(InvalidSelectionOperationException), r.Failure!.Code);
    }

    [Theory]
    [InlineData(true)] // feather 0.05 < 0.1
    [InlineData(false)] // expand 501 > 500
    public async Task Modify_ParameterOutOfRange_FailsTyped(bool feather)
    {
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(64, 64, _ => MaskSurface.CreateUniform(new SizeI(64, 64), 255));
        try
        {
            SelectionModification mod = feather ? new FeatherModification(0.05) : new ExpandModification(501);
            var r = await doc.ExecuteAsync(new ModifySelectionCommand(mod), null, TestContext.Current.CancellationToken);
            Assert.False(r.Succeeded);
            Assert.Equal(nameof(InvalidSelectionOperationException), r.Failure!.Code);
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task Contract_ToEmpty_AutoDeselectsWithWarning()
    {
        // A small 4x4 selection that a contract of 5 fully erodes away.
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(
            64,
            64,
            s => Paint(s, new SizeI(64, 64), (x, y) => (x >= 30 && x < 34 && y >= 30 && y < 34) ? (byte)255 : (byte)0)
        );
        try
        {
            var r = await doc.ExecuteAsync(
                new ModifySelectionCommand(new ContractModification(5)),
                null,
                TestContext.Current.CancellationToken
            );
            Assert.True(r.Succeeded);
            Assert.False(doc.CurrentRevision.Selection.Active.IsActive); // emptied -> deselect
            Assert.Contains(r.Warnings, w => w.Code == "NoPixelsSelected");
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task Modify_PreservesStoredAndQuickMask()
    {
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(64, 64, _ => MaskSurface.CreateUniform(new SizeI(64, 64), 255));
        try
        {
            await doc.ExecuteAsync(
                new ModifySelectionCommand(new ContractModification(2)),
                null,
                TestContext.Current.CancellationToken
            );
            Assert.Null(doc.CurrentRevision.Selection.Stored);
            Assert.Null(doc.CurrentRevision.Selection.QuickMask);
            Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task Modify_ViaCommand_ReturnsPoolToBaselineOnClose()
    {
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(128, 128, s => HardDisc(s, new SizeI(128, 128), 64, 64, 40));
        long baseline = engine.Store.Pool.ResidentBytes;
        try
        {
            await doc.ExecuteAsync(
                new ModifySelectionCommand(new ExpandModification(4)),
                null,
                TestContext.Current.CancellationToken
            );
            Assert.True(doc.CurrentRevision.Selection.Active.IsActive);
        }
        finally
        {
            await doc.CloseAsync();
            Assert.InRange(engine.Store.Pool.ResidentBytes, 0, baseline);
            await engine.DisposeAsync();
        }
    }

    private static MaskSurface Blobs(TileStore store, SizeI size) =>
        Paint(
            store,
            size,
            (x, y) =>
                ((x * x) + (3 * y * y)) % 4099 < 700 ? (byte)((x * 7) + (y * 13))
                : Math.Abs(x - (size.Width / 2)) < 20 ? (byte)255
                : (byte)0
        );

    // The definition of the feather: a Gaussian cut at three sigma, first along the rows, then along the columns,
    // rounded after each.
    private static byte[] BlurByDefinition(byte[] source, SizeI size, double sigma)
    {
        int radius = (int)Math.Ceiling(3 * sigma);
        var taps = Enumerable.Range(-radius, (2 * radius) + 1).Select(i => Math.Exp(-(i * i) / (2 * sigma * sigma))).ToArray();
        double sum = taps.Sum();
        byte[] Pass(byte[] from, int dx, int dy)
        {
            var to = new byte[from.Length];
            for (int y = 0; y < size.Height; y++)
            for (int x = 0; x < size.Width; x++)
            {
                double acc = 0;
                for (int t = -radius; t <= radius; t++)
                {
                    int sx = Math.Clamp(x + (t * dx), 0, size.Width - 1),
                        sy = Math.Clamp(y + (t * dy), 0, size.Height - 1);
                    acc += taps[t + radius] * from[(sy * size.Width) + sx];
                }
                to[(y * size.Width) + x] = (byte)Math.Round(acc / sum);
            }
            return to;
        }
        return Pass(Pass(source, 1, 0), 0, 1);
    }

    private static byte[] Flat(MaskSurface m)
    {
        var flat = new byte[m.Size.Width * m.Size.Height];
        for (int y = 0; y < m.Size.Height; y++)
        for (int x = 0; x < m.Size.Width; x++)
            flat[(y * m.Size.Width) + x] = (byte)Sample(m, x, y);
        return flat;
    }

    [Theory]
    [InlineData(0.7)]
    [InlineData(3)]
    [InlineData(9.5)]
    [InlineData(40)]
    [InlineData(400)]
    public void Feather_IsTheGaussianWithinRounding(double radius)
    {
        var store = Store();
        var size = new SizeI(290, 270);
        var mask = Blobs(store, size);

        var actual = Flat(Feather(mask, radius, store));

        var expected = BlurByDefinition(Flat(mask), size, radius / 2);
        for (int i = 0; i < actual.Length; i++)
            Assert.True(
                Math.Abs(actual[i] - expected[i]) <= 1,
                $"({i % size.Width}, {i / size.Width}): {actual[i]}, by the definition {expected[i]}"
            );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(33)]
    public void Smooth_IsTheMedianOfTheSquare(int radius)
    {
        var store = Store();
        var size = new SizeI(275, 60);
        var mask = Blobs(store, size);
        var source = Flat(mask);

        var actual = Flat(Smooth(mask, radius, store));

        var window = new int[256];
        for (int y = 0; y < size.Height; y++)
        for (int x = y % 7; x < size.Width; x += 7)
        {
            Array.Clear(window);
            for (int wy = y - radius; wy <= y + radius; wy++)
            for (int wx = x - radius; wx <= x + radius; wx++)
                window[source[(Math.Clamp(wy, 0, size.Height - 1) * size.Width) + Math.Clamp(wx, 0, size.Width - 1)]]++;
            int half = (((2 * radius) + 1) * ((2 * radius) + 1) / 2) + 1,
                median = 0;
            for (int seen = window[0]; seen < half; seen += window[++median]) { }
            Assert.Equal(median, actual[(y * size.Width) + x]);
        }
    }

    [Fact]
    public void AWideFeather_CostsNoMoreThanANarrowOne()
    {
        var store = Store();
        var mask = HardDisc(store, new SizeI(600, 600), 300, 300, 200);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        Feather(mask, 1000, store);

        // By taps this is two thousand million mask reads, over half a minute on a fast machine.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }

    public static TheoryData<string> EveryModification => ["feather", "smooth", "expand", "contract", "border", "shape"];

    [Theory]
    [MemberData(nameof(EveryModification))]
    public async Task AModification_StopsWhenCancelled(string kind)
    {
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(300, 300, s => HardDisc(s, new SizeI(300, 300), 150, 150, 80));
        try
        {
            using var stop = new CancellationTokenSource();
            DocumentCommand command = kind switch
            {
                "feather" => new ModifySelectionCommand(new FeatherModification(10)),
                "smooth" => new ModifySelectionCommand(new SmoothModification(3)),
                "expand" => new ModifySelectionCommand(new ExpandModification(5)),
                "contract" => new ModifySelectionCommand(new ContractModification(5)),
                "border" => new ModifySelectionCommand(new BorderModification(5)),
                _ => new SetSelectionShapeCommand(
                    new RectangleShape(new RectD(50, 50, 100, 100)),
                    SelectionCombineMode.Replace,
                    featherRadius: 10
                ),
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                doc.ExecuteAsync(new CancelledOnceStartedCommand(command, stop), null, stop.Token)
            );
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Theory]
    [InlineData(1000.5)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NaN)]
    public async Task AFeatherBeyondTheLimit_FailsTyped(double radius)
    {
        var (engine, doc) = ModifyTestDoc.CreateWithSelection(64, 64, _ => MaskSurface.CreateUniform(new SizeI(64, 64), 255));
        try
        {
            DocumentCommand[] commands =
            [
                new ModifySelectionCommand(new FeatherModification(radius)),
                new SetSelectionShapeCommand(
                    new RectangleShape(new RectD(5, 5, 20, 20)),
                    SelectionCombineMode.Replace,
                    featherRadius: radius
                ),
            ];
            foreach (var command in commands)
            {
                var result = await doc.ExecuteAsync(command, null, TestContext.Current.CancellationToken);
                Assert.Equal(nameof(InvalidSelectionOperationException), result.Failure?.Code);
            }
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }
}
