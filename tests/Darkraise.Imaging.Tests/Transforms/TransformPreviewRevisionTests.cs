using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Transforms;

public sealed class TransformPreviewRevisionTests
{
    private const int T = TileFormat.TileSize;

    private static DocumentRevision Revision(TileStore store, SizeI canvas)
    {
        var layer = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "L1",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                1
            ),
            TileSurface.CreateUniform(canvas, TileFormat.Bgra8, 0xFF0000FFul, store),
            default
        );
        var root = GroupLayer.NewRoot(canvas).WithChildren(ImmutableArray.Create<LayerNode>(layer));
        return DocumentRevision.CreateInitial(
            new RevisionId(1),
            canvas,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    [Fact]
    public void ARevisionHoldsItsPreviewAndLetsGoOnRelease()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var baseline = Revision(store, new SizeI(T, T));
        var cache = new LevelTileCache(store);
        var preview = TransformPreview.ForLayers(
            baseline.CanvasSize,
            ImmutableHashSet.Create(new LayerId(1)),
            new RectD(0, 0, T, T),
            0,
            PreviewMap.Affine(Matrix3x2D.Translation(10, 0)),
            cache
        );

        var withPreview = baseline.WithTransformPreview(preview, new RevisionId(2), 2);
        preview.Release(); // the creator's reference
        cache.Release(); // the session's reference

        Assert.Same(preview, withPreview.TransformPreview);
        Assert.False(cache.IsFreed);

        withPreview.Release();

        Assert.True(cache.IsFreed);
        baseline.Release();
    }

    [Fact]
    public void WithDevelopDoesNotCarryThePreviewForward()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var baseline = Revision(store, new SizeI(T, T));
        var cache = new LevelTileCache(store);
        var preview = TransformPreview.ForLayers(
            baseline.CanvasSize,
            ImmutableHashSet.Create(new LayerId(1)),
            new RectD(0, 0, T, T),
            0,
            PreviewMap.Affine(Matrix3x2D.Identity),
            cache
        );
        var withPreview = baseline.WithTransformPreview(preview, new RevisionId(2), 2);
        preview.Release();
        cache.Release();

        var developed = withPreview.WithDevelop(
            new Darkraise.Imaging.Develop.DevelopState(
                new Darkraise.Imaging.Develop.EmbeddedSource(
                    ((RasterLayer)baseline.Root.Children[0]).Surface
                ),
                Darkraise.Imaging.Develop.DevelopParameters.Defaults,
                new LayerId(1),
                Darkraise.Imaging.Develop.DevelopState.CurrentSchemaVersion
            )
        );

        Assert.Null(developed.TransformPreview);
        developed.Release();
        withPreview.Release();
        baseline.Release();
    }

    [Theory]
    [InlineData(0, 0, 0, true)]
    [InlineData(0, 1, 0, true)]
    [InlineData(0, 0, 1, false)]
    [InlineData(1, 0, 0, true)]
    [InlineData(1, 1, 0, false)]
    [InlineData(2, 0, 0, true)]
    public void TouchesTileUsesTheRegionsImageAtEachLevel(int level, int tx, int ty, bool expected)
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        // Region (100, 100)-(300, 200) on a 1024² canvas: level-0 tiles (0,0) and (1,0) only.
        var preview = TransformPreview.ForLayers(
            new SizeI(1024, 1024),
            ImmutableHashSet.Create(new LayerId(1)),
            new RectD(100, 100, 200, 100),
            0,
            PreviewMap.Affine(Matrix3x2D.Identity),
            cache
        );
        try
        {
            Assert.Equal(expected, preview.TouchesTile(level, new TileIndex(tx, ty)));
        }
        finally
        {
            preview.Release();
            cache.Release();
        }
    }

    [Fact]
    public void TouchesTileRoundsTheRegionOutwardAtALevel()
    {
        var store = TileStore.CreateForTests(256L * 1024 * 1024);
        var cache = new LevelTileCache(store);
        // Right edge 2T + 1 halves to T + 0.5 at level 1, which reaches into level-1 tile (1,0).
        var preview = TransformPreview.ForLayers(
            new SizeI(1024, 1024),
            ImmutableHashSet.Create(new LayerId(1)),
            new RectD(0, 0, (2 * T) + 1, 1),
            0,
            PreviewMap.Affine(Matrix3x2D.Identity),
            cache
        );
        try
        {
            Assert.True(preview.TouchesTile(1, new TileIndex(1, 0)));
        }
        finally
        {
            preview.Release();
            cache.Release();
        }
    }
}
