using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class GroupCommandsTests
{
    private static RasterLayer NewRaster(LayerId id) =>
        new(
            new LayerCommon(
                id,
                "L",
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
            TileSurface.CreateUniform(new SizeI(128, 128), TileFormat.Bgra8, 0ul),
            new PointI(0, 0)
        );

    private static async Task<(Document doc, LayerId a, LayerId b)> TwoLayerDoc()
    {
        var e = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await e.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var a = doc.CurrentRevision.Root.Children[0].Id;
        var b = new LayerId(20);
        await doc.ExecuteAsync(
            new AddLayerCommand(NewRaster(b), new LayerInsertion(a, InsertRelation.Above)),
            null,
            TestContext.Current.CancellationToken
        );
        return (doc, a, b);
    }

    private static async Task<(Document doc, LayerId x, LayerId y, LayerId z)> ThreeLayerDoc()
    {
        var e = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        var doc = await e.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            TestContext.Current.CancellationToken
        );
        var x = doc.CurrentRevision.Root.Children[0].Id;
        var y = new LayerId(20);
        var z = new LayerId(21);
        await doc.ExecuteAsync(
            new AddLayerCommand(NewRaster(y), new LayerInsertion(x, InsertRelation.Above)),
            null,
            TestContext.Current.CancellationToken
        );
        await doc.ExecuteAsync(
            new AddLayerCommand(NewRaster(z), new LayerInsertion(y, InsertRelation.Above)),
            null,
            TestContext.Current.CancellationToken
        );
        return (doc, x, y, z);
    }

    [Fact]
    public async Task Group_Then_Ungroup_RoundTrips()
    {
        var (doc, a, b) = await TwoLayerDoc();
        await doc.ExecuteAsync(
            new GroupLayersCommand([a, b]),
            null,
            TestContext.Current.CancellationToken
        );
        var grp = doc.CurrentRevision.Root.Children[0];
        Assert.IsType<GroupLayer>(grp);
        Assert.Equal(BlendMode.PassThrough, grp.BlendMode);
        Assert.Equal(2, ((GroupLayer)grp).Children.Length);

        await doc.ExecuteAsync(
            new UngroupCommand(grp.Id),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(2, doc.CurrentRevision.Root.Children.Length);
        Assert.All(doc.CurrentRevision.Root.Children, c => Assert.IsType<RasterLayer>(c));
        // Bottom -> top order must match the pre-group order; a reversed splice must fail this.
        Assert.Equal(a, doc.CurrentRevision.Root.Children[0].Id);
        Assert.Equal(b, doc.CurrentRevision.Root.Children[1].Id);
    }

    [Fact]
    public async Task Group_EmptySelection_FailsGracefully()
    {
        var (doc, _, _) = await TwoLayerDoc();
        var result = await doc.ExecuteAsync(
            new GroupLayersCommand([]),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.UnknownLayer), result.Failure!.Code);
    }

    [Fact]
    public async Task Group_NestedChild_InsertsInsideNestedParent()
    {
        var (doc, a, b) = await TwoLayerDoc();
        await doc.ExecuteAsync(
            new GroupLayersCommand([a, b]),
            null,
            TestContext.Current.CancellationToken
        );
        var outerId = doc.CurrentRevision.Root.Children[0].Id;

        // Group a single child of the outer group: its common parent is the outer group, not
        // root, exercising the FindGroup post-removal re-location branch.
        await doc.ExecuteAsync(
            new GroupLayersCommand([a]),
            null,
            TestContext.Current.CancellationToken
        );

        var root = doc.CurrentRevision.Root;
        Assert.Single(root.Children);
        var outer = Assert.IsType<GroupLayer>(root.Children[0]);
        Assert.Equal(outerId, outer.Id);
        Assert.Equal(2, outer.Children.Length);

        var inner = Assert.IsType<GroupLayer>(outer.Children[0]);
        Assert.Single(inner.Children);
        Assert.Equal(a, inner.Children[0].Id);
        Assert.Equal(b, outer.Children[1].Id); // untouched sibling stays in the outer group

        var allIds = CollectIds(root).ToList();
        Assert.Equal(allIds.Count, allIds.Distinct().Count());
    }

    [Fact]
    public async Task Group_IdsSpanningDifferentParents_Fails()
    {
        var (doc, a, b) = await TwoLayerDoc();
        await doc.ExecuteAsync(
            new GroupLayersCommand([a]),
            null,
            TestContext.Current.CancellationToken
        ); // a now sits inside a group; b remains a root-level sibling

        var result = await doc.ExecuteAsync(
            new GroupLayersCommand([a, b]),
            null,
            TestContext.Current.CancellationToken
        );

        Assert.False(result.Succeeded);
        Assert.Equal(nameof(LayerOperationError.UnknownLayer), result.Failure!.Code);
        Assert.Contains("parent", result.Failure!.Message);
    }

    private static IEnumerable<LayerId> CollectIds(LayerNode node)
    {
        yield return node.Id;
        if (node is GroupLayer g)
            foreach (var child in g.Children)
            foreach (var id in CollectIds(child))
                yield return id;
    }

    [Fact]
    public async Task SetClipping_OnRaster_Sets_And_OnGroup_Rejected()
    {
        var (doc, a, b) = await TwoLayerDoc();
        await doc.ExecuteAsync(
            new SetClippingCommand(b, true),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(doc.CurrentRevision.FindLayer(b)!.ClipsToBelow);

        await doc.ExecuteAsync(
            new GroupLayersCommand([a, b]),
            null,
            TestContext.Current.CancellationToken
        );
        var g = doc.CurrentRevision.Root.Children[0].Id;
        var r = await doc.ExecuteAsync(
            new SetClippingCommand(g, true),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(nameof(LayerOperationError.ClipGroup), r.Failure!.Code);
    }

    [Fact]
    public async Task Group_MiddleLayer_InsertsAtItsOwnPosition()
    {
        var (doc, x, y, z) = await ThreeLayerDoc();
        await doc.ExecuteAsync(
            new GroupLayersCommand([y]),
            null,
            TestContext.Current.CancellationToken
        );

        var root = doc.CurrentRevision.Root;
        Assert.Equal(3, root.Children.Length);
        Assert.Equal(x, root.Children[0].Id);
        var group = Assert.IsType<GroupLayer>(root.Children[1]);
        Assert.Single(group.Children);
        Assert.Equal(y, group.Children[0].Id);
        Assert.Equal(z, root.Children[2].Id);
    }

    [Fact]
    public async Task Group_TopAndMiddle_ReversedSelectionOrder_IsPositionIndependent()
    {
        var (doc, x, y, z) = await ThreeLayerDoc();
        // Selected top-first ([z, y]) to prove insertion/stacking order comes from the
        // parent's children, not from the order ids were passed in.
        await doc.ExecuteAsync(
            new GroupLayersCommand([z, y]),
            null,
            TestContext.Current.CancellationToken
        );

        var root = doc.CurrentRevision.Root;
        Assert.Equal(2, root.Children.Length);
        Assert.Equal(x, root.Children[0].Id);
        var group = Assert.IsType<GroupLayer>(root.Children[1]);
        Assert.Equal(2, group.Children.Length);
        Assert.Equal(y, group.Children[0].Id);
        Assert.Equal(z, group.Children[1].Id);
    }
}
