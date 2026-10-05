using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// Buffer-backed mask fixtures for the combine/bounds probes. Each paints into a fresh store-backed
// surface via SurfaceWriter; the writer's After ref is left live so the returned mask stays valid
// (the local store is GC-reclaimed at test end — no cross-test residence leak).
file static class TestMasks
{
    public static MaskSurface HalfEdge(TileStore store, RectI domain, int seamX, bool fromLeft)
    {
        var src = MaskSurface.CreateUniform(new SizeI(domain.Width, domain.Height), 0);
        using var w = new SurfaceWriter(src.Surface, store);
        var span = w.GetTileSpan(new TileIndex(0, 0));
        for (int y = 0; y < domain.Height; y++)
        for (int x = 0; x < domain.Width; x++)
        {
            byte v;
            if (x == seamX - 1 || x == seamX)
                v = 128; // antialiased seam column: both edges half-cover, summing to full
            else if (fromLeft)
                v = x < seamX ? (byte)255 : (byte)0;
            else
                v = x >= seamX ? (byte)255 : (byte)0;
            span[(y * TileFormat.TileSize) + x] = v;
        }
        var completed = w.Complete(out var delta);
        delta.Dispose(); // release uniform pre-images; keep the After ref so the mask stays live
        return MaskSurface.FromSurface(completed);
    }

    public static MaskSurface Blob(TileStore store, SizeI size, RectI blob, byte value)
    {
        var src = MaskSurface.CreateUniform(size, 0);
        using var w = new SurfaceWriter(src.Surface, store);
        foreach (var tile in TileMath.TilesCovering(blob))
        {
            var span = w.GetTileSpan(tile);
            int tileX0 = tile.X * TileFormat.TileSize;
            int tileY0 = tile.Y * TileFormat.TileSize;
            for (int gy = blob.Y; gy < blob.Bottom; gy++)
            for (int gx = blob.X; gx < blob.Right; gx++)
            {
                int lx = gx - tileX0,
                    ly = gy - tileY0;
                if (lx >= 0 && lx < TileFormat.TileSize && ly >= 0 && ly < TileFormat.TileSize)
                    span[(ly * TileFormat.TileSize) + lx] = value;
            }
        }
        var completed = w.Complete(out var delta);
        delta.Dispose();
        return MaskSurface.FromSurface(completed);
    }

    public static MaskSurface SolidTile(
        TileStore store,
        SizeI size,
        byte value,
        out TileDeltaSet delta
    )
    {
        var src = MaskSurface.CreateUniform(size, 0);
        using var w = new SurfaceWriter(src.Surface, store);
        w.GetTileSpan(new TileIndex(0, 0)).Fill(value);
        return MaskSurface.FromSurface(w.Complete(out delta));
    }
}

public sealed class MaskCombineTests
{
    [Fact]
    public void Add_IsSaturating_AbuttingAaEdgesUnionToUniform255()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var domain = new RectI(0, 0, 8, 4);
        // Two AA half-covered edges meeting at x=4: each contributes 128 across the seam columns
        // (x=3, x=4); saturating add must read 255 across the join — no AA-seam dip.
        var left = TestMasks.HalfEdge(store, domain, seamX: 4, fromLeft: true);
        var right = TestMasks.HalfEdge(store, domain, seamX: 4, fromLeft: false);
        var union = MaskCombine.Combine(
            left,
            right,
            SelectionCombineMode.Add,
            domain,
            store,
            out var delta
        );
        using (var lease = union.Surface.ReadTile(new TileIndex(0, 0)))
        {
            Assert.Equal(255, lease.Pixels[3]); // pixel just left of the seam
            Assert.Equal(255, lease.Pixels[4]); // pixel just right of the seam
        }
        delta.ReleaseAfters();
        delta.Dispose();
    }

    [Fact]
    public void Intersect_And_Subtract_ObeyByteAlgebra()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var domain = new RectI(0, 0, 4, 4);
        var a = MaskSurface.CreateUniform(new SizeI(4, 4), 200);
        var b = MaskSurface.CreateUniform(new SizeI(4, 4), 120);

        var inter = MaskCombine.Combine(
            a,
            b,
            SelectionCombineMode.Intersect,
            domain,
            store,
            out var di
        );
        Assert.True(inter.Surface.TryGetUniform(new TileIndex(0, 0), out var i));
        Assert.Equal(120ul, i);
        di.ReleaseAfters();
        di.Dispose();

        var sub = MaskCombine.Combine(
            a,
            b,
            SelectionCombineMode.Subtract,
            domain,
            store,
            out var ds
        );
        Assert.True(sub.Surface.TryGetUniform(new TileIndex(0, 0), out var s));
        Assert.Equal(80ul, s);
        ds.ReleaseAfters();
        ds.Dispose();
    }

    [Fact]
    public void TightBounds_ReturnsExactExtent_OfOffOriginBlob()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var blob = new RectI(300, 260, 5, 5); // lands in tile (1,1) of a 512x512 mask
        var mask = TestMasks.Blob(store, new SizeI(512, 512), blob, 255);
        Assert.Equal(blob, MaskCombine.TightBounds(mask));
    }

    [Fact]
    public void TightBounds_OfAllZeroMask_IsEmpty()
    {
        var mask = MaskSurface.CreateUniform(new SizeI(512, 512), 0);
        var bounds = MaskCombine.TightBounds(mask);
        Assert.Equal(default, bounds);
        Assert.True(bounds.IsEmpty);
    }
}

public sealed class SelectionResidenceTests
{
    private static RasterLayer Background(TileSurface surface) =>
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

    [Fact]
    public void RevisionWithBufferBackedSelection_Release_ReturnsResidentBytesToBaseline()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var pool = store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        var mask = TestMasks.SolidTile(store, new SizeI(256, 256), 200, out var maskDelta);
        Assert.Equal(TileFormat.Alpha8.BytesPerTile, pool.ResidentBytes); // one live buffer tile

        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var content = TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0ul, store);
        var root = GroupLayer
            .NewRoot(new SizeI(256, 256))
            .WithChildren(ImmutableArray.Create<LayerNode>(Background(content)));
        var rev = new DocumentRevision(
            new RevisionId(0),
            new SizeI(256, 256),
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
        ); // ctor AddRefAll's the selection mask -> refcount 2

        maskDelta.ReleaseAfters(); // hand off the writer ref -> revision is sole owner (refcount 1)
        maskDelta.Dispose();
        Assert.Equal(TileFormat.Alpha8.BytesPerTile, pool.ResidentBytes); // still pinned by revision

        rev.Release(); // last owner drops -> tile frees
        Assert.Equal(0, pool.ResidentBytes);
    }
}
