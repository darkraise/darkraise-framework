using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;
using H = Darkraise.Imaging.Tests.Compositing.PreviewCompositeHarness;

namespace Darkraise.Imaging.Tests.Transforms;

public sealed class TransformUpgradeTests
{
    private static readonly SizeI Canvas = new(512, 512);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static RasterLayer Raster(EngineRuntime engine, uint id) =>
        new(
            H.Common(id),
            TileSurface.CreateUniform(
                new SizeI(200, 100),
                TileFormat.Bgra8,
                0xFF0000FFul,
                engine.Store
            ),
            new PointI(100, 100)
        );

    private static TextLayer Text(uint id) =>
        new(
            H.Common(id),
            new TextContent
            {
                Kind = TextKind.Point,
                Text = "Hg",
                Style = new TextStyle
                {
                    FontFamily = "Segoe UI",
                    Weight = new FontWeight(400),
                    Style = Darkraise.Imaging.Text.FontStyle.Normal,
                    SizePt = 40,
                    Color = new ColorRgba(0, 0, 0, 255),
                    Alignment = TextAlignment.Left,
                },
                Anchor = new PointD(20, 30),
            }
        );

    private static QuadD Quad(
        double x0,
        double y0,
        double x1,
        double y1,
        double x2,
        double y2,
        double x3,
        double y3
    ) => new(new PointD(x0, y0), new PointD(x1, y1), new PointD(x2, y2), new PointD(x3, y3));

    private static TransformDescriptor On(LayerId id, TransformKind kind = TransformKind.Affine) =>
        new() { Target = TransformTarget.Layers(ImmutableArray.Create(id)), Kind = kind };

    [Fact]
    public async Task AnAffineGestureCommitsAsPerspectiveAfterValidCorners()
    {
        await using var engine = NewEngine();
        var layer = Raster(engine, 1);
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, layer));
        using var session = doc.BeginTransform(On(layer.Id));

        session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(10, 0)));
        session.Update(
            InteractiveInput.HomographyCorners(Quad(90, 80, 320, 110, 300, 230, 110, 210))
        );
        // Ignored now: the gesture is perspective for good.
        session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(200, 200)));
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded);
        var moved = (RasterLayer)doc.CurrentRevision.FindLayer(layer.Id)!;
        // The solved map lands a corner a hair under 80, so the floored bounds may sit one pixel short.
        Assert.InRange(moved.Offset.X, 89, 90);
        Assert.InRange(moved.Offset.Y, 79, 80);
    }

    [Fact]
    public async Task AFoldedQuadIsDropped()
    {
        await using var engine = NewEngine();
        var layer = Raster(engine, 1);
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, layer));
        using var session = doc.BeginTransform(On(layer.Id, TransformKind.Homography));

        session.Update(
            InteractiveInput.HomographyCorners(Quad(100, 100, 300, 200, 300, 100, 100, 200))
        );
        var result = await session.CommitAsync(Ct);

        // No valid quad ever arrived, so the homography commit refuses typed.
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task AConcaveQuadDoesNotReplaceTheLastValidOne()
    {
        await using var engine = NewEngine();
        var layer = Raster(engine, 1);
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, layer));
        using var session = doc.BeginTransform(On(layer.Id));

        session.Update(
            InteractiveInput.HomographyCorners(Quad(90, 80, 320, 110, 300, 230, 110, 210))
        );
        session.Update(
            InteractiveInput.HomographyCorners(Quad(100, 100, 300, 100, 200, 140, 100, 200))
        );
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded);
        var moved = (RasterLayer)doc.CurrentRevision.FindLayer(layer.Id)!;
        Assert.InRange(moved.Offset.X, 89, 90);
        Assert.InRange(moved.Offset.Y, 79, 80);
    }

    [Fact]
    public async Task SupportsPerspectiveFollowsTheTarget()
    {
        await using var engine = NewEngine();
        var raster = Raster(engine, 1);
        var group = new GroupLayer(
            H.Common(2),
            ImmutableArray.Create<LayerNode>(Raster(engine, 3))
        );
        var text = Text(4);
        var mixed = new GroupLayer(
            H.Common(5),
            ImmutableArray.Create<LayerNode>(Raster(engine, 6), Text(7))
        );
        var doc = new Document(
            engine,
            DocumentId.New(),
            H.Revision(Canvas, false, raster, group, text, mixed)
        );

        Assert.True(
            doc.SupportsPerspective(TransformTarget.Layers(ImmutableArray.Create(raster.Id)))
        );
        Assert.True(
            doc.SupportsPerspective(TransformTarget.Layers(ImmutableArray.Create(group.Id)))
        );
        Assert.False(
            doc.SupportsPerspective(TransformTarget.Layers(ImmutableArray.Create(text.Id)))
        );
        Assert.False(
            doc.SupportsPerspective(TransformTarget.Layers(ImmutableArray.Create(mixed.Id)))
        );
        Assert.False(doc.SupportsPerspective(TransformTarget.SelectionPixels(raster.Id)));
        var session = doc.BeginTransform(On(text.Id));
        Assert.False(session.SupportsPerspective);
        Assert.True((await session.CommitAsync(Ct)).Succeeded);
    }

    [Fact]
    public async Task CornersOnATextLayerAreIgnoredAndItStaysText()
    {
        await using var engine = NewEngine();
        var text = Text(1);
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, text));
        using var session = doc.BeginTransform(On(text.Id));

        session.Update(
            InteractiveInput.HomographyCorners(Quad(10, 10, 200, 20, 190, 120, 20, 110))
        );
        session.Update(InteractiveInput.AffineMatrix(Matrix3x2D.Translation(5, 0)));
        var result = await session.CommitAsync(Ct);

        Assert.True(result.Succeeded);
        Assert.IsType<TextLayer>(doc.CurrentRevision.FindLayer(text.Id));
    }

    [Fact]
    public async Task BeginningPerspectiveOnATextLayerIsRefused()
    {
        await using var engine = NewEngine();
        var text = Text(1);
        var doc = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, text));

        Assert.Throws<InvalidTransformException>(() =>
            doc.BeginTransform(On(text.Id, TransformKind.Homography))
        );
        // The refusal unwound the slot: an ordinary gesture can start and commit.
        var session = doc.BeginTransform(On(text.Id));
        Assert.True((await session.CommitAsync(Ct)).Succeeded);
    }

    [Fact]
    public async Task APlainFreeTransformCommitsByteIdenticallyToItsCommand()
    {
        await using var engine = NewEngine();
        var matrix = Matrix3x2D.Rotation(0.4, new PointD(200, 150)) * Matrix3x2D.Scale(1.2, 0.9);
        var h = new H(engine.Store);
        var surface = h.Paint(new SizeI(200, 100), (x, y) => ((byte)x, (byte)y, 90, 255));
        LayerNode Layer() => new RasterLayer(H.Common(1), surface, new PointI(100, 100));
        var viaSession = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, Layer()));
        var viaCommand = new Document(engine, DocumentId.New(), H.Revision(Canvas, false, Layer()));

        using (var session = viaSession.BeginTransform(On(new LayerId(1))))
        {
            session.Update(InteractiveInput.AffineMatrix(matrix));
            Assert.True((await session.CommitAsync(Ct)).Succeeded);
        }
        Assert.True(
            (
                await viaCommand.ExecuteAsync(
                    new LayerTransformCommand(
                        ImmutableArray.Create(new LayerId(1)),
                        matrix,
                        ResampleFilter.Bicubic
                    ),
                    null,
                    Ct
                )
            ).Succeeded
        );

        Assert.Equal(
            H.Derive(viaCommand.CurrentRevision, 0, new TileIndex(0, 0)),
            H.Derive(viaSession.CurrentRevision, 0, new TileIndex(0, 0))
        );
    }
}
