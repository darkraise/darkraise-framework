using System.Collections.Immutable;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class RevisionTreeTests
{
    private static RasterLayer Raster(uint id, TileStore store) =>
        new(
            new LayerCommon(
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
            ),
            TileSurface.CreateUniform(new SizeI(512, 512), TileFormat.Bgra8, 0ul, store),
            new PointI(0, 0)
        );

    private static DocumentRevision Rev(TileStore store, params LayerNode[] children)
    {
        var root = GroupLayer.NewRoot(new SizeI(512, 512)).WithChildren(children.ToImmutableArray());
        return DocumentRevision.CreateInitial(
            new RevisionId(0),
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
    }

    [Fact]
    public void FindLayer_And_PathOf_LocateNestedNodes()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var inner = new GroupLayer(
            new LayerCommon(
                new LayerId(9),
                "G",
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
            ImmutableArray.Create<LayerNode>(Raster(2, store))
        );
        var rev = Rev(store, Raster(1, store), inner);
        Assert.Equal(new LayerId(2), rev.FindLayer(new LayerId(2))!.Id);
        // ToArray so xUnit compares structurally: ImmutableArray<int>.Equals is reference equality
        // on its backing array, which reports two equal-content instances as different.
        Assert.Equal(new[] { 1, 0 }, rev.PathOf(new LayerId(2))!.Value.Indices.ToArray());
        Assert.Null(rev.FindLayer(new LayerId(404)));
        Assert.Equal(4, rev.NodeCount); // root + L1 + G + L2
    }

    [Fact]
    public void CreateInitial_CarriesProfileDepthColorType()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var rev = Rev(store, Raster(1, store));
        Assert.Equal(ColorProfileId.SRgb, rev.Profile);
        Assert.Equal(ColorDepth.Bpc8, rev.Depth);
        Assert.Equal(DocumentColorType.Rgb, rev.ColorType);
    }

    [Fact]
    public void TreeOpsFind_ReachesANestedLayerAndItsGroup_AndNothingElse()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var inner = new GroupLayer(
            new LayerCommon(
                new LayerId(9),
                "G",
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
            ImmutableArray.Create<LayerNode>(Raster(2, store))
        );
        var rev = Rev(store, Raster(1, store), inner);

        Assert.Equal(new LayerId(2), TreeOps.Find(rev.Root, new LayerId(2))!.Id);
        Assert.IsType<GroupLayer>(TreeOps.Find(rev.Root, new LayerId(9)));
        Assert.Equal(new LayerId(1), TreeOps.Find(rev.Root, new LayerId(1))!.Id);
        Assert.Null(TreeOps.Find(rev.Root, new LayerId(404)));
    }
}
