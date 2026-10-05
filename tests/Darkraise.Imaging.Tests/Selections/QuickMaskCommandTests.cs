using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// FR-SEL-08's two commands (doc 04 §Quick Mask, v0.34 D92 and D100).
public sealed class QuickMaskCommandTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly SizeI Canvas = new(64, 64);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(
            Canvas,
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static Document DocInQuickMask(EngineRuntime e, byte value)
    {
        var selection = new DocumentSelection(
            SelectionState.None,
            null,
            new QuickMaskState(MaskSurface.CreateUniform(Canvas, value), Red, 0.5f)
        );
        var rev = new DocumentRevision(
            new RevisionId(0),
            Canvas,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            GroupLayer.NewRoot(Canvas),
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return new Document(e, DocumentId.New(), rev);
    }

    private static async Task Run(Document doc, DocumentCommand command)
    {
        var result = await doc.ExecuteAsync(command, null, Ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    private static Task SelectRect(Document doc, RectD rect) =>
        Run(
            doc,
            new SetSelectionShapeCommand(new RectangleShape(rect), SelectionCombineMode.Replace)
        );

    private static byte UniformAt(MaskSurface mask, int tx, int ty)
    {
        Assert.True(mask.Surface.TryGetUniform(new TileIndex(tx, ty), out var value));
        return (byte)value;
    }

    [Fact]
    public async Task Enter_WithNothingSelected_StartsAllWhite()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);

        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

        var selection = doc.CurrentRevision.Selection;
        var quickMask = Assert.IsType<QuickMaskState>(selection.QuickMask);
        Assert.Equal(255, UniformAt(quickMask.Mask, 0, 0));
        Assert.Equal(Canvas, quickMask.Mask.Size);
        Assert.Equal(Red, quickMask.OverlayColor);
        Assert.Equal(0.5f, quickMask.OverlayOpacity);
        Assert.False(selection.Active.IsActive);
        Assert.Equal("Quick Mask", doc.History.Snapshot.Entries[^1].DisplayName);
    }

    [Fact]
    public async Task Enter_WithASelection_StartsFromItsMask()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await SelectRect(doc, new RectD(8, 8, 16, 16));
        var active = doc.CurrentRevision.Selection.Active.Mask;

        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

        Assert.Same(active, doc.CurrentRevision.Selection.QuickMask!.Mask);
        Assert.Same(active, doc.CurrentRevision.Selection.Active.Mask);
    }

    [Fact]
    public async Task Enter_ClampsTheOpacity()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);

        await Run(doc, new EnterQuickMaskCommand(Red, 1.5f));

        Assert.Equal(1f, doc.CurrentRevision.Selection.QuickMask!.OverlayOpacity);
    }

    [Fact]
    public async Task EnteringTwice_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

        var second = await doc.ExecuteAsync(new EnterQuickMaskCommand(Red, 0.5f), null, Ct);

        Assert.False(second.Succeeded);
        Assert.Equal(nameof(InvalidSelectionOperationException), second.Failure!.Code);
        Assert.Equal(QuickMaskMessages.AlreadyOn, second.Failure.Message);
    }

    [Fact]
    public async Task ExitingWhenOff_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);

        var result = await doc.ExecuteAsync(new ExitQuickMaskCommand(), null, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(QuickMaskMessages.NotOn, result.Failure!.Message);
    }

    [Fact]
    public async Task Exit_FromAllWhite_LeavesNothingSelectedAndNoWarning()
    {
        await using var e = NewEngine();
        var doc = DocInQuickMask(e, 255);

        var result = await doc.ExecuteAsync(new ExitQuickMaskCommand(), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Warnings);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Null(doc.CurrentRevision.Selection.QuickMask);
        Assert.Equal("Exit Quick Mask", doc.History.Snapshot.Entries[^1].DisplayName);
    }

    [Fact]
    public async Task Exit_FromAllBlack_LeavesNothingSelectedAndWarns()
    {
        await using var e = NewEngine();
        var doc = DocInQuickMask(e, 0);

        var result = await doc.ExecuteAsync(new ExitQuickMaskCommand(), null, Ct);

        Assert.True(result.Succeeded);
        Assert.Equal("NoPixelsSelected", Assert.Single(result.Warnings).Code);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
        Assert.Null(doc.CurrentRevision.Selection.QuickMask);
    }

    [Fact]
    public async Task Exit_FromAPartialMask_MakesItTheSelectionAtTheNextVersion()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Run(doc, new SelectAllCommand());
        await Run(doc, new DeselectCommand());
        var stored = doc.CurrentRevision.Selection.Stored;
        Assert.NotNull(stored);
        await SelectRect(doc, new RectD(8, 8, 16, 16));
        ulong before = doc.CurrentRevision.Selection.Active.Version;
        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

        await Run(doc, new ExitQuickMaskCommand());

        var selection = doc.CurrentRevision.Selection;
        Assert.True(selection.Active.IsActive);
        Assert.Equal(new RectI(8, 8, 16, 16), selection.Active.Bounds);
        Assert.Equal(before + 1, selection.Active.Version);
        Assert.Same(stored, selection.Stored);
        Assert.Null(selection.QuickMask);
    }

    [Fact]
    public async Task EnterAndExit_RepaintTheWholeCanvas()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var dirty = new List<RectI>();
        doc.Changed += (_, args) =>
        {
            lock (dirty)
                dirty.Add(args.DirtyRegion);
        };

        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));
        await Run(doc, new ExitQuickMaskCommand());

        lock (dirty)
            Assert.Equal([new RectI(0, 0, 64, 64), new RectI(0, 0, 64, 64)], dirty);
    }

    [Fact]
    public async Task UndoingEnter_TurnsTheModeOff()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Null(doc.CurrentRevision.Selection.QuickMask);
    }
}
