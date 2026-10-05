using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Text;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Text;

public sealed class TextEditSessionTests
{
    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, CancellationToken ct) =>
        e.Documents.CreateAsync(
            new SizeI(400, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            ct
        );

    private static TextStyle Style(double sizePt) =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = sizePt,
            Color = new ColorRgba(0, 0, 0, 255),
            Alignment = TextAlignment.Left,
        };

    private static async Task<LayerId> AddTextLayer(Document doc, string text, CancellationToken ct)
    {
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(10, 40), Style(24))
        );
        s.InsertText(text);
        await s.CommitAsync(ct);
        return doc.CurrentRevision.Root.Children[^1].Id;
    }

    [Fact]
    public async Task HasInk_FollowsTheLiveText_ThroughTypingAndDeleting()
    {
        // The app's tool-switch rule (spec 2.2) commits a session with ink and cancels an empty one,
        // because committing empty would leave a row in the layers panel that composites as nothing.
        // It must ask the engine that question rather than mirroring the text app-side: a mirror has to
        // reproduce grapheme-aware backspace and delete-over-a-selection to stay right.
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(20, 80), Style(24))
        );

        Assert.False(s.HasInk); // a session that has been opened and not typed into

        s.InsertText("hi");
        Assert.True(s.HasInk);

        s.DeleteBackward();
        s.DeleteBackward();
        Assert.False(s.HasInk); // typed and then emptied is empty again, not "was once inked"
    }

    [Fact]
    public async Task HasInk_IsTrue_WhenReEnteringALayerThatAlreadyHasText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "hello", TestContext.Current.CancellationToken);

        using var s = doc.BeginTextEdit(TextEditDescriptor.ForLayer(id));

        Assert.True(s.HasInk);
    }

    [Fact]
    public void HasInk_OnContent_IsTheRuleTheCompositorApplies()
    {
        // One definition of ink, shared: LayerCompositor gates a text layer's rasterization on this
        // same property, so "the app commits what would show up" and "the compositor draws it" cannot
        // drift apart into two rules.
        var empty = new TextContent
        {
            Kind = TextKind.Point,
            Text = "",
            Style = Style(12),
        };
        var inked = empty with { Text = "x" };

        Assert.False(empty.HasInk);
        Assert.True(inked.HasInk);
    }

    [Fact]
    public async Task NewPointText_TypeCommit_ProducesEditableLayer_WithText()
    {
        const string chao = "Chào"; // Vietnamese, 'à' as a + combining grave
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48))
        );
        s.InsertText(chao);
        var result = await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded);
        var layer = Assert.IsType<TextLayer>(doc.CurrentRevision.Root.Children[^1]);
        Assert.Equal(chao, layer.Content.Text);
    }

    // A missing layer id must surface as UnknownLayer, not NotAText — the same split ShapeEditSession draws
    // (a wrong-type code implies a resolved layer of the wrong kind, which a nonexistent id is not).
    [Fact]
    public async Task BeginTextEdit_ForUnknownLayer_ThrowsUnknownLayer()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.ForLayer(new LayerId(9999)))
        );
        Assert.Equal(LayerOperationError.UnknownLayer, ex.Reason);
    }

    [Fact]
    public async Task BeginTextEdit_ForNonTextLayer_ThrowsNotAText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var background = doc.CurrentRevision.Root.Children[0].Id; // the raster background layer
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.ForLayer(background))
        );
        Assert.Equal(LayerOperationError.NotAText, ex.Reason);
    }

    [Fact]
    public async Task MoveCaret_DoesNotSplitGraphemeCluster()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("áb"); // 'á' as a + combining acute (2 UTF-16 units, one cluster), then 'b'
        s.MoveCaret(CaretMove.DocStart, extend: false);

        s.MoveCaret(CaretMove.Char, extend: false); // one grapheme forward: past the whole cluster
        Assert.Equal(2, s.CaretUtf16);
    }

    [Fact]
    public async Task MoveCaret_CharBack_DoesNotSplitGraphemeCluster()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("áb"); // 'á' as a + combining acute (2 UTF-16 units, one cluster), then 'b'; caret at 3

        s.MoveCaret(CaretMove.CharBack, extend: false); // one grapheme back: past 'b' only
        Assert.Equal(2, s.CaretUtf16);

        s.MoveCaret(CaretMove.CharBack, extend: false); // one grapheme back: past the whole cluster, never 1
        Assert.Equal(0, s.CaretUtf16);
    }

    [Fact]
    public async Task MoveCaret_WordBack_NavigatesMultiWordLine()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("hello world"); // caret at end (11)

        s.MoveCaret(CaretMove.WordBack, extend: false);
        Assert.Equal(6, s.CaretUtf16); // start of "world"

        s.MoveCaret(CaretMove.WordBack, extend: false);
        Assert.Equal(0, s.CaretUtf16); // start of "hello"
    }

    [Fact]
    public async Task MoveCaret_CharBack_Extend_BuildsBackwardSelection()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("Hello"); // caret at end (5), anchor also 5

        s.MoveCaret(CaretMove.CharBack, extend: true);
        Assert.Equal((4, 1), s.SelectionUtf16); // anchor pinned at 5, caret stepped back to 4

        s.MoveCaret(CaretMove.CharBack, extend: true);
        Assert.Equal((3, 2), s.SelectionUtf16); // selection grows leftward, anchor still fixed at 5
    }

    // extend:false Char/CharBack over an active selection collapses to the near edge (standard editor
    // convention: Right/Char collapses to the selection END, Left/CharBack to the selection START) instead
    // of also stepping once more from wherever the caret currently sits.
    [Fact]
    public async Task MoveCaret_ExtendFalse_OverSelection_CollapsesToNearEdge()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("Hello World"); // caret at end (11)
        s.MoveCaret(CaretMove.DocStart, extend: false);
        for (int i = 0; i < 5; i++)
            s.MoveCaret(CaretMove.Char, extend: true); // select [0,5) = "Hello"
        Assert.Equal((0, 5), s.SelectionUtf16);

        s.MoveCaret(CaretMove.Char, extend: false); // collapses to selection END (5), no extra step to 6
        Assert.Equal(5, s.CaretUtf16);

        s.MoveCaret(CaretMove.DocStart, extend: false);
        for (int i = 0; i < 5; i++)
            s.MoveCaret(CaretMove.Char, extend: true); // re-select [0,5)
        s.MoveCaret(CaretMove.CharBack, extend: false); // collapses to selection START (0), no extra step
        Assert.Equal(0, s.CaretUtf16);
    }

    [Fact]
    public async Task DeleteBackward_RemovesWholeGraphemeCluster()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("áb"); // 'á' (a + combining acute) then 'b'; caret at end (index 3)

        s.DeleteBackward(); // deletes 'b' only
        Assert.Equal("á", s.CurrentText);
        Assert.Equal(2, s.CaretUtf16);

        s.DeleteBackward(); // deletes the whole 2-unit combining cluster, never half of it
        Assert.Equal("", s.CurrentText);
        Assert.Equal(0, s.CaretUtf16);
    }

    [Fact]
    public async Task CommitEmptyNewLayer_DiscardsIt()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48))
        );
        var result = await s.CommitAsync(TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded); // empty commit is a successful no-op
        Assert.Same(before, doc.CurrentRevision); // nothing published
        Assert.Single(doc.CurrentRevision.Root.Children); // only the background raster
    }

    [Fact]
    public async Task Cancel_RestoresPreSessionRevision()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var s = doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("scratch");
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);

        // The document is still functional after a cancelled session (no refcount corruption).
        var id = await AddTextLayer(doc, "after", TestContext.Current.CancellationToken);
        Assert.Equal("after", ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Text);
    }

    [Fact]
    public async Task ForLayer_ReEntry_EditsExistingLayer_InOneEntry()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "Hi", TestContext.Current.CancellationToken);

        using (var s = doc.BeginTextEdit(TextEditDescriptor.ForLayer(id)))
        {
            s.InsertText("!"); // caret starts at end of "Hi"
            await s.CommitAsync(TestContext.Current.CancellationToken);
        }

        var layer = (TextLayer)doc.CurrentRevision.FindLayer(id)!;
        Assert.Equal("Hi!", layer.Content.Text);

        // The whole edit is one undo step: undoing once returns to the text it started from.
        Assert.True((await doc.History.UndoAsync(TestContext.Current.CancellationToken)).Succeeded);
        Assert.Equal("Hi", ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Text);
        Assert.True(doc.History.CanUndo); // the layer's own creation is still there: one entry was undone
    }

    [Fact]
    public async Task SetSelectionRunStyle_RoundTrips_InCommittedContent()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var overrides = new RunStyleOverrides(
            FontFamily: null,
            Weight: new FontWeight(700),
            Style: null,
            SizePt: null,
            Color: null,
            TrackingPerMille: null,
            BaselineShiftPt: null
        );
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48))
        );
        s.InsertText("Hello");
        s.SelectAll();
        s.SetSelectionRunStyle(overrides);
        await s.CommitAsync(TestContext.Current.CancellationToken);

        var layer = (TextLayer)doc.CurrentRevision.Root.Children[^1];
        Assert.Contains(
            layer.Content.Runs,
            r => r.StartUtf16 == 0 && r.LengthUtf16 == 5 && r.Overrides == overrides
        );
    }

    // Pins the traced ShiftRunsForInsert/ShiftRunsForDelete behavior (review adjudication b): an insert
    // before the run's start shifts it wholesale, then a delete whose range starts before the run but ends
    // inside it (spanning the run's start boundary) clamps the surviving remainder to the un-deleted tail.
    [Fact]
    public async Task SetSelectionRunStyle_ReindexedAcrossInsertBeforeAndOverlappingDelete()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var overrides = new RunStyleOverrides(
            FontFamily: null,
            Weight: new FontWeight(700),
            Style: null,
            SizePt: null,
            Color: null,
            TrackingPerMille: null,
            BaselineShiftPt: null
        );
        using var s = doc.BeginTextEdit(
            TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48))
        );
        s.InsertText("Hello World"); // caret at end (11)
        for (int i = 0; i < 5; i++)
            s.MoveCaret(CaretMove.CharBack, extend: true); // select [6,11) = "World"
        s.SetSelectionRunStyle(overrides); // run: Start=6, Length=5

        s.MoveCaret(CaretMove.DocStart, extend: false);
        s.InsertText("Hi "); // insert BEFORE the run: "Hi Hello World" (len 14); run shifts to Start=9

        for (int i = 0; i < 4; i++)
            s.MoveCaret(CaretMove.Char, extend: false); // caret 3 -> 7
        for (int i = 0; i < 4; i++)
            s.MoveCaret(CaretMove.Char, extend: true); // select [7,11), overlapping the run's [9,14) start
        s.DeleteForward(); // deletes the overlapping span; run's surviving remainder shifts to Start=7, Length=3

        await s.CommitAsync(TestContext.Current.CancellationToken);
        var layer = (TextLayer)doc.CurrentRevision.Root.Children[^1];
        Assert.Equal("Hi Hellrld", layer.Content.Text);
        Assert.Contains(
            layer.Content.Runs,
            r => r.StartUtf16 == 7 && r.LengthUtf16 == 3 && r.Overrides == overrides
        );
    }

    [Fact]
    public async Task MoveCaret_UpDown_NavigatesLines()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48)));
        s.InsertText("ab\ncd"); // two lines; 'c' is at UTF-16 index 3
        s.MoveCaret(CaretMove.DocStart, extend: false);

        s.MoveCaret(CaretMove.Down, extend: false);
        Assert.Equal(3, s.CaretUtf16); // start of the second line

        s.MoveCaret(CaretMove.Up, extend: false);
        Assert.Equal(0, s.CaretUtf16); // back to the first line
    }

    [Fact]
    public async Task SetCaretFromPoint_HitTestsToBoundaryPositions()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var anchor = new PointD(20, 80);
        using var s = (TextEditSession)
            doc.BeginTextEdit(TextEditDescriptor.NewPointText(anchor, Style(48)));
        s.InsertText("Hello");

        s.SetCaretFromPoint(new PointD(anchor.X - 10, anchor.Y + 2), extend: false);
        Assert.Equal(0, s.CaretUtf16); // left of the text → start

        s.SetCaretFromPoint(new PointD(anchor.X + 5000, anchor.Y + 2), extend: false);
        Assert.Equal(5, s.CaretUtf16); // right of the text → end
    }

    [Fact]
    public async Task BeginTextEdit_ForLayer_NonTextLayer_Throws()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var background = doc.CurrentRevision.Root.Children[0].Id;
        Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.ForLayer(background))
        );
    }

    [Fact]
    public async Task BeginTextEdit_ForLayer_LockedLayer_Throws()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "locked", TestContext.Current.CancellationToken);
        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Locks: LayerLocks.Pixels)),
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Throws<LayerLockedException>(() =>
            doc.BeginTextEdit(TextEditDescriptor.ForLayer(id))
        );
    }

    [Fact]
    public async Task BeginTextEdit_PinsBaseline_ReleasedExactlyOnce()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var beforeRc = before.RefCount;
        using (
            var s = doc.BeginTextEdit(
                TextEditDescriptor.NewPointText(new PointD(20, 80), Style(48))
            )
        )
        {
            Assert.Equal(beforeRc + 1, before.RefCount); // publishing ref + session pin
            s.InsertText("x");
            var res = await s.CommitAsync(TestContext.Current.CancellationToken);
            Assert.True(res.Succeeded);
        }

        // Pin released exactly once — the document is still functional (no leak, no use-after-free).
        var id = await AddTextLayer(doc, "ok", TestContext.Current.CancellationToken);
        Assert.Equal("ok", ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Text);
    }

    [Fact]
    public async Task SetTextContentCommand_ReplacesContent_AndRejectsNonText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "old", TestContext.Current.CancellationToken);

        var replacement = new TextContent
        {
            Kind = TextKind.Point,
            Text = "new",
            Style = Style(24),
        };
        var ok = await doc.ExecuteAsync(
            new SetTextContentCommand(id, replacement),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(ok.Succeeded);
        Assert.Equal("new", ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Text);

        var background = doc.CurrentRevision.Root.Children[0].Id;
        var bad = await doc.ExecuteAsync(
            new SetTextContentCommand(background, replacement),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(bad.Succeeded);
        Assert.Equal(nameof(LayerOperationError.NotAText), bad.Failure!.Code);
    }

    [Fact]
    public async Task SetTextLayerStyleCommand_ReplacesStyle_AndRejectsNonText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "styled", TestContext.Current.CancellationToken);

        var ok = await doc.ExecuteAsync(
            new SetTextLayerStyleCommand(id, Style(72)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(ok.Succeeded);
        Assert.Equal(72, ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Style.SizePt);

        var background = doc.CurrentRevision.Root.Children[0].Id;
        var bad = await doc.ExecuteAsync(
            new SetTextLayerStyleCommand(background, Style(72)),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(nameof(LayerOperationError.NotAText), bad.Failure!.Code);
    }

    [Fact]
    public async Task SetContentTransformCommand_ReplacesTransform_AndRejectsNonText()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddTextLayer(doc, "moved", TestContext.Current.CancellationToken);

        var m = Matrix3x2D.Translation(5, 7);
        var ok = await doc.ExecuteAsync(
            new SetContentTransformCommand(id, m),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(ok.Succeeded);
        Assert.Equal(m, ((TextLayer)doc.CurrentRevision.FindLayer(id)!).Content.Transform);

        var background = doc.CurrentRevision.Root.Children[0].Id;
        var bad = await doc.ExecuteAsync(
            new SetContentTransformCommand(background, m),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.Equal(nameof(LayerOperationError.NotAText), bad.Failure!.Code);
    }
}
