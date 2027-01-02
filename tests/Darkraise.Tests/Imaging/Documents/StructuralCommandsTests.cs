using System.Collections.Immutable;
using System.Linq;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Effects;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class StructuralCommandsTests : IAsyncDisposable
{
    private readonly List<EngineRuntime> _engines = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var engine in _engines)
            await engine.DisposeAsync();
    }

    private async Task<Document> Doc()
    {
        var e = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        _engines.Add(e);
        return await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
    }

    private static RasterLayer NewRaster(Document doc, LayerId id) =>
        new(
            new LayerCommon(id, "New", true, 1f, 1f, BlendMode.Normal, LayerLocks.None, false, null, LayerEffectStack.Empty, 0),
            TileSurface.CreateUniform(new SizeI(256, 256), TileFormat.Bgra8, 0ul),
            new PointI(0, 0)
        );

    private static void CollectIds(LayerNode node, List<LayerId> acc)
    {
        acc.Add(node.Id);
        if (node is GroupLayer g)
            foreach (var c in g.Children)
                CollectIds(c, acc);
    }

    [Fact]
    public async Task Add_Then_SetProperties_And_Duplicate()
    {
        var doc = await Doc();
        var id = doc.CurrentRevision.Root.Children[0].Id; // background
        var newId = new LayerId(50);
        await doc.ExecuteAsync(
            new AddLayerCommand(NewRaster(doc, newId), new LayerInsertion(id, InsertRelation.Above)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(2, doc.CurrentRevision.Root.Children.Length);

        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(newId, new LayerPropertyChanges(Opacity: 0.4f, IsVisible: false)),
            null,
            TestContext.Current.CancellationToken
        );
        var n = doc.CurrentRevision.FindLayer(newId)!;
        Assert.Equal(0.4f, n.Opacity);
        Assert.False(n.IsVisible);

        var dup = await doc.ExecuteAsync(new DuplicateLayersCommand([newId]), null, TestContext.Current.CancellationToken);
        Assert.True(dup.Succeeded);
        Assert.Equal(3, doc.CurrentRevision.Root.Children.Length);
    }

    [Theory]
    [InlineData(1.5f)]
    [InlineData(-0.1f)]
    [InlineData(float.NaN)]
    public async Task An_opacity_out_of_range_is_refused(float opacity)
    {
        var doc = await Doc();
        var id = doc.CurrentRevision.Root.Children[0].Id;
        RasterLayer added = NewRaster(doc, new LayerId(50));
        DocumentCommand[] commands =
        [
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Opacity: opacity)),
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(FillOpacity: opacity)),
            new AddLayerCommand(
                added.WithCommon(added.Common with { Opacity = opacity }),
                new LayerInsertion(id, InsertRelation.Above)
            ),
        ];
        foreach (DocumentCommand command in commands)
        {
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                doc.ExecuteAsync(command, null, TestContext.Current.CancellationToken)
            );
        }
        Assert.Equal(1f, Assert.Single(doc.CurrentRevision.Root.Children).Opacity);
    }

    [Fact]
    public async Task An_added_layers_effects_are_checked()
    {
        var doc = await Doc();
        RasterLayer added = NewRaster(doc, new LayerId(50));
        var effects = new LayerEffectStack([
            new DropShadowEffect(new ColorRgba(0, 0, 0, 255), 1f, LayerEffect.MaxLengthPx + 1, 0, 5, 0, BlendMode.Normal, true),
        ]);
        var command = new AddLayerCommand(
            added.WithCommon(added.Common with { Effects = effects }),
            new LayerInsertion(doc.CurrentRevision.Root.Children[0].Id, InsertRelation.Above)
        );
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            doc.ExecuteAsync(command, null, TestContext.Current.CancellationToken)
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-72)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task A_new_document_needs_a_resolution(double ppi)
    {
        await Doc();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _engines[0]
                .Documents.CreateAsync(
                    new SizeI(8, 8),
                    ppi,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.White,
                    TestContext.Current.CancellationToken
                )
        );
    }

    [Fact]
    public async Task SetProperties_PassThroughOnRaster_Rejected()
    {
        var doc = await Doc();
        var id = doc.CurrentRevision.Root.Children[0].Id;
        var r = await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(BlendMode: BlendMode.PassThrough)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(LayerOperationError.PassThroughOnNonGroup), r.Failure!.Code);
    }

    [Fact]
    public async Task Duplicate_Group_ClonesDescendantsWithFreshIds_SharesRasterSurface()
    {
        var doc = await Doc();
        var childId = new LayerId(60);
        var groupId = new LayerId(61);
        var child = NewRaster(doc, childId);
        var group = new GroupLayer(
            new LayerCommon(
                groupId,
                "Group",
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
            ImmutableArray.Create<LayerNode>(child)
        );
        await doc.ExecuteAsync(new AddLayerCommand(group, LayerInsertion.AboveTop), null, TestContext.Current.CancellationToken);

        var dup = await doc.ExecuteAsync(new DuplicateLayersCommand([groupId]), null, TestContext.Current.CancellationToken);
        Assert.True(dup.Succeeded);

        var ids = new List<LayerId>();
        CollectIds(doc.CurrentRevision.Root, ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());

        var originalGroup = (GroupLayer)doc.CurrentRevision.FindLayer(groupId)!;
        var originalChild = (RasterLayer)originalGroup.Children[0];
        var dupGroup = doc.CurrentRevision.Root.Children.OfType<GroupLayer>().Single(g => g.Id != groupId);
        var dupChild = (RasterLayer)dupGroup.Children[0];

        Assert.Equal("Group copy", dupGroup.Name);
        Assert.NotEqual(originalChild.Id, dupChild.Id);
        Assert.Same(originalChild.Surface, dupChild.Surface);
    }

    [Fact]
    public async Task AddEmptyLayer_AllocatesAFreshIdAndACanvasSizedTransparentSurface()
    {
        var doc = await Doc();
        var background = doc.CurrentRevision.Root.Children[0].Id;

        var result = await doc.ExecuteAsync(new AddEmptyLayerCommand("Layer"), null, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(2, doc.CurrentRevision.Root.Children.Length);
        var added = Assert.IsType<RasterLayer>(doc.CurrentRevision.Root.Children[1]); // above the top
        Assert.Equal("Layer", added.Name);
        // A caller-supplied id is the whole reason this command exists: it must not reuse a live one.
        Assert.NotEqual(background, added.Id);
        Assert.Equal(doc.CurrentRevision.CanvasSize, added.Surface.Size);
        Assert.Equal(doc.CurrentRevision.Format, added.Surface.Format);
        Assert.True(added.Surface.TryGetUniform(new TileIndex(0, 0), out ulong value));
        Assert.Equal(0ul, value); // transparent, not the document background fill
    }

    [Fact]
    public async Task ANewLayerCanGoAboveAGivenLayer()
    {
        var doc = await Doc();
        var background = doc.CurrentRevision.Root.Children[0].Id;
        await doc.ExecuteAsync(new AddEmptyLayerCommand("Top"), null, TestContext.Current.CancellationToken);

        await doc.ExecuteAsync(
            new AddEmptyLayerCommand("Middle", new LayerInsertion(background, InsertRelation.Above)),
            null,
            TestContext.Current.CancellationToken
        );

        // Children run bottom to top.
        var names = doc.CurrentRevision.Root.Children.Select(c => c.Name).ToArray();
        Assert.Equal("Middle", names[1]);
        Assert.Equal("Top", names[2]);
    }

    [Fact]
    public void WithNoInsertionANewLayerGoesOnTop() =>
        Assert.Equal(LayerInsertion.AboveTop, new AddEmptyLayerCommand("Layer").Insertion);
}
