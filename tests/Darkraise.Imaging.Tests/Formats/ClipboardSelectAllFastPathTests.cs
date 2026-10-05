using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

/// <summary>
/// Select All + Copy used to route through FloatingPixels.Lift, allocating a bounds-sized pixel surface
/// and a bounds-sized coverage mask to weight every pixel by a coverage of 255 — about 96 MB plus 24 MB
/// transient on a 24 MP document, for arithmetic that is the identity. It now reads the region straight
/// off the layer when MaskCoverage.IsUniformlyOpaque holds.
///
/// <para>
/// The risk this file exists to close is a fast path that is FASTER BUT DIFFERENT. Each case therefore
/// compares the two paths against each other on one document rather than against hand-written expected
/// values: the same canvas is copied twice, once under a fully opaque selection (fast) and once under a
/// selection dented to 254 in one corner (slow), and every pixel outside that corner must agree.
/// </para>
/// </summary>
public sealed class ClipboardSelectAllFastPathTests
{
    private const int T = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ulong Pack(byte b, byte g, byte r, byte a) =>
        b | ((ulong)g << 8) | ((ulong)r << 16) | ((ulong)a << 24);

    private static TileSurface DecodeDibV5(ClipboardPayload payload, TileStore store)
    {
        var (surface, _) = DibV5.Decode(payload.DibV5.Span, store, legacy: false);
        return surface;
    }

    private static (int B, int G, int R, int A) At(TileSurface surface, int x, int y)
    {
        using var lease = surface.ReadTile(new TileIndex(0, 0));
        int i = (y * T + x) * 4;
        var p = lease.Pixels;
        return (p[i], p[i + 1], p[i + 2], p[i + 3]);
    }

    [Fact]
    public async Task Copy_UnderAFullyOpaqueSelection_MatchesTheCoverageWeightedPathEverywhere()
    {
        var fast = await CopyAsync(ClipboardScope.ActiveLayerInSelection, cornerCoverage: 255);
        var slow = await CopyAsync(ClipboardScope.ActiveLayerInSelection, cornerCoverage: 254);

        AssertAgreeExceptTheDentedCorner(fast, slow);
    }

    [Fact]
    public async Task CopyMerged_UnderAFullyOpaqueSelection_MatchesTheCoverageWeightedPathEverywhere()
    {
        // The merged scope skips a different piece of work than the active-layer scope — the per-pixel
        // WeightByCoverage loop over an already-composited buffer, rather than the lift — so it needs its
        // own comparison even though it turns on the same predicate.
        var fast = await CopyAsync(ClipboardScope.MergedInSelection, cornerCoverage: 255);
        var slow = await CopyAsync(ClipboardScope.MergedInSelection, cornerCoverage: 254);

        AssertAgreeExceptTheDentedCorner(fast, slow);
    }

    /// <summary>
    /// The one place the two paths could legitimately have diverged, pinned so nobody has to rediscover
    /// it: Lift leaves a fully transparent source pixel at zeroes, while a direct read carries the
    /// source's own colour bytes under a zero alpha. Invisible in PNG and DIBv5, but the legacy CF_DIB
    /// form has no alpha channel, so another program pasting from it would see the difference. Both are
    /// cleared now, by one pass at the codec's single exit — see the no-selection case below for why that
    /// moved from being the fast path's own concern to being an invariant of every copy.
    /// </summary>
    [Fact]
    public async Task Copy_UnderAFullyOpaqueSelection_StillClearsATransparentButColouredPixel()
    {
        var fast = await CopyAsync(ClipboardScope.ActiveLayerInSelection, cornerCoverage: 255);

        Assert.Equal((0, 0, 0, 0), At(fast.Decoded, 2, 3)); // the source there is (40,50,60, a=0)
        Assert.Equal((90, 80, 70, 255), At(fast.Decoded, 1, 1)); // its opaque neighbours are untouched
    }

    /// <summary>
    /// Anti-vacuity for the whole change: every assertion above passes just as well against the old
    /// unconditional lift, because they assert the fast path is CORRECT, not that it is taken. This one
    /// fails if the predicate is never consulted, if its call site is wrong, or if someone later reverts
    /// to lifting unconditionally — the lift allocates a canvas-sized pixel surface plus a canvas-sized
    /// Alpha8 mask, and on a 1024x1024 canvas that is about 5 MB the fast path never touches. Measured as
    /// a DIFFERENCE between the two paths on the same document, so the encoders' own allocations — which
    /// dominate both arms and vary with the WIC build — cancel out instead of setting a brittle ceiling.
    /// </summary>
    [Fact]
    public async Task Copy_UnderAFullyOpaqueSelection_SkipsTheLiftsAllocations()
    {
        const long oneMegabyte = 1024 * 1024;
        await CopyLargeAsync(cornerCoverage: 254); // warm the JIT and any first-call caches

        long before = GC.GetAllocatedBytesForCurrentThread();
        await CopyLargeAsync(cornerCoverage: 254);
        long slow = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        await CopyLargeAsync(cornerCoverage: 255);
        long fast = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(
            slow - fast > oneMegabyte,
            $"the opaque-selection copy allocated {fast / 1024} KB against the weighted path's "
                + $"{slow / 1024} KB — the lift's buffers are still being allocated"
        );
    }

    /// <summary>
    /// The behaviour question the fast path's own review left open, decided in v0.10b: a clipboard buffer
    /// NEVER carries colour beneath a zero alpha, on every path.
    ///
    /// <para>
    /// It was split by implementation accident rather than by any rule. <c>Lift</c> zeroes a fully
    /// transparent pixel, so the coverage-weighted copy cleared; a direct read does not, so the
    /// NO-SELECTION copy carried the layer's own hidden colour. The engine stores STRAIGHT alpha, so
    /// those bytes are real and routinely non-zero — a PNG decoded from another tool carries them, and
    /// so does anything erased by driving alpha down.
    /// </para>
    ///
    /// <para>
    /// Clearing is the direction that cannot surprise anyone. PNG and DIBv5 ignore the bytes either way,
    /// but the legacy <c>CF_DIB</c> form has no alpha channel, so carrying them pastes content the person
    /// erased back into another program as visible colour. That is the same reason
    /// <c>WeightByCoverage</c> already clears a zero-coverage pixel outright instead of merely making it
    /// transparent.
    /// </para>
    /// </summary>
    [Theory]
    [InlineData(ClipboardScope.ActiveLayerInSelection)]
    [InlineData(ClipboardScope.MergedInSelection)]
    public async Task Copy_WithNoSelectionAtAll_AlsoClearsATransparentButColouredPixel(
        ClipboardScope scope
    )
    {
        var copied = await CopyAsync(scope, cornerCoverage: 255, selected: false);

        // (2,3) is transparent-but-coloured on the named layer. Merged composites an OPAQUE layer below
        // it, so only the active-layer scope can see through to a zero alpha there — the merged arm
        // asserts the composite is unchanged by the clearing pass rather than that it clears anything.
        Assert.Equal(
            scope == ClipboardScope.ActiveLayerInSelection ? (0, 0, 0, 0) : (9, 19, 29, 255),
            At(copied.Decoded, 2, 3)
        );
        Assert.Equal((90, 80, 70, 255), At(copied.Decoded, 1, 1));
    }

    private static void AssertAgreeExceptTheDentedCorner(Copied fast, Copied slow)
    {
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            if (x == 7 && y == 7)
                continue; // the dent itself: 254 coverage weights the alpha there, 255 does not
            Assert.Equal(At(slow.Decoded, x, y), At(fast.Decoded, x, y));
        }
        // ...and the dent is a real difference, so the comparison above is not comparing two identical
        // runs of the same path.
        Assert.NotEqual(At(slow.Decoded, 7, 7), At(fast.Decoded, 7, 7));
    }

    private sealed record Copied(TileSurface Decoded, TileStore Store);

    private static async Task<Copied> CopyAsync(
        ClipboardScope scope,
        byte cornerCoverage,
        bool selected = true
    )
    {
        var (store, revision) = Doc(new SizeI(8, 8), cornerCoverage, selected);
        var codec = new ClipboardCodec(new WicFactory(), store);
        var payload = await codec.EncodeAsync(revision, scope, new LayerId(1), Ct);
        return new Copied(DecodeDibV5(payload, store), store);
    }

    private static async Task CopyLargeAsync(byte cornerCoverage)
    {
        var (store, revision) = Doc(new SizeI(1024, 1024), cornerCoverage);
        var codec = new ClipboardCodec(new WicFactory(), store);
        await codec.EncodeAsync(
            revision,
            ClipboardScope.ActiveLayerInSelection,
            new LayerId(1),
            Ct
        );
    }

    // One opaque background layer and one named raster layer above it whose pixels vary per position,
    // including a transparent-but-coloured pixel at (2,3). The selection covers the whole canvas at 255
    // except its bottom-right corner pixel, which carries `cornerCoverage`: pass 255 and the mask is
    // uniformly opaque (fast path), pass 254 and the tile holding it is not (today's path).
    private static (TileStore Store, DocumentRevision Revision) Doc(
        SizeI size,
        byte cornerCoverage,
        bool selected = true
    )
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var below = TileSurface.CreateUniform(size, TileFormat.Bgra8, Pack(9, 19, 29, 255), store);

        var pixelsBase = TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, store);
        TileSurface pixels;
        using (var writer = new SurfaceWriter(pixelsBase, store))
        {
            var (tilesX, tilesY) = TileMath.TileCount(size);
            for (int ty = 0; ty < tilesY; ty++)
            for (int tx = 0; tx < tilesX; tx++)
            {
                var span = writer.GetTileSpan(new TileIndex(tx, ty));
                span.Clear();
                int w = Math.Min(T, size.Width - (tx * T));
                int h = Math.Min(T, size.Height - (ty * T));
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = ((y * T) + x) * 4;
                    span[i] = (byte)(70 + (x * 10));
                    span[i + 1] = (byte)(60 + (y * 10));
                    span[i + 2] = (byte)(50 + (x * 3) + (y * 7));
                    span[i + 3] = 255;
                }
                if (tx == 0 && ty == 0)
                {
                    // (2,3): coloured, but fully transparent.
                    int i = ((3 * T) + 2) * 4;
                    span[i] = 40;
                    span[i + 1] = 50;
                    span[i + 2] = 60;
                    span[i + 3] = 0;
                    // (1,1): a fixed opaque neighbour the clearing case can name.
                    int j = ((1 * T) + 1) * 4;
                    span[j] = 90;
                    span[j + 1] = 80;
                    span[j + 2] = 70;
                    span[j + 3] = 255;
                }
            }
            pixels = writer.Complete(out var pixelsDelta);
            pixelsDelta.Dispose();
        }

        var root = GroupLayer
            .NewRoot(size)
            .WithChildren(
                ImmutableArray.Create<LayerNode>(
                    new RasterLayer(TestDocs.Common(2, "Below"), below, new PointI(0, 0)),
                    new RasterLayer(TestDocs.Common(1, "Named"), pixels, new PointI(0, 0))
                )
            );

        var maskBase = TileSurface.CreateUniform(size, TileFormat.Alpha8, 255ul, store);
        MaskSurface mask;
        if (cornerCoverage == 255)
            mask = MaskSurface.FromSurface(maskBase);
        else
        {
            using var writer = new SurfaceWriter(maskBase, store);
            var (tilesX, tilesY) = TileMath.TileCount(size);
            var span = writer.GetTileSpan(new TileIndex(tilesX - 1, tilesY - 1));
            span.Fill(255);
            int lastX = (size.Width - 1) % T,
                lastY = (size.Height - 1) % T;
            span[(lastY * T) + lastX] = cornerCoverage;
            mask = MaskSurface.FromSurface(writer.Complete(out var maskDelta));
            maskDelta.Dispose();
        }

        var revision = new DocumentRevision(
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
            selected
                ? new DocumentSelection(SelectionState.FromMask(mask, 1), null, null)
                : new DocumentSelection(SelectionState.None, null, null),
            null,
            0
        );
        return (store, revision);
    }
}
