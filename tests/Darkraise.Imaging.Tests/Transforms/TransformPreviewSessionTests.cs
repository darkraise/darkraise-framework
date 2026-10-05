using System.Collections.Immutable;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using H = Darkraise.Imaging.Tests.Compositing.PreviewCompositeHarness;

namespace Darkraise.Imaging.Tests.Transforms;

public sealed class TransformPreviewSessionTests
{
    private const int T = TileFormat.TileSize;
    private static readonly SizeI Canvas = new(1024, 1024);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Matrix3x2D Rotate = Matrix3x2D.Rotation(0.3, new PointD(512, 512));

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static (Document Doc, H Harness, LayerId Target) NewDocument(EngineRuntime engine)
    {
        var h = new H(engine.Store);
        var white = new RasterLayer(
            H.Common(1),
            TileSurface.CreateUniform(Canvas, TileFormat.Bgra8, 0xFFFF_FFFFul, engine.Store),
            default
        );
        var target = new RasterLayer(
            H.Common(2),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(256, 256)
        );
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, white, target));
        return (doc, h, target.Id);
    }

    private static TransformDescriptor Layer(
        LayerId id,
        int hint = 0,
        TransformKind kind = TransformKind.Affine
    ) =>
        new()
        {
            Target = TransformTarget.Layers(ImmutableArray.Create(id)),
            PreviewLevelHint = hint,
            Kind = kind,
        };

    private static async Task<DocumentRevision> PublishedPreview(Document doc, Action update)
    {
        var published = new TaskCompletionSource<DocumentRevision>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        void OnChanged(object? _, DocumentChangedEventArgs e)
        {
            if (e.Revision.TransformPreview is not null)
                published.TrySetResult(e.Revision);
        }
        doc.Changed += OnChanged;
        try
        {
            update();
            return await published.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        }
        finally
        {
            doc.Changed -= OnChanged;
        }
    }

    private static byte[] CachedTile(
        Document doc,
        DocumentRevision revision,
        int level,
        TileIndex tile
    )
    {
        using var lease = doc.Compositor.CompositeTile(
            revision,
            doc.Compositor.TakeStamp(),
            level,
            tile,
            Ct
        );
        return lease.Pixels.ToArray();
    }

    [Fact]
    public async Task AnUpdatePublishesTheMovedPicture()
    {
        await using var engine = NewEngine();
        var (doc, h, target) = NewDocument(engine);
        using var session = doc.BeginTransform(Layer(target));

        await PublishedPreview(
            doc,
            () => session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(128, 0)))
        );
        using var pin = doc.PinForComposite();
        var drawn = h.Composite(pin.Revision, 0, new TileIndex(1, 1));

        // Document (300, 300) was 44 px into the layer's red quadrant; the layer now starts at x = 384, so it
        // is the white background.
        int o = ((44 * T) + 44) * 4;
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, drawn.AsSpan(o, 4).ToArray());
        session.Cancel();
    }

    [Fact]
    public async Task AGroupTargetMapsEveryDescendant()
    {
        await using var engine = NewEngine();
        var h = new H(engine.Store);
        var white = new RasterLayer(
            H.Common(1),
            TileSurface.CreateUniform(Canvas, TileFormat.Bgra8, 0xFFFF_FFFFul, engine.Store),
            default
        );
        var child = new RasterLayer(
            H.Common(3),
            h.Paint(new SizeI(512, 512), H.Quadrants),
            new PointI(256, 256)
        );
        var inner = new GroupLayer(H.Common(4), ImmutableArray<LayerNode>.Empty);
        var group = new GroupLayer(H.Common(2), ImmutableArray.Create<LayerNode>(child, inner));
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, white, group));
        using var session = doc.BeginTransform(Layer(group.Id));

        var preview = await PublishedPreview(
            doc,
            () => session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(128, 0)))
        );
        using var pin = doc.PinForComposite();
        var drawn = h.Composite(pin.Revision, 0, new TileIndex(1, 1));

        Assert.Equal(
            ImmutableHashSet.Create(group.Id, child.Id, inner.Id),
            preview.TransformPreview!.MappedIds
        );
        int o = ((44 * T) + 44) * 4;
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, drawn.AsSpan(o, 4).ToArray());
        session.Cancel();
    }

    [Fact]
    public async Task NoDraftOutlivesACommit()
    {
        await using var engine = NewEngine();
        var (doc, _, target) = NewDocument(engine);
        var session = doc.BeginTransform(Layer(target));
        await PublishedPreview(doc, () => session.Update(InteractiveInput.AffineMatrix(Rotate)));
        using (var pin = doc.PinForComposite())
            CachedTile(doc, pin.Revision, 1, new TileIndex(0, 0));

        Assert.True((await session.CommitAsync(Ct)).Succeeded);

        Assert.Equal(
            H.Derive(doc.CurrentRevision, 1, new TileIndex(0, 0)),
            CachedTile(doc, doc.CurrentRevision, 1, new TileIndex(0, 0))
        );
    }

    [Fact]
    public async Task NoDraftOutlivesACancel()
    {
        await using var engine = NewEngine();
        var (doc, _, target) = NewDocument(engine);
        var session = doc.BeginTransform(Layer(target));
        await PublishedPreview(doc, () => session.Update(InteractiveInput.AffineMatrix(Rotate)));
        using (var pin = doc.PinForComposite())
            CachedTile(doc, pin.Revision, 1, new TileIndex(0, 0));

        session.Cancel();

        Assert.Equal(
            H.Derive(doc.CurrentRevision, 1, new TileIndex(0, 0)),
            CachedTile(doc, doc.CurrentRevision, 1, new TileIndex(0, 0))
        );
    }

    private sealed class Refused : DocumentCommand
    {
        public override string DisplayName => "Refused";

        protected internal override DocumentRevision Apply(CommandContext ctx) =>
            throw new InvalidTransformException(
                TransformErrorReason.DegenerateQuad,
                "refused for the test"
            );
    }

    [Fact]
    public async Task NoDraftOutlivesARefusedCommit()
    {
        await using var engine = NewEngine();
        var (doc, _, target) = NewDocument(engine);
        var session = (TransformSession)doc.BeginTransform(Layer(target));
        session.CommitCommandForTests = _ => new Refused();
        await PublishedPreview(doc, () => session.Update(InteractiveInput.AffineMatrix(Rotate)));
        using (var pin = doc.PinForComposite())
            CachedTile(doc, pin.Revision, 1, new TileIndex(0, 0));
        RectI announced = default;
        doc.Changed += (_, e) => announced = e.DirtyRegion;

        var result = await session.CommitAsync(Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(new RectI(0, 0, Canvas.Width, Canvas.Height), announced);
        Assert.Null(doc.CurrentRevision.TransformPreview);
        Assert.Equal(
            H.Derive(doc.CurrentRevision, 1, new TileIndex(0, 0)),
            CachedTile(doc, doc.CurrentRevision, 1, new TileIndex(0, 0))
        );
    }

    private sealed class Untouched : DocumentCommand
    {
        public override string DisplayName => "Untouched";

        protected internal override DocumentRevision Apply(CommandContext ctx) =>
            ctx.With(guides: ctx.Revision.Guides);
    }

    [Fact]
    public async Task ACommandRunMidGestureDoesNotCarryThePreview()
    {
        await using var engine = NewEngine();
        var (doc, _, target) = NewDocument(engine);
        using var session = doc.BeginTransform(Layer(target));
        await PublishedPreview(doc, () => session.Update(InteractiveInput.AffineMatrix(Rotate)));

        await doc.ExecuteAsync(new Untouched(), ct: Ct);

        Assert.Null(doc.CurrentRevision.TransformPreview);
        session.Cancel();
    }

    [Fact]
    public async Task TheWarmUpBuildsTheTargetBeforeTheFirstDrag()
    {
        await using var engine = NewEngine();
        var (doc, _, target) = NewDocument(engine);
        using var session = doc.BeginTransform(Layer(target, hint: 1));

        await session.WarmUp.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var preview = await PublishedPreview(
            doc,
            () => session.Update(InteractiveInput.AffineMatrix(Rotate))
        );
        int warmed = preview.TransformPreview!.Cache.BuildCount;
        using (var pin = doc.PinForComposite())
            CachedTile(doc, pin.Revision, 1, new TileIndex(0, 0));

        Assert.True(warmed > 0);
        Assert.Equal(warmed, preview.TransformPreview.Cache.BuildCount);
        session.Cancel();
    }

    [Fact]
    public async Task APreviewRendersAtALevelTheWarmUpNeverBuilt()
    {
        await using var engine = NewEngine();
        var (doc, h, target) = NewDocument(engine);
        using var session = doc.BeginTransform(Layer(target, hint: 1));
        await session.WarmUp.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await PublishedPreview(
            doc,
            () => session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(64, 64)))
        );

        using var pin = doc.PinForComposite();
        int before = pin.Revision.TransformPreview!.Cache.BuildCount;
        var drawn = h.Composite(pin.Revision, 2, new TileIndex(0, 0));

        Assert.True(pin.Revision.TransformPreview.Cache.BuildCount > before);
        // Document (400, 400) is inside the moved layer's top-left quadrant: red.
        int o = ((100 * T) + 100) * 4;
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, drawn.AsSpan(o, 4).ToArray());
        session.Cancel();
    }

    [Fact]
    public async Task ARenderHoldingAFloatPreviewOutlivesTheGesture()
    {
        await using var engine = NewEngine();
        var h = new H(engine.Store);
        var size = new SizeI(512, 512);
        var layer = new RasterLayer(H.Common(1), h.Paint(size, H.Quadrants), default);
        var selection = new DocumentSelection(
            SelectionState.FromMask(H.RectMask(size, new RectI(32, 32, 128, 128), engine.Store), 1),
            null,
            null
        );
        var doc = new Document(
            engine,
            DocumentId.New(),
            H.SelectionRevision(size, layer, selection)
        );
        long before = engine.Store.Pool.ResidentBytes;
        var session = doc.BeginTransform(
            new TransformDescriptor { Target = TransformTarget.SelectionPixels(layer.Id) }
        );
        await PublishedPreview(
            doc,
            () => session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(200, 100)))
        );

        var pin = doc.PinForComposite();
        session.Cancel();
        var drawn = h.Composite(pin.Revision, 0, new TileIndex(1, 0));
        // Level 0 reads the sources directly; a reduced level puts tiles in the gesture's cache, so the
        // resident check below also covers the cache being freed.
        h.Composite(pin.Revision, 1, new TileIndex(0, 0));
        Assert.True(pin.Revision.TransformPreview!.Cache.BuildCount > 0);
        pin.Dispose();

        // Document (300, 200) is green in the baseline; the float of the top-left quadrant's red landed there.
        int o = ((200 * T) + 44) * 4;
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, drawn.AsSpan(o, 4).ToArray());
        Assert.Equal(before, engine.Store.Pool.ResidentBytes);
    }
}
