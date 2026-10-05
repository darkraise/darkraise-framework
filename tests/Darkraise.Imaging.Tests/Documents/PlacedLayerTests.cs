using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using EngineRectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Documents;

// FR-DOC-12 (doc 08 §Per-type transform application): a placed layer keeps its SOURCE pixels plus an
// affine placement matrix, so every transform composes into the matrix instead of resampling. The
// acceptance case — 10%, commit, 100%, commit — is exactly the shape that passes for the wrong reason, so
// the fixture is deliberately hostile: a high-frequency 64x600 source (three tile bands; a flat image
// survives unlimited resampling loss unchanged), the composed matrix asserted separately from the pixels,
// and the source surface INSTANCE asserted unchanged so a destructive implementation cannot hide behind a
// lucky comparison.
public sealed class PlacedLayerTests
{
    private const int T = TileFormat.TileSize;
    private static readonly SizeI Tall = new(64, 600);
    private static readonly long TileBytes = TileFormat.Bgra8.BytesPerTile;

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

    // A real, buffer-backed source surface carrying `bgra`. Every tile is materialized, so the pool's
    // resident bytes are a usable ownership signal.
    private static TileSurface BuildSource(
        TileStore store,
        SizeI size,
        byte[] bgra,
        out TileDeltaSet delta
    )
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        for (int ty = 0; ty < baseSurface.TilesY; ty++)
        for (int tx = 0; tx < baseSurface.TilesX; tx++)
        {
            var span = writer.GetTileSpan(new TileIndex(tx, ty));
            span.Clear();
            for (int py = 0; py < T; py++)
            for (int px = 0; px < T; px++)
            {
                int x = tx * T + px,
                    y = ty * T + py;
                if (x >= size.Width || y >= size.Height)
                    continue;
                int s = ((y * size.Width) + x) * 4;
                int d = ((py * T) + px) * 4;
                span[d] = bgra[s];
                span[d + 1] = bgra[s + 1];
                span[d + 2] = bgra[s + 2];
                span[d + 3] = bgra[s + 3];
            }
        }
        return writer.Complete(out delta);
    }

    // The C1 ownership handoff: drop the writer's transient rent AFTER the adopting revision has AddRef'd,
    // leaving the revision sole owner (TestDocs.PaintOneTile does the same).
    private static void HandOff(TileDeltaSet delta)
    {
        delta.ReleaseAfters();
        delta.Dispose();
    }

    private static PlacedLayer Placed(uint id, TileSurface source, Matrix3x2D transform) =>
        new(Common(id), new PlacedContent { Source = source, Transform = transform });

    private static DocumentRevision Revision(SizeI canvas, params LayerNode[] layers) =>
        new(
            new RevisionId(0),
            canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create(layers)),
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            DocumentSelection.Empty,
            null,
            0
        );

    private static Document DocWith(
        EngineRuntime engine,
        SizeI canvas,
        params LayerNode[] layers
    ) => new(engine, DocumentId.New(), Revision(canvas, layers));

    private static TransformDescriptor Layers(params uint[] ids)
    {
        var b = ImmutableArray.CreateBuilder<LayerId>(ids.Length);
        foreach (var id in ids)
            b.Add(new LayerId(id));
        return new TransformDescriptor { Target = TransformTarget.Layers(b.ToImmutable()) };
    }

    private static async Task CommitAffineAsync(Document doc, uint id, Matrix3x2D matrix)
    {
        using var session = doc.BeginTransform(Layers(id));
        session.Update(InteractiveInput.AffineMatrix(matrix));
        await session.CommitAsync(Ct);
    }

    private static PlacedLayer PlacedOf(Document doc, uint id) =>
        (PlacedLayer)doc.CurrentRevision.FindLayer(new LayerId(id))!;

    private static byte[] RenderBgra(Document doc, SizeI size)
    {
        var buffer = RenderProbe.RenderRegion(
            doc,
            new EngineRectI(0, 0, size.Width, size.Height),
            ct: Ct
        );
        var data = new byte[size.Width * size.Height * 4];
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
        {
            int o = ((y * size.Width) + x) * 4;
            data[o] = (byte)buffer.SampleAt(x, y, 2); // B
            data[o + 1] = (byte)buffer.SampleAt(x, y, 1); // G
            data[o + 2] = (byte)buffer.SampleAt(x, y, 0); // R
            data[o + 3] = (byte)buffer.SampleAt(x, y, 3); // A
        }
        return data;
    }

    // ── The placed layer renders at all (it rendered nothing before this task) ────────────────────

    [Fact]
    public async Task PlacedLayer_AtIdentity_CompositesItsSourcePixelsExactly()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 11);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var doc = DocWith(engine, Tall, Placed(1, source, Matrix3x2D.Identity));
        HandOff(delta);

        ImageAssert.PixelExact(pixels, RenderBgra(doc, Tall), Tall);
    }

    [Fact]
    public async Task PlacedLayer_UnderANonIdentityMatrix_CompositesAtTheMappedPosition()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 5);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var canvas = new SizeI(96, 640);
        var doc = DocWith(engine, canvas, Placed(1, source, Matrix3x2D.Translation(16, 20)));
        HandOff(delta);

        // Whole-canvas expectation: the source shifted by (16,20), fully transparent everywhere else. A
        // renderer that ignored the matrix would place the pixels at the origin and fail on both counts.
        var expected = new byte[canvas.Width * canvas.Height * 4];
        for (int y = 0; y < Tall.Height; y++)
        for (int x = 0; x < Tall.Width; x++)
        {
            int s = ((y * Tall.Width) + x) * 4;
            int d = (((y + 20) * canvas.Width) + x + 16) * 4;
            expected[d] = pixels[s];
            expected[d + 1] = pixels[s + 1];
            expected[d + 2] = pixels[s + 2];
            expected[d + 3] = pixels[s + 3];
        }

        ImageAssert.PixelExact(expected, RenderBgra(doc, canvas), canvas);
    }

    [Fact]
    public async Task PlacedLayer_WithNoSource_StillCompositesAsNothing()
    {
        await using var engine = NewEngine();
        var canvas = new SizeI(64, 64);
        var doc = DocWith(engine, canvas, new PlacedLayer(Common(1), PlacedContent.Empty));

        byte[] rendered = RenderBgra(doc, canvas);
        Assert.All(rendered, b => Assert.Equal(0, b));
    }

    // Every other rendering assertion here lands on the degenerate single-tap case — identity or an integer
    // translation, where the kernel collapses to (…, 0, 1, 0, …) and widen stays 1. This one pins the
    // minified regime the Lanczos3 upgrade and the widen-scaled weight arrays exist to serve, structurally
    // rather than against a golden.
    //
    // The bound is derived rather than observed. At 0.1 the content occupies device [0, 6.4) x [0, 60); the
    // filter upgrades to Lanczos3 (radius 3) and widen is 10, so a device pixel samples source
    // [10p + 5 - 30, 10p + 5 + 30]. That reaches the 64x600 source only for x <= 8 and y <= 62, and every
    // tap outside the source contributes nothing, so coverage cannot escape those columns and rows.
    [Fact]
    public async Task PlacedLayer_Minified_RendersInsideItsMinifiedFootprint()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 21);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var doc = DocWith(engine, Tall, Placed(1, source, Matrix3x2D.Scale(0.1, 0.1)));
        HandOff(delta);

        byte[] rendered = RenderBgra(doc, Tall);
        byte Alpha(int x, int y) => rendered[(((y * Tall.Width) + x) * 4) + 3];

        // Renders SOMETHING, along the whole length of the minified strip rather than at one point.
        Assert.NotEqual(0, Alpha(0, 0));
        Assert.NotEqual(0, Alpha(2, 30));
        Assert.NotEqual(0, Alpha(5, 59));

        // …and only there: an unminified render would cover the full 64x600 canvas.
        for (int y = 0; y < Tall.Height; y++)
        for (int x = 0; x < Tall.Width; x++)
            if (Alpha(x, y) != 0 && (x >= 10 || y >= 64))
                Assert.Fail($"covered pixel ({x},{y}) lies outside the minified footprint");
    }

    // ── FR-DOC-12 acceptance ──────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task FreeTransform_ScaleToTenPercentAndBack_IsIdentityAndPixelIdenticalToTheSource()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 11);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var doc = DocWith(engine, Tall, Placed(1, source, Matrix3x2D.Identity));
        HandOff(delta);

        await CommitAffineAsync(doc, 1, Matrix3x2D.Scale(0.1, 0.1));

        var minified = PlacedOf(doc, 1);
        Assert.Equal(Matrix3x2D.Scale(0.1, 0.1), minified.Content.Transform);
        Assert.Same(source, minified.Content.Source);
        // The 10% state genuinely renders minified: (32,300) is far outside the 6.4x60 footprint. Without
        // this, an implementation that ignored the matrix and always drew the source would pass the
        // round-trip below.
        byte[] atTenPercent = RenderBgra(doc, Tall);
        Assert.Equal(0, atTenPercent[(((300 * Tall.Width) + 32) * 4) + 3]);

        await CommitAffineAsync(doc, 1, Matrix3x2D.Scale(10, 10));

        var restored = PlacedOf(doc, 1);
        // The composed matrix, asserted separately from the pixels: 10 x 0.1 is exactly 1.0 in IEEE754,
        // so this is an exact equality, not a tolerance.
        Assert.Equal(Matrix3x2D.Identity, restored.Content.Transform);
        // The source surface was never resampled — same instance, two commits later.
        Assert.Same(source, restored.Content.Source);
        ImageAssert.PixelExact(pixels, RenderBgra(doc, Tall), Tall);
    }

    [Fact]
    public async Task FreeTransform_OnAPlacedLayer_ComposesTheMatrix_AndPassesTheSourceThrough()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 3);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var placement = Matrix3x2D.Translation(12, 34);
        var doc = DocWith(engine, Tall, Placed(1, source, placement));
        HandOff(delta);

        var rotate = Matrix3x2D.Rotation(0.3);
        await CommitAffineAsync(doc, 1, rotate);

        var after = PlacedOf(doc, 1);
        // Composition order matches the text/shape adapters: the canvas-space affine lands AFTER the
        // content's own placement.
        Assert.Equal(rotate * placement, after.Content.Transform);
        Assert.Same(source, after.Content.Source);
    }

    // ── Ownership: the revision pins the source, releasing frees it ───────────────────────────────

    [Fact]
    public async Task Revision_PinsThePlacedSource_AndFreesItOnRelease()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 7);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        long sourceBytes = 3 * TileBytes; // 64x600 -> one tile column, three tile rows
        Assert.Equal(sourceBytes, pool.ResidentBytes);

        var revision = Revision(Tall, Placed(1, source, Matrix3x2D.Identity));
        HandOff(delta);
        // Without PlacedLayer.AddRefSurfaces the handoff above drops the last reference and the revision
        // is left rendering freed tiles: this reads 0.
        Assert.Equal(sourceBytes, pool.ResidentBytes);

        revision.Release();
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task LinkedLayer_PinsItsPlacedSource_AndFreesItOnRelease()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 8);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);

        var linked = new LinkedLayer(
            Common(1),
            new PlacedContent { Source = source },
            @"C:\refs\logo.png"
        );
        var revision = Revision(Tall, linked);
        HandOff(delta);
        Assert.Equal(3 * TileBytes, pool.ResidentBytes);

        revision.Release();
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task LinkedLayer_Transformed_StaysLinked_AndComposesLikeAPlacedLayer()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(Tall.Width, Tall.Height, seed: 9);
        var source = BuildSource(engine.Store, Tall, pixels, out var delta);
        var linked = new LinkedLayer(
            Common(1),
            new PlacedContent { Source = source },
            @"C:\refs\logo.png"
        );
        var doc = DocWith(engine, Tall, linked);
        HandOff(delta);

        await CommitAffineAsync(doc, 1, Matrix3x2D.Scale(0.5, 0.5));

        var after = Assert.IsType<LinkedLayer>(doc.CurrentRevision.FindLayer(new LayerId(1)));
        Assert.Equal(@"C:\refs\logo.png", after.LinkPath);
        Assert.Equal(Matrix3x2D.Scale(0.5, 0.5), after.Content.Transform);
        Assert.Same(source, after.Content.Source);
    }
}
