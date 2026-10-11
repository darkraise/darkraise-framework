using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Tiles;

public sealed class SurfaceWriterTests
{
    private static (TileStore, TileSurface) Make(int px)
    {
        var store = TileStore.CreateForTests(2L * 1024 * 1024 * 1024);
        return (store, TileSurface.CreateUniform(new SizeI(px, px), TileFormat.Bgra8, 0ul, store));
    }

    [Fact]
    public void OneTileEdit_ClonesExactlyOneBuffer_SharesAllOtherPages()
    {
        var (store, source) = Make(16_384); // 64×64 tiles → 2×2 pages
        using var writer = new SurfaceWriter(source, store);
        writer.GetTileSpan(new TileIndex(3, 3))[0] = 0xFF;
        var result = writer.Complete(out var delta);
        Assert.Equal(1, delta.Count);
        Assert.Equal(new TileIndex(3, 3), delta.Deltas[0].Index);
        Assert.Equal(TileRefKind.InlineUniform, delta.Deltas[0].Before.Kind);
        Assert.Equal(TileRefKind.Buffer, delta.Deltas[0].After.Kind);
        Assert.Equal(1, store.Diagnostics.TileBuffersCloned);
        int sharedPages = 0;
        for (int i = 0; i < source.Pages.Length; i++)
            if (ReferenceEquals(source.Pages[i], result.Pages[i]))
                sharedPages++;
        Assert.Equal(source.Pages.Length - 1, sharedPages); // only the touched page was copied
        Assert.True(source.TryGetUniform(new TileIndex(3, 3), out _)); // old revision never mutated
        delta.Dispose();
    }

    [Fact]
    public void SecondTouchOfSameTile_DoesNotCloneAgain()
    {
        var (store, source) = Make(512);
        using var writer = new SurfaceWriter(source, store);
        writer.GetTileSpan(new TileIndex(0, 0))[0] = 1;
        writer.GetTileSpan(new TileIndex(0, 0))[1] = 2;
        writer.Complete(out var delta);
        Assert.Equal(1, delta.Count);
        Assert.Equal(1, store.Diagnostics.TileBuffersCloned);
        delta.Dispose();
    }

    [Fact]
    public void SetUniform_ProducesUniformRefWithoutBuffer()
    {
        var (store, source) = Make(512);
        using var writer = new SurfaceWriter(source, store);
        writer.SetUniform(new TileIndex(1, 1), 0xFFFFFFFFul);
        var result = writer.Complete(out var delta);
        Assert.True(result.TryGetUniform(new TileIndex(1, 1), out var v));
        Assert.Equal(0xFFFFFFFFul, v);
        Assert.Equal(0, store.Diagnostics.TileBuffersCloned);
        delta.Dispose();
    }

    [Fact]
    public void EditingSharedSurface_ClonesSealedBuffer_PreservingPreImage()
    {
        var (store, source) = Make(512);
        using var w1 = new SurfaceWriter(source, store);
        w1.GetTileSpan(new TileIndex(0, 0)).Fill(0xAA);
        var rev1 = w1.Complete(out var d1);
        using var w2 = new SurfaceWriter(rev1, store); // rev1's buffer is sealed
        w2.GetTileSpan(new TileIndex(0, 0)).Fill(0xBB);
        var rev2 = w2.Complete(out var d2);
        using var oldLease = rev1.ReadTile(new TileIndex(0, 0));
        using var newLease = rev2.ReadTile(new TileIndex(0, 0));
        Assert.Equal(0xAA, oldLease.Pixels[0]); // pre-image intact under COW
        Assert.Equal(0xBB, newLease.Pixels[0]);
        Assert.Equal(d2.Deltas[0].Before, rev1.GetRef(new TileIndex(0, 0)));
        d1.Dispose();
        d2.Dispose();
    }
}
