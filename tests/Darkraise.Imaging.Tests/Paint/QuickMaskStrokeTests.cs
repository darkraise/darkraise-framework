using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// FR-SEL-08: the brush, pencil and eraser paint the document's Quick Mask (doc 05 §Targets, v0.34 D92-D94).
public sealed class QuickMaskStrokeTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);
    private static readonly ColorRgba White = new(255, 255, 255, 255);
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba Grey = new(128, 128, 128, 255);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, int size = 256) =>
        e.Documents.CreateAsync(
            new SizeI(size, size),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static async Task Run(Document doc, DocumentCommand command)
    {
        var result = await doc.ExecuteAsync(command, null, Ct);
        Assert.True(result.Succeeded, result.Failure?.Message);
    }

    private static Task Enter(Document doc) => Run(doc, new EnterQuickMaskCommand(Red, 0.5f));

    private static Task SelectRect(Document doc, RectD rect) =>
        Run(
            doc,
            new SetSelectionShapeCommand(new RectangleShape(rect), SelectionCombineMode.Replace)
        );

    private static BrushStrokeDescriptor Stroke(
        BrushToolKind tool,
        ColorRgba foreground,
        CloneOptions? clone = null
    ) =>
        new()
        {
            Tool = tool,
            Target = new PaintTarget(null, PaintTargetKind.SelectionMask),
            Foreground = foreground,
            CloneOptions = clone,
            Brush = new BrushParameters
            {
                DiameterPx = 20,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
        };

    private static void Points(IInteractiveSession s, params (double X, double Y)[] points)
    {
        foreach (var (x, y) in points)
            s.Update(
                InteractiveInput.Stroke(new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0))
            );
    }

    private static async Task<CommandResult> Paint(
        Document doc,
        BrushStrokeDescriptor descriptor,
        double x,
        double y
    )
    {
        using var s = doc.BeginBrushStroke(descriptor);
        Points(s, (x, y), (x + 1, y));
        return await s.CommitAsync(Ct).WaitAsync(Bound, Ct);
    }

    // Reads through the revision's own surface: a tile no revision owns is reclaimed after the commit, and
    // its handle then reads back as dead.
    private static byte MaskAt(Document doc, int x, int y)
    {
        var surface = doc.CurrentRevision.Selection.QuickMask!.Mask.Surface;
        var tile = new TileIndex(x >> 8, y >> 8);
        if (surface.TryGetUniform(tile, out var value))
            return (byte)value;
        using var lease = surface.ReadTile(tile);
        return lease.Pixels[((y & 255) << 8) | (x & 255)];
    }

    private static byte SelectedAt(DocumentRevision revision, int x, int y)
    {
        using var coverage = SelectionCoverage.ForRevision(revision);
        return new SelectionReader(coverage, revision.CanvasSize).At(x, y);
    }

    [Fact]
    public async Task ABlackStroke_UnselectsUnderTheStrokeOnly()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Black), 100, 100)).Succeeded);

        Assert.Equal(0, MaskAt(doc, 100, 100));
        Assert.Equal(255, MaskAt(doc, 200, 200));
        Assert.Equal("Brush", doc.History.Snapshot.Entries[^1].DisplayName);
    }

    [Fact]
    public async Task AWhiteStroke_SelectsOutsideTheOldSelection()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await SelectRect(doc, new RectD(0, 0, 64, 64));
        await Enter(doc);
        Assert.Equal(0, MaskAt(doc, 150, 150));

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, White), 150, 150)).Succeeded);

        Assert.Equal(255, MaskAt(doc, 150, 150));
    }

    [Fact]
    public async Task TheEraser_PaintsWhite()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await SelectRect(doc, new RectD(0, 0, 64, 64));
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Eraser, Black), 150, 150)).Succeeded);

        Assert.Equal(255, MaskAt(doc, 150, 150));
    }

    [Fact]
    public async Task APencilStroke_PaintsTheMaskToo()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Pencil, Black), 100, 100)).Succeeded);

        Assert.Equal(0, MaskAt(doc, 100, 100));
    }

    [Fact]
    public async Task AGreyStroke_PaintsItsLuma()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Grey), 100, 100)).Succeeded);

        Assert.InRange(MaskAt(doc, 100, 100), 127, 129);
    }

    [Fact]
    public async Task ALockedLayer_DoesNotBlockTheStroke()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var layer = doc.CurrentRevision.Root.Children[0].Id;
        await Run(
            doc,
            new SetLayerPropertiesCommand(layer, new LayerPropertyChanges(Locks: LayerLocks.All))
        );
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Black), 100, 100)).Succeeded);

        Assert.Equal(0, MaskAt(doc, 100, 100));
    }

    [Fact]
    public async Task OutsideQuickMask_TheTargetIsRefused()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);

        var ex = Assert.Throws<InvalidSelectionOperationException>(() =>
            doc.BeginBrushStroke(Stroke(BrushToolKind.Brush, Black))
        );
        Assert.Equal(SelectionErrorReason.NotInQuickMask, ex.Reason);
    }

    [Theory]
    [InlineData(BrushToolKind.CloneStamp)]
    [InlineData(BrushToolKind.HealingBrush)]
    public async Task TheCloneStampAndHealingBrush_AreRefused(BrushToolKind tool)
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);
        var clone = new CloneOptions(
            new PointD(10, 10),
            null,
            Aligned: true,
            SampleAllLayers: true
        );

        Assert.Throws<NotSupportedException>(() =>
            doc.BeginBrushStroke(Stroke(tool, Black, clone))
        );
    }

    [Fact]
    public async Task ACommittedStrokesTiles_StayOwnedByTheRevision()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);

        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Black), 100, 100)).Succeeded);

        var surface = doc.CurrentRevision.Selection.QuickMask!.Mask.Surface;
        Assert.False(surface.TryGetUniform(new TileIndex(0, 0), out _));
        Assert.Equal(0, MaskAt(doc, 100, 100));
    }

    [Fact]
    public async Task UndoingAStroke_RestoresTheEarlierStrokesTiles()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);
        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Black), 60, 60)).Succeeded);
        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, Black), 180, 180)).Succeeded);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Equal(0, MaskAt(doc, 60, 60));
        Assert.Equal(255, MaskAt(doc, 180, 180));
    }

    [Fact]
    public async Task AStroke_ShowsInTheQuickMaskBeforeItCommits()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, 512);
        await Enter(doc);
        int entries = doc.History.Snapshot.Entries.Length;
        using var s = doc.BeginBrushStroke(Stroke(BrushToolKind.Brush, Black));

        Points(s, (100, 100), (200, 100), (300, 100), (400, 100));
        await ((InteractiveSession)s).WaitForIdleForTests().WaitAsync(Bound, Ct);

        Assert.Equal(entries, doc.History.Snapshot.Entries.Length);
        Assert.Equal(0, MaskAt(doc, 200, 100));
        Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
    }

    [Fact]
    public async Task AStrokeCommittedAfterAnExit_IsRefused()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await Enter(doc);
        using var s = doc.BeginBrushStroke(Stroke(BrushToolKind.Brush, Black));
        Points(s, (100, 100), (101, 100));
        await ((InteractiveSession)s).WaitForIdleForTests().WaitAsync(Bound, Ct);

        await Run(doc, new ExitQuickMaskCommand());
        var result = await s.CommitAsync(Ct).WaitAsync(Bound, Ct);

        Assert.False(result.Succeeded);
        Assert.Equal(QuickMaskMessages.TurnedOffMidStroke, result.Failure!.Message);
    }

    [Fact]
    public async Task EnterAStrokeAndExit_AreThreeUndoSteps()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await SelectRect(doc, new RectD(0, 0, 64, 64));
        var original = doc.CurrentRevision.Selection.Active.Bounds;
        await Enter(doc);
        Assert.True((await Paint(doc, Stroke(BrushToolKind.Brush, White), 150, 150)).Succeeded);
        await Run(doc, new ExitQuickMaskCommand());

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.NotNull(doc.CurrentRevision.Selection.QuickMask);
        Assert.Equal(255, MaskAt(doc, 150, 150));
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal(0, MaskAt(doc, 150, 150));
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Null(doc.CurrentRevision.Selection.QuickMask);
        Assert.Equal(original, doc.CurrentRevision.Selection.Active.Bounds);
    }

    // doc 04 §Testing: painting in Quick Mask then exiting equals the equivalent direct mask edit.
    [Fact]
    public async Task PaintingThenExiting_EqualsSettingTheSameMaskDirectly()
    {
        await using var e = NewEngine();
        var painted = await NewDoc(e);
        await SelectRect(painted, new RectD(0, 0, 64, 64));
        await Enter(painted);
        Assert.True((await Paint(painted, Stroke(BrushToolKind.Brush, White), 150, 150)).Succeeded);
        var mask = painted.CurrentRevision.Selection.QuickMask!.Mask;
        await Run(painted, new ExitQuickMaskCommand());

        var direct = await NewDoc(e);
        await Run(direct, new SetSelectionFromMaskCommand(mask, SelectionCombineMode.Replace));

        Assert.Equal(
            direct.CurrentRevision.Selection.Active.Bounds,
            painted.CurrentRevision.Selection.Active.Bounds
        );
        foreach (var (x, y) in new[] { (10, 10), (100, 100), (150, 150), (200, 30) })
            Assert.Equal(
                SelectedAt(direct.CurrentRevision, x, y),
                SelectedAt(painted.CurrentRevision, x, y)
            );
    }
}
