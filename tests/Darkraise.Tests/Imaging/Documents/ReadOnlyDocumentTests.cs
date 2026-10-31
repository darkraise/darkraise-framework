using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class ReadOnlyDocumentTests
{
    private const string Reason = "Workshop content is read-only. Copy into mod to edit.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static async Task<(Document Doc, LayerId Bg)> NewDocAsync(EngineRuntime engine)
    {
        var doc = await engine.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        return (doc, doc.CurrentRevision.Root.Children[0].Id);
    }

    private static int Entries(Document doc) => doc.History.Snapshot.Entries.Length;

    private static float OpacityOf(Document doc, LayerId id) => doc.CurrentRevision.FindLayer(id)!.Opacity;

    [Fact]
    public async Task ExecuteAsync_OnAReadOnlyDocument_FailsWithTheReason_AndPublishesNothing()
    {
        await using var engine = NewEngine();
        var (doc, _) = await NewDocAsync(engine);
        doc.ReadOnlyReason = Reason;
        var before = doc.CurrentRevision;
        int entries = Entries(doc);

        var result = await doc.ExecuteAsync(
            new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 10)),
            null,
            Ct
        );

        Assert.False(result.Succeeded);
        Assert.Equal(new CommandFailure("read-only", Reason), result.Failure);
        Assert.Same(before, doc.CurrentRevision);
        Assert.Empty(doc.CurrentRevision.Guides);
        Assert.Equal(entries, Entries(doc));
    }

    [Fact]
    public async Task EveryKindOfCommand_IsRefused()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine);
        doc.ReadOnlyReason = Reason;
        var before = doc.CurrentRevision;
        int entries = Entries(doc);
        DocumentCommand[] commands =
        [
            new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Horizontal, 5)),
            new AddEmptyLayerCommand("x"),
            new RenameLayerCommand(bg, "y"),
            new SetLayerPropertiesCommand(bg, new LayerPropertyChanges(Opacity: 0.5f)),
            new ConvertDepthCommand(ColorDepth.Bpc16),
            new ResizeCanvasCommand(new SizeI(32, 32), CanvasAnchor.Center, null),
            new FlattenCommand(),
            new DeleteLayersCommand(ImmutableArray.Create(bg)),
        ];

        foreach (var command in commands)
        {
            var result = await doc.ExecuteAsync(command, null, Ct);
            Assert.False(result.Succeeded, command.GetType().Name);
            Assert.Equal("read-only", result.Failure!.Code);
        }

        Assert.Same(before, doc.CurrentRevision);
        Assert.Equal(entries, Entries(doc));
    }

    [Fact]
    public async Task ClearingTheReason_LetsCommandsRunAgain_AndEarlierHistoryStaysUndoable()
    {
        await using var engine = NewEngine();
        var (doc, _) = await NewDocAsync(engine);
        await doc.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(1), GuideOrientation.Vertical, 10)), null, Ct);
        doc.ReadOnlyReason = Reason;
        Assert.False(
            (
                await doc.ExecuteAsync(new AddGuideCommand(new Guide(new GuideId(2), GuideOrientation.Vertical, 20)), null, Ct)
            ).Succeeded
        );

        doc.ReadOnlyReason = null;
        var again = await doc.ExecuteAsync(
            new AddGuideCommand(new Guide(new GuideId(2), GuideOrientation.Vertical, 20)),
            null,
            Ct
        );

        Assert.True(again.Succeeded);
        Assert.Equal(2, doc.CurrentRevision.Guides.Length);
        Assert.Null(doc.ReadOnlyReason);
    }

    [Fact]
    public async Task BeginInteractive_Throws_BeforeTakingTheInteractiveSlot()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine);
        doc.ReadOnlyReason = Reason;

        var thrown = Assert.Throws<DocumentReadOnlyException>(() =>
        {
            doc.BeginInteractive(new LayerOpacityScrubDescriptor(bg));
        });

        Assert.Equal(Reason, thrown.Reason);
        doc.ReadOnlyReason = null;
        await using var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(bg));
        await session.UpdateAsync(0.5f, Ct);
        Assert.Equal(0.5f, OpacityOf(doc, bg));
    }

    [Fact]
    public async Task ABrushStroke_CannotBeginOnAReadOnlyDocument_AndNoRevisionIsPublished()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine);
        doc.ReadOnlyReason = Reason;
        var before = doc.CurrentRevision;
        var descriptor = new BrushStrokeDescriptor
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(bg, PaintTargetKind.LayerPixels),
            Foreground = new ColorRgba(0, 0, 0, 255),
            Brush = new BrushParameters
            {
                DiameterPx = 10,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
        };

        var thrown = Assert.Throws<DocumentReadOnlyException>(() =>
        {
            doc.BeginBrushStroke(descriptor);
        });

        Assert.Equal(Reason, thrown.Reason);
        Assert.Same(before, doc.CurrentRevision);
    }

    [Fact]
    public async Task AGestureOpenWhenTheDocumentTurnsReadOnly_ShowsNoMorePreviews_AndItsCommitIsRefused()
    {
        await using var engine = NewEngine();
        var (doc, bg) = await NewDocAsync(engine);
        int entries = Entries(doc);
        await using var session = doc.BeginInteractive(new LayerOpacityScrubDescriptor(bg));
        await session.UpdateAsync(0.5f, Ct);
        Assert.Equal(0.5f, OpacityOf(doc, bg));

        doc.ReadOnlyReason = Reason;
        await session.UpdateAsync(0.25f, Ct);

        Assert.Equal(0.5f, OpacityOf(doc, bg));

        var result = await session.CommitAsync(Ct);

        Assert.False(result.Succeeded);
        Assert.Equal("read-only", result.Failure!.Code);
        Assert.Equal(1f, OpacityOf(doc, bg));
        Assert.Equal(entries, Entries(doc));
    }
}
