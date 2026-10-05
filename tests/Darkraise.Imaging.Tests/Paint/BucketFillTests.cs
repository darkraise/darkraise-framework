using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Commands;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

/// <summary>
/// The paint bucket (FR-TOOL-06). Its region is the magic wand's — same tolerance predicate, same flood
/// fill, same anti-aliasing pass, now shared through <c>RegionGrow</c> — so these tests are about the
/// three things that are the BUCKET's rather than the wand's: that the region reaches the fill, that a
/// 16-bit document scales its tolerance, and how the region combines with an existing selection.
/// </summary>
public sealed class BucketFillTests
{
    private const int T = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ulong Pack8(byte b, byte g, byte r, byte a) =>
        (ulong)b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    private static ulong Pack16(ushort b, ushort g, ushort r, ushort a) =>
        (ulong)b | ((ulong)g << 16) | ((ulong)r << 32) | ((ulong)a << 48);

    private static readonly ColorRgba Green = new(0, 255, 0, 255);

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static TileSurface PaintRect(
        TileStore store,
        TileSurface content,
        RectI rect,
        ulong packed
    )
    {
        using var w = new SurfaceWriter(content, store);
        int bpp = content.Format.BytesPerPixel;
        Span<byte> pixel = stackalloc byte[8];
        BitConverter.TryWriteBytes(pixel, packed);
        foreach (var tile in TileMath.TilesCovering(rect))
        {
            var span = w.GetTileSpan(tile);
            int tx0 = tile.X * T,
                ty0 = tile.Y * T;
            var overlap = RectI.Intersect(rect, new RectI(tx0, ty0, T, T));
            for (int gy = overlap.Y; gy < overlap.Bottom; gy++)
            for (int gx = overlap.X; gx < overlap.Right; gx++)
                pixel[..bpp].CopyTo(span.Slice((((gy - ty0) * T) + (gx - tx0)) * bpp, bpp));
        }
        var result = w.Complete(out var delta);
        delta.Dispose();
        return result;
    }

    /// <summary>
    /// A background split by a barrier into two islands of the SAME colour, plus a near-background
    /// patch inside the left island. That single fixture discriminates all three of contiguity
    /// (does the right island fill?), tolerance (does the near patch fill?) and region-reaches-fill.
    /// </summary>
    private static (EngineRuntime Engine, Document Doc, LayerId Layer) TwoIslands(
        ColorDepth depth,
        MaskSurface? selection = null,
        EngineRuntime? engine = null
    )
    {
        engine ??= NewEngine();
        var size = new SizeI(16, 8);
        var format = ColorMapping.ToTileFormat(depth);
        bool is16 = depth == ColorDepth.Bpc16;

        // Background red; barrier blue at x in [7,9); a near-red patch at x in [4,6).
        ulong background = is16 ? Pack16(0, 0, 65535, 65535) : Pack8(0, 0, 255, 255);
        ulong barrier = is16 ? Pack16(65535, 0, 0, 65535) : Pack8(255, 0, 0, 255);
        // 20 levels away at 8-bit, and the SAME perceptual distance at 16-bit (20 × 257).
        ulong nearBackground = is16
            ? Pack16(0, 0, (ushort)(65535 - (20 * 257)), 65535)
            : Pack8(0, 0, 235, 255);

        var content = TileSurface.CreateUniform(size, format, background, engine.Store);
        content = PaintRect(engine.Store, content, new RectI(7, 0, 2, 8), barrier);
        content = PaintRect(engine.Store, content, new RectI(4, 0, 2, 8), nearBackground);

        var layerId = new LayerId(1);
        var layer = new RasterLayer(
            new LayerCommon(
                layerId,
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
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            depth,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection is null
                ? DocumentSelection.Empty
                : new DocumentSelection(SelectionState.FromMask(selection, 1), null, null),
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0), layerId);
    }

    /// <summary>Coverage that ramps across x, so many pixels are PARTIALLY selected — which is where
    /// min and multiplication would disagree.</summary>
    private static MaskSurface Ramp(SizeI size, TileStore store)
    {
        var baseSurface = TileSurface.CreateUniform(size, TileFormat.Alpha8, 0ul, store);
        using var writer = new SurfaceWriter(baseSurface, store);
        var span = writer.GetTileSpan(new TileIndex(0, 0));
        span.Clear();
        for (int y = 0; y < size.Height; y++)
        for (int x = 0; x < size.Width; x++)
            span[(y * T) + x] = (byte)Math.Min(255, x * 17);
        var mask = MaskSurface.FromSurface(writer.Complete(out var delta));
        delta.Dispose();
        return mask;
    }

    private static (int B, int G, int R, int A) ReadPixel(Document doc, LayerId id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / T, y / T));
        int i = (((y % T) * T) + (x % T)) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    private static BucketFillCommand Bucket(
        LayerId layer,
        int seedX,
        byte tolerance,
        bool contiguous = true,
        bool sampleAllLayers = false,
        bool antiAlias = false
    ) =>
        new(
            layer,
            new PointI(seedX, 4),
            tolerance,
            contiguous,
            sampleAllLayers,
            antiAlias,
            Green,
            1f
        );

    [Fact]
    public async Task AContiguousFillStopsAtTheBarrier()
    {
        var (engine, doc, layer) = TwoIslands(ColorDepth.Bpc8);
        await using var _ = engine;

        var result = await doc.ExecuteAsync(Bucket(layer, seedX: 1, tolerance: 0), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal((0, 255, 0, 255), ReadPixel(doc, layer, 1, 4)); // seeded island: filled
        Assert.Equal((255, 0, 0, 255), ReadPixel(doc, layer, 7, 4)); // barrier: untouched
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, layer, 12, 4)); // island across it: untouched
    }

    [Fact]
    public async Task ANonContiguousFillCrossesTheBarrier()
    {
        var (engine, doc, layer) = TwoIslands(ColorDepth.Bpc8);
        await using var _ = engine;

        var result = await doc.ExecuteAsync(
            Bucket(layer, seedX: 1, tolerance: 0, contiguous: false),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal((0, 255, 0, 255), ReadPixel(doc, layer, 1, 4));
        Assert.Equal((255, 0, 0, 255), ReadPixel(doc, layer, 7, 4)); // still not the barrier's colour
        Assert.Equal((0, 255, 0, 255), ReadPixel(doc, layer, 12, 4)); // the far island DID fill
    }

    [Fact]
    public async Task ToleranceDecidesWhetherTheNearPatchIsIncluded()
    {
        var (engineTight, tight, layerA) = TwoIslands(ColorDepth.Bpc8);
        await using var _ = engineTight;
        var (engineLoose, loose, layerB) = TwoIslands(ColorDepth.Bpc8);
        await using var __ = engineLoose;

        Assert.True(
            (await tight.ExecuteAsync(Bucket(layerA, 1, tolerance: 0), null, Ct)).Succeeded
        );
        Assert.True(
            (await loose.ExecuteAsync(Bucket(layerB, 1, tolerance: 40), null, Ct)).Succeeded
        );

        // 20 levels away from the seed: outside a tolerance of 0, inside one of 40.
        Assert.Equal((0, 0, 235, 255), ReadPixel(tight, layerA, 4, 4));
        Assert.Equal((0, 255, 0, 255), ReadPixel(loose, layerB, 4, 4));
    }

    /// <summary>
    /// The conversion <c>RegionGrow</c> deliberately does NOT do: a 0..255 tolerance has to be scaled to
    /// the document's own depth by the caller. Without <c>× 257</c> a 16-bit document compares a
    /// tolerance of 40 against differences of 5140, the near patch falls outside, and the bucket reads
    /// as a tool that simply does not work on 16-bit pictures.
    /// </summary>
    [Fact]
    public async Task TheSameToleranceReachesTheSamePixelsAtSixteenBits()
    {
        var (engine, doc, layer) = TwoIslands(ColorDepth.Bpc16);
        await using var _ = engine;

        var result = await doc.ExecuteAsync(Bucket(layer, 1, tolerance: 40), null, Ct);

        Assert.True(result.Succeeded);
        var patch = ReadPixel16(doc, layer, 4, 4);
        Assert.Equal((0, 65535, 0, 65535), patch);
    }

    private static (int B, int G, int R, int A) ReadPixel16(Document doc, LayerId id, int x, int y)
    {
        var layer = (RasterLayer)doc.CurrentRevision.FindLayer(id)!;
        using var lease = layer.Surface.ReadTile(new TileIndex(x / T, y / T));
        var p = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(lease.Pixels);
        int i = (((y % T) * T) + (x % T)) * 4;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    /// <summary>
    /// The assertion <c>RasterFill</c>'s <c>Math.Min</c> exists for. Two routes to the same picture:
    /// click the bucket inside a selection, or intersect the wand's region into that selection and then
    /// fill it. They must agree EVERYWHERE, and the ramp mask makes most pixels partially selected —
    /// which is exactly where combining by multiplication instead of by minimum would diverge
    /// (128 · 128 / 255 = 64 against min = 128).
    /// </summary>
    [Fact]
    public async Task ABucketInsideASelectionEqualsWandIntersectThenFill()
    {
        var bucketEngine = NewEngine();
        await using var _ = bucketEngine;
        var (_, viaBucket, layerA) = TwoIslands(
            ColorDepth.Bpc8,
            Ramp(new SizeI(16, 8), bucketEngine.Store),
            bucketEngine
        );

        var wandEngine = NewEngine();
        await using var __ = wandEngine;
        var (_, viaWand, layerB) = TwoIslands(
            ColorDepth.Bpc8,
            Ramp(new SizeI(16, 8), wandEngine.Store),
            wandEngine
        );

        Assert.True(
            (
                await viaBucket.ExecuteAsync(
                    Bucket(layerA, 1, tolerance: 40, antiAlias: true),
                    null,
                    Ct
                )
            ).Succeeded
        );

        Assert.True(
            (
                await viaWand.ExecuteAsync(
                    new WandSelectCommand(
                        new PointI(1, 4),
                        tolerance: 40,
                        contiguous: true,
                        sampleAllLayers: false,
                        antiAlias: true,
                        SelectionCombineMode.Intersect,
                        layerB
                    ),
                    null,
                    Ct
                )
            ).Succeeded
        );
        Assert.True(
            (
                await viaWand.ExecuteAsync(new FillSelectionCommand(layerB, Green, 1f), null, Ct)
            ).Succeeded
        );

        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 16; x++)
            Assert.Equal(ReadPixel(viaWand, layerB, x, y), ReadPixel(viaBucket, layerA, x, y));

        // ...and the fixture has to discriminate: something partially selected must actually be
        // partial, or both routes could agree on "nothing happened".
        var partial = ReadPixel(viaBucket, layerA, 3, 4);
        Assert.InRange(partial.G, 1, 254);
    }

    /// <summary>
    /// "Sample All Layers" grows over the COMPOSITE rather than the target layer — that is
    /// <c>CompositeWandSource</c>, already written for the wand — while the fill still lands on the
    /// named layer. With a single layer the two sources agree, which is what makes this a wiring
    /// assertion rather than a behavioural one.
    /// </summary>
    [Fact]
    public async Task SamplingAllLayersGrowsOverTheCompositeAndFillsTheNamedLayer()
    {
        var (engine, doc, layer) = TwoIslands(ColorDepth.Bpc8);
        await using var _ = engine;

        var result = await doc.ExecuteAsync(
            Bucket(layer, 1, tolerance: 0, sampleAllLayers: true),
            null,
            Ct
        );

        Assert.True(result.Succeeded);
        Assert.Equal((0, 255, 0, 255), ReadPixel(doc, layer, 1, 4));
        Assert.Equal((0, 0, 255, 255), ReadPixel(doc, layer, 12, 4));
    }
}
