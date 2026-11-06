// tests/Darkraise.Imaging.Editor.Tests/Tools/TypeToolControllerTests.cs
using System.Collections.Immutable;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// FR-TXT-01: click and type and words appear; drag a box and they wrap inside it; Escape cancels and
/// Ctrl+Enter commits.
///
/// <para>Driven against <see cref="FakeDocumentTextPort"/> rather than a real engine document, because
/// what these pin is the GESTURE — which descriptor a click chose, where the caret was asked to land,
/// whether a tool switch committed or cancelled. That the engine then does the right thing with each
/// descriptor is <c>DocumentTextPortTests</c>' job, against a real document.</para>
/// </summary>
public sealed class TypeToolControllerTests
{
    private const int VkBack = 0x08;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkDelete = 0x2E;

    private static TextStyle Style() =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = 24,
            Color = new ColorRgba(0, 0, 0, 255),
            Alignment = TextAlignment.Left,
        };

    private static CanvasPointerEvent At(double x, double y, KeyModifiers mods = KeyModifiers.None, int clickCount = 1) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, mods, clickCount);

    private sealed record Harness(
        TypeToolController Tool,
        FakeDocumentTextPort Port,
        List<string> Reports,
        FakeTransformPort Hits,
        TextOptionsViewModel Strip
    );

    private static Harness New(LayerId? target = null, Action? selectNextAddedLayers = null, Action? forgetNextAddedLayers = null)
    {
        var port = new FakeDocumentTextPort();
        var hits = new FakeTransformPort();
        var reports = new List<string>();
        var strip = new TextOptionsViewModel();
        var tool = new TypeToolController(ToolId.Type, strip, reports.Add);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => target,
                GetTransform: () => hits,
                GetText: () => port,
                SelectNextAddedLayers: selectNextAddedLayers,
                ForgetNextAddedLayers: forgetNextAddedLayers
            )
        );
        return new Harness(tool, port, reports, hits, strip);
    }

    /// <summary>A click: press and release at the same place, with no movement between.</summary>
    private static void Click(TypeToolController tool, double x, double y)
    {
        tool.PointerDown(At(x, y));
        tool.PointerUp(At(x, y));
    }

    /// <summary>A drag past the threshold, which is what separates a box from a click.</summary>
    private static void Drag(TypeToolController tool, double x1, double y1, double x2, double y2)
    {
        tool.PointerDown(At(x1, y1));
        tool.PointerMove(At(x2, y2));
        tool.PointerUp(At(x2, y2));
    }

    // ---- creating ----

    [Fact]
    public void AClickStartsPointText_AtTheClick()
    {
        var h = New();

        Click(h.Tool, 40, 60);

        Assert.Equal(new PointD(40, 60), h.Port.LastPointAnchor);
        Assert.Null(h.Port.LastParagraphBox);
        Assert.NotNull(h.Tool.LiveSession);
    }

    [Fact]
    public void ADragStartsParagraphText_InTheDraggedBox()
    {
        var h = New();

        Drag(h.Tool, 10, 20, 130, 110);

        Assert.Equal(new RectD(10, 20, 120, 90), h.Port.LastParagraphBox);
        Assert.Null(h.Port.LastPointAnchor);
    }

    [Fact]
    public void ABoxDraggedUpAndLeft_IsNormalised_RatherThanNegative()
    {
        // A person drags in whatever direction suits them. RectD with a negative width would reach the
        // engine as a box nothing can wrap inside.
        var h = New();

        Drag(h.Tool, 130, 110, 10, 20);

        Assert.Equal(new RectD(10, 20, 120, 90), h.Port.LastParagraphBox);
    }

    [Fact]
    public void APressAndReleaseWithATinyWobble_IsStillAClick()
    {
        // The threshold is a hand-jitter allowance, not a feature: without it every click made by a
        // human hand would produce a two-pixel paragraph box.
        var h = New();

        h.Tool.PointerDown(At(40, 60));
        h.Tool.PointerMove(At(41, 61));
        h.Tool.PointerUp(At(41, 61));

        Assert.NotNull(h.Port.LastPointAnchor);
        Assert.Null(h.Port.LastParagraphBox);
    }

    [Fact]
    public void NoSessionStartsUntilThePointerIsReleased()
    {
        // Which gesture this is cannot be known at press time — that is the whole reason the decision
        // waits for the release.
        var h = New();

        h.Tool.PointerDown(At(40, 60));

        Assert.Empty(h.Port.Handles);
    }

    [Fact]
    public void TheStyleTheStripHolds_IsWhatANewSessionOpensWith()
    {
        var h = New();
        h.Strip.FontFamily = "Consolas";
        h.Strip.SizePt = 42;

        Click(h.Tool, 40, 60);

        Assert.Equal("Consolas", h.Port.LastStyle!.FontFamily);
        Assert.Equal(42, h.Port.LastStyle.SizePt);
    }

    // ---- typing ----

    [Fact]
    public void TypedCharactersReachTheSession()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        h.Tool.HandleChar('h');
        h.Tool.HandleChar('i');

        Assert.Equal("hi", h.Port.LastHandle!.Inserted);
    }

    [Fact]
    public void TypingWithNoSessionOpen_IsDropped_NotThrown()
    {
        var h = New();

        h.Tool.HandleChar('h');

        Assert.Empty(h.Port.Handles);
    }

    [Fact]
    public void BackspaceAndDelete_ReachTheirOwnEngineOperations()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        Assert.True(h.Tool.HandleKey(new KeyChord(VkBack, false, false, false)));
        Assert.True(h.Tool.HandleKey(new KeyChord(VkDelete, false, false, false)));

        Assert.Equal(1, h.Port.LastHandle!.Backspaces);
        Assert.Equal(1, h.Port.LastHandle.Deletes);
    }

    [Theory]
    [InlineData(VkLeft, CaretMove.CharBack)]
    [InlineData(VkRight, CaretMove.Char)]
    [InlineData(VkUp, CaretMove.Up)]
    [InlineData(VkDown, CaretMove.Down)]
    [InlineData(VkHome, CaretMove.LineStart)]
    [InlineData(VkEnd, CaretMove.LineEnd)]
    public void TheArrowFamilyMapsToCaretMoves(int keyCode, CaretMove expected)
    {
        var h = New();
        Click(h.Tool, 40, 60);

        Assert.True(h.Tool.HandleKey(new KeyChord(keyCode, false, false, false)));

        Assert.Equal((expected, false), Assert.Single(h.Port.LastHandle!.CaretMoves));
    }

    [Fact]
    public void ShiftExtendsTheSelection_RatherThanMovingTheCaret()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        h.Tool.HandleKey(new KeyChord(VkRight, false, true, false));

        Assert.Equal((CaretMove.Char, true), Assert.Single(h.Port.LastHandle!.CaretMoves));
    }

    [Fact]
    public void CtrlWithLeftAndRight_MovesByWord()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        h.Tool.HandleKey(new KeyChord(VkRight, true, false, false));
        h.Tool.HandleKey(new KeyChord(VkLeft, true, false, false));

        Assert.Equal([(CaretMove.Word, false), (CaretMove.WordBack, false)], h.Port.LastHandle!.CaretMoves);
    }

    [Fact]
    public void WithNoSessionOpen_NoKeyIsSwallowed()
    {
        // A tool that claimed keys it had no use for would take Escape from whatever else wants it and
        // Tab traversal with it.
        var h = New();

        Assert.False(h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false)));
        Assert.False(h.Tool.HandleKey(new KeyChord(VkLeft, false, false, false)));
        Assert.False(h.Tool.HandleKey(new KeyChord(VkBack, false, false, false)));
    }

    [Fact]
    public void APlainEnterInsertsALineBreak_RatherThanCommitting()
    {
        // Ctrl+Enter is FR-TXT-01's commit gesture precisely so a plain Enter can still be a newline,
        // which is what a person typing a paragraph expects of it.
        var h = New();
        Click(h.Tool, 40, 60);

        Assert.True(h.Tool.HandleKey(new KeyChord(VkReturn, false, false, false)));

        Assert.Equal("\n", h.Port.LastHandle!.Inserted);
        Assert.Equal(0, h.Port.LastHandle.Commits);
    }

    // ---- settling ----

    [Fact]
    public async Task CtrlEnterCommits()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');

        Assert.True(h.Tool.HandleKey(new KeyChord(VkReturn, true, false, false)));
        await h.Tool.SettleForTest();

        Assert.Equal(1, h.Port.LastHandle!.Commits);
        Assert.Equal(0, h.Port.LastHandle.Cancels);
        Assert.Null(h.Tool.LiveSession);
    }

    [Fact]
    public void EscapeCancels_AndLeavesNothingBehind()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');

        Assert.True(h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false)));

        Assert.Equal(1, h.Port.LastHandle!.Cancels);
        Assert.Equal(0, h.Port.LastHandle.Commits);
        Assert.Null(h.Tool.LiveSession);
    }

    [Fact]
    public async Task ClickingOutsideTheText_CommitsAndStartsAFreshSessionAtTheClick()
    {
        // Photoshop's behaviour, and the spec's: the alternative silently discards what was typed.
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));
        var first = h.Port.LastHandle;

        Click(h.Tool, 300, 200);
        await h.Tool.SettleForTest();

        Assert.Equal(1, first.Commits);
        Assert.Equal(2, h.Port.Handles.Count);
        Assert.Equal(new PointD(300, 200), h.Port.LastPointAnchor);
    }

    [Fact]
    public void ClickingInsideTheText_MovesTheCaret_RatherThanStartingASecondSession()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));

        Click(h.Tool, 60, 50);

        Assert.Single(h.Port.Handles);
        Assert.Equal((new PointD(60, 50), false), Assert.Single(h.Port.LastHandle.CaretPoints));
    }

    [Fact]
    public void ShiftClickingInsideTheText_ExtendsTheSelection()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));

        h.Tool.PointerDown(At(60, 50, KeyModifiers.Shift));
        h.Tool.PointerUp(At(60, 50, KeyModifiers.Shift));

        Assert.Equal((new PointD(60, 50), true), Assert.Single(h.Port.LastHandle.CaretPoints));
    }

    [Fact]
    public async Task SwitchingTools_CommitsASessionThatHasInk()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');
        var handle = h.Port.LastHandle!;

        h.Tool.Deactivate();
        await h.Tool.SettleForTest();

        Assert.Equal(1, handle.Commits);
        Assert.Equal(0, handle.Cancels);
    }

    [Fact]
    public void SwitchingTools_CancelsAnEmptySession()
    {
        // Committing empty would leave a row in the layers panel that composites as nothing — a layer
        // the person never asked for and cannot see. The engine's own HasInk draws the line.
        var h = New();
        Click(h.Tool, 40, 60);
        var handle = h.Port.LastHandle!;

        h.Tool.Deactivate();

        Assert.Equal(1, handle.Cancels);
        Assert.Equal(0, handle.Commits);
    }

    [Fact]
    public void AbandoningTheGesture_CancelsEvenWhenThereIsInk()
    {
        // The document-switch and window-close path. A session is pinned to one revision of one
        // document; carrying it across is not meaningful, so it is discarded rather than committed
        // into whatever happens to be in front now.
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');
        var handle = h.Port.LastHandle!;

        h.Tool.AbandonGesture();

        Assert.Equal(1, handle.Cancels);
        Assert.Equal(0, handle.Commits);
    }

    [Fact]
    public void EveryOtherTool_TreatsAbandonAsADeactivate()
    {
        // The default interface method. Without it, adding a distinct abandon path would silently do
        // nothing on the seventeen controllers that never heard of it.
        var brush = new BrushToolController(
            ToolId.Brush,
            Darkraise.Imaging.Ops.Paint.BrushToolKind.Brush,
            new BrushOptionsViewModel(ToolId.Brush)
        );

        ((IToolController)brush).AbandonGesture(); // must not throw, and must not need a live context
    }

    [Fact]
    public void TheOverlayIsOnlyPaintedWhileASessionIsLive()
    {
        var h = New();
        Assert.False(((IToolController)h.Tool).PaintsOverlay);

        Click(h.Tool, 40, 60);
        Assert.True(((IToolController)h.Tool).PaintsOverlay);

        h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false));
        Assert.False(((IToolController)h.Tool).PaintsOverlay);
    }

    [Fact]
    public void WithNoTextPortAtAll_AClickIsInert()
    {
        // The welcome view is up, or the active document changed between the press and the release.
        var tool = new TypeToolController(ToolId.Type, new TextOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null
            )
        );

        Click(tool, 40, 60);

        Assert.Null(tool.LiveSession);
    }

    // ---- the on-canvas overlay ----

    [Fact]
    public void TheOverlayConvertsDocumentGeometryToDips_AtTheViewsScaleAndOrigin()
    {
        // The engine publishes caret and selection rectangles in DOCUMENT space; IDrawingContext draws
        // in DIPs. CanvasViewState.DocumentToScreen answers in PHYSICAL device pixels, so the dpiScale
        // division is what stands between a caret drawn at the right place and one drawn 1.5x too far
        // out on a 150% display - the same conversion, and the same trap, as BrushToolController's
        // outline.
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(
            new TextEditGeometry(
                new RectD(100, 200, 2, 30),
                [new RectD(100, 200, 60, 30)],
                new RectD(100, 200, 60, 30),
                BoxOverflow: false
            )
        );

        var view = new CanvasViewState(2.0, new PointD(50, 100));
        var chrome = h.Tool.ChromeFor(view, dpiScale: 2.0);

        // Document (100,200) with origin (50,100) at 2x is physical (100,200), which is (50,100) DIPs.
        Assert.NotNull(chrome);
        Assert.Equal(50.0, chrome.Value.Caret.X, 3);
        Assert.Equal(100.0, chrome.Value.Caret.Y, 3);
        Assert.Equal(2.0, chrome.Value.Caret.Width, 3); // 2 document px * 2x zoom / 2x dpi
        Assert.Equal(30.0, chrome.Value.Caret.Height, 3);
        Assert.Equal(60.0, Assert.Single(chrome.Value.Selection).Width, 3);
    }

    [Fact]
    public void ThereIsNoChromeBeforeTheFirstLayoutPass_NorAfterTheSessionEnds()
    {
        var h = New();
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        Assert.Null(h.Tool.ChromeFor(view, 1.0));

        Click(h.Tool, 40, 60);
        Assert.Null(h.Tool.ChromeFor(view, 1.0)); // a session, but the engine has not laid it out yet

        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));
        Assert.NotNull(h.Tool.ChromeFor(view, 1.0));

        h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false));
        Assert.Null(h.Tool.ChromeFor(view, 1.0));
    }

    [Fact]
    public void ABoxTextsBoundsAreDrawn_AndAPointTextsAreNot()
    {
        // A paragraph box is a thing the person dragged and can see the edges of; point text has no
        // box, and drawing its layout extent as one would invent an affordance that does not exist.
        var box = New();
        Drag(box.Tool, 10, 20, 130, 110);
        box.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(10, 20, 120, 90)));
        var point = New();
        Click(point.Tool, 40, 60);
        point.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));

        var view = new CanvasViewState(1.0, new PointD(0, 0));

        Assert.Equal(new RectD(10, 20, 120, 90), box.Tool.ChromeFor(view, 1.0)!.Value.Box);
        Assert.Null(point.Tool.ChromeFor(view, 1.0)!.Value.Box);
    }

    [Fact]
    public void TheDraggedBoxIsVisibleWhileItIsBeingDragged()
    {
        // Without it a person dragging a text box sees nothing at all until they let go.
        var h = New();

        h.Tool.PointerDown(At(10, 20));
        h.Tool.PointerMove(At(130, 110));

        Assert.Equal(new RectD(10, 20, 120, 90), h.Tool.PendingBox);
        h.Tool.PointerUp(At(130, 110));
        Assert.Null(h.Tool.PendingBox);
    }

    [Fact]
    public void TheCaretBlinks_AndStopsBlinkingWhileTextIsSelected()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        Assert.True(h.Tool.ChromeFor(view, 1.0)!.Value.CaretVisible);
        ((IToolController)h.Tool).OnFrameTick(CaretBlink.HalfPeriodMs + 1);
        Assert.False(h.Tool.ChromeFor(view, 1.0)!.Value.CaretVisible);

        // A selection arriving holds it steady, however long the tick.
        h.Port.LastHandle.RaiseGeometry(
            new TextEditGeometry(
                new RectD(40, 40, 2, 30),
                [new RectD(40, 40, 20, 30)],
                new RectD(40, 40, 50, 30),
                BoxOverflow: false
            )
        );
        ((IToolController)h.Tool).OnFrameTick(CaretBlink.HalfPeriodMs * 4);
        Assert.True(h.Tool.ChromeFor(view, 1.0)!.Value.CaretVisible);
    }

    [Fact]
    public void TypingRestartsTheBlink_SoTheCaretIsSolidWhileSomeoneTypes()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));
        var view = new CanvasViewState(1.0, new PointD(0, 0));
        ((IToolController)h.Tool).OnFrameTick(CaretBlink.HalfPeriodMs + 1);
        Assert.False(h.Tool.ChromeFor(view, 1.0)!.Value.CaretVisible); // the premise: it really was off

        h.Tool.HandleChar('x');

        Assert.True(h.Tool.ChromeFor(view, 1.0)!.Value.CaretVisible);
    }

    [Fact]
    public void FrameTicksAreOnlyAskedForWhileASessionIsLive()
    {
        // The canvas repaints at the scheduler's cadence for as long as a tool wants ticks. A tool that
        // never gave them back would keep a document with nothing animating repainting forever.
        var h = New();
        Assert.False(((IToolController)h.Tool).WantsFrameTicks);

        Click(h.Tool, 40, 60);
        Assert.True(((IToolController)h.Tool).WantsFrameTicks);

        h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false));
        Assert.False(((IToolController)h.Tool).WantsFrameTicks);
    }

    // ---- re-entry ----

    [Fact]
    public void DoubleClickingATextLayer_ReOpensIt_AtThePointClicked()
    {
        // The caret has to land where the person clicked, not at the start of the text, which is
        // what the hit point on the descriptor is for.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);

        h.Tool.PointerDown(At(80, 90, clickCount: 2));

        Assert.Equal(new LayerId(7), h.Port.LastReEnteredLayer);
        Assert.Equal(new PointD(80, 90), h.Port.LastHitPoint);
        Assert.NotNull(h.Tool.LiveSession);
    }

    [Fact]
    public void ADoubleClickOnANonTextLayer_StartsNothing_AndSaysWhy()
    {
        // Double-clicking a photograph with the Type tool is a routine thing to do. The engine
        // throws NotAText from the session constructor; the port turns that into a refusal, and this
        // is what the refusal is for.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);
        h.Port.RefuseReEntryWith = "Layer 7 is not a text layer";

        h.Tool.PointerDown(At(80, 90, clickCount: 2));

        Assert.Null(h.Tool.LiveSession);
        Assert.Equal("Layer 7 is not a text layer", Assert.Single(h.Reports));
    }

    [Fact]
    public void AClickWithoutATextBackend_ReportsAndStartsNothing()
    {
        var h = New();
        h.Port.RefuseNewWith = "Text editing needs a text backend; set EngineOptions.Text.";

        h.Tool.PointerDown(At(80, 90));
        h.Tool.PointerUp(At(80, 90));

        Assert.Null(h.Tool.LiveSession);
        Assert.Equal("Text editing needs a text backend; set EngineOptions.Text.", Assert.Single(h.Reports));
    }

    [Fact]
    public void ARefusalIsRecognisedByItsType_WhateverItsWording()
    {
        var h = New();
        h.Port.RefuseNewWith = "Kein Textmodul installiert.";

        h.Tool.PointerDown(At(80, 90));
        h.Tool.PointerUp(At(80, 90));

        Assert.Null(h.Tool.LiveSession);
        Assert.Equal("Kein Textmodul installiert.", Assert.Single(h.Reports));
    }

    [Fact]
    public void ADoubleClickOnBareCanvas_StartsNothing()
    {
        var h = New(); // nothing under the point at all

        h.Tool.PointerDown(At(80, 90, clickCount: 2));

        Assert.Null(h.Tool.LiveSession);
        Assert.Null(h.Port.LastReEnteredLayer);
    }

    [Fact]
    public void TheReleaseAfterADoubleClick_DoesNotOpenASecondSession()
    {
        // The framework raises the double-click pass IN ADDITION to the press, and a real WM_LBUTTONUP
        // still follows. Without clearing the press bookkeeping, that release would open a point-text
        // session directly on top of the layer just re-entered.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);

        h.Tool.PointerDown(At(80, 90, clickCount: 2));
        h.Tool.PointerUp(At(80, 90));

        Assert.Single(h.Port.Handles);
        Assert.Null(h.Port.LastPointAnchor);
    }

    [Fact]
    public async Task ADoubleClickSettlesTheSessionTheFirstClickOpened()
    {
        // A double-click on empty canvas runs the single click first, which opens an empty point-text
        // session. It has no ink, so it cancels and leaves no history entry - but it must not be left
        // holding the document's one interactive slot while the re-entry tries to take it.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);
        Click(h.Tool, 80, 90);
        var first = h.Port.LastHandle!;

        h.Tool.PointerDown(At(80, 90, clickCount: 2));
        await h.Tool.SettleForTest();

        Assert.Equal(1, first.Cancels);
        Assert.Equal(0, first.Commits);
        Assert.Equal(2, h.Port.Handles.Count);
    }

    [Fact]
    public void DoubleClickingInsideLiveText_SelectsAWord_RatherThanReOpeningAnything()
    {
        // What the gesture means in every text field on this desktop. Without it, a double-click
        // inside text someone is still typing would commit it and re-enter - visibly wrong.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(40, 40, 50, 30)));

        h.Tool.PointerDown(At(60, 50, clickCount: 2));

        Assert.Single(h.Port.Handles); // no second session
        Assert.Equal([(CaretMove.WordBack, false), (CaretMove.Word, true)], h.Port.LastHandle.CaretMoves);
    }

    [Fact]
    public void AReEnteredParagraphLayerDrawsItsBox_AndAReEnteredPointTextDoesNot()
    {
        // Which kind a re-entered layer is, is known only to the engine - the app never saw the click
        // that created it. Tracking it on this side would be a guess.
        var view = new CanvasViewState(1.0, new PointD(0, 0));

        var box = New();
        box.Hits.HitTest = _ => new LayerId(7);
        box.Port.NextKind = TextKind.Paragraph;
        box.Tool.PointerDown(At(80, 90, clickCount: 2));
        box.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(10, 20, 120, 90)));
        Assert.Equal(new RectD(10, 20, 120, 90), box.Tool.ChromeFor(view, 1.0)!.Value.Box);

        var point = New();
        point.Hits.HitTest = _ => new LayerId(7);
        point.Port.NextKind = TextKind.Point;
        point.Tool.PointerDown(At(80, 90, clickCount: 2));
        point.Port.LastHandle!.RaiseGeometry(Geometry(new RectD(10, 20, 120, 90)));
        Assert.Null(point.Tool.ChromeFor(view, 1.0)!.Value.Box);
    }

    // ---- the styling strip writes through the open session (spec 2.4) ----

    [Fact]
    public void AStripChangeWithASessionOpen_RestylesTheLayerLive()
    {
        // Live preview is the session's own state: SetLayerStyle mutates the live edit, so the
        // canvas shows it at once and a cancel reverts it with everything else, off the pinned
        // baseline, for free.
        var h = New();
        Click(h.Tool, 40, 60);

        h.Strip.SizePt = 48;

        Assert.Equal(48, Assert.Single(h.Port.LastHandle!.LayerStyles).SizePt);
        Assert.Empty(h.Port.LastHandle.RunStyles);
    }

    [Fact]
    public void AStripChangeWithTextSelected_RestylesTheSelectionInstead()
    {
        // Restyling one word in a paragraph is what a selection means. Writing the layer style here
        // would silently restyle the whole thing.
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(
            new TextEditGeometry(
                new RectD(40, 40, 2, 30),
                [new RectD(40, 40, 20, 30)],
                new RectD(40, 40, 50, 30),
                BoxOverflow: false
            )
        );

        h.Strip.SizePt = 48;

        Assert.Equal(48, Assert.Single(h.Port.LastHandle.RunStyles).SizePt);
        Assert.Empty(h.Port.LastHandle.LayerStyles);
    }

    [Fact]
    public void AStripChangeWithNothingOpen_TouchesNoSession_AndIsWhatTheNextOneOpensWith()
    {
        var h = New();

        h.Strip.FontFamily = "Georgia";

        Assert.Empty(h.Port.Handles);
        Click(h.Tool, 40, 60);
        Assert.Equal("Georgia", h.Port.LastStyle!.FontFamily);
    }

    [Fact]
    public void AStripChangeAfterTheSessionEnded_TouchesTheClosedSessionNotAtAll()
    {
        // The subscription outlives any one session, so this is the case that would write into a
        // cancelled edit if the handler did not check.
        var h = New();
        Click(h.Tool, 40, 60);
        var handle = h.Port.LastHandle!;
        h.Tool.HandleKey(new KeyChord(VkEscape, false, false, false));

        h.Strip.SizePt = 48;

        Assert.Empty(handle.LayerStyles);
        Assert.Empty(handle.RunStyles);
    }

    [Fact]
    public void EveryStylePropertyReachesTheRunOverride()
    {
        // A per-run override with a null field means "leave this run as it was", which is not what
        // moving a control means — so every field the strip has a control for must be filled in.
        var h = New();
        Click(h.Tool, 40, 60);
        h.Port.LastHandle!.RaiseGeometry(
            new TextEditGeometry(
                new RectD(40, 40, 2, 30),
                [new RectD(40, 40, 20, 30)],
                new RectD(40, 40, 50, 30),
                BoxOverflow: false
            )
        );

        h.Strip.FontFamily = "Consolas";

        var run = h.Port.LastHandle.RunStyles[^1];
        Assert.Equal("Consolas", run.FontFamily);
        Assert.NotNull(run.Weight);
        Assert.NotNull(run.Style);
        Assert.NotNull(run.SizePt);
        Assert.NotNull(run.Color);
        Assert.NotNull(run.TrackingPerMille);
        // The one field no control offers. Inventing a value for it would move a baseline nobody
        // asked to move.
        Assert.Null(run.BaselineShiftPt);
    }

    [Fact]
    public void ReEnteringALayerShowsThatLayersStyling_NotTheStripsStaleValues()
    {
        // Without this the strip would still read 24pt black over a 48pt red layer, and the next
        // adjustment - an alignment change, say - would write the whole stale style back and silently
        // destroy the size and the colour the person had chosen.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);
        h.Port.NextStyle = Style() with { FontFamily = "Consolas", SizePt = 48, Color = new ColorRgba(255, 0, 0, 255) };

        h.Tool.PointerDown(At(80, 90, clickCount: 2));

        Assert.Equal("Consolas", h.Strip.FontFamily);
        Assert.Equal(48, h.Strip.SizePt);
        Assert.Equal(new ColorRgba(255, 0, 0, 255), h.Strip.Color);
    }

    [Fact]
    public void FillingTheStripFromASession_DoesNotWriteStraightBackIntoIt()
    {
        // The strip's properties raise PropertyChanged, and the write-through listens to exactly that.
        // Reading a session in would otherwise style it with the values just read out of it.
        var h = New();
        h.Hits.HitTest = _ => new LayerId(7);
        h.Port.NextStyle = Style() with { SizePt = 48 };

        h.Tool.PointerDown(At(80, 90, clickCount: 2));

        Assert.Empty(h.Port.LastHandle!.LayerStyles);
        Assert.Empty(h.Port.LastHandle.RunStyles);
    }

    private static TextEditGeometry Geometry(RectD bounds) =>
        new(new RectD(bounds.X, bounds.Y, 1, 20), ImmutableArray<RectD>.Empty, bounds, BoxOverflow: false);

    [Fact]
    public async Task CommittingNewTextSelectsItsLayer()
    {
        int armed = 0;
        var h = New(selectNextAddedLayers: () => armed++);
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');

        h.Tool.HandleKey(new KeyChord(VkReturn, true, false, false));
        await h.Tool.SettleForTest();

        Assert.Equal(1, armed);
    }

    [Fact]
    public async Task CommitLive_CommitsTheTypedText_AndAnswersTrue()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');

        Assert.True(await h.Tool.CommitLiveAsync());

        Assert.Equal(1, h.Port.LastHandle!.Commits);
        Assert.Null(h.Tool.LiveSession);
    }

    [Fact]
    public async Task CommitLive_WithNothingTyped_CancelsAndAnswersTrue()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        Assert.True(await h.Tool.CommitLiveAsync());

        Assert.Equal(1, h.Port.LastHandle!.Cancels);
        Assert.Equal(0, h.Port.LastHandle.Commits);
    }

    [Fact]
    public async Task CommitLive_ARefusedCommit_AnswersFalseAndSaysWhy()
    {
        var h = New();
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');
        h.Port.LastHandle!.CommitRefusal = "The text layer could not be added.";

        Assert.False(await h.Tool.CommitLiveAsync());

        Assert.Contains("The text layer could not be added.", h.Reports);
    }

    [Fact]
    public async Task AFailedCommit_SaysWhy_AndDisarmsTheNewLayerSelection()
    {
        int armed = 0,
            forgotten = 0;
        var h = New(selectNextAddedLayers: () => armed++, forgetNextAddedLayers: () => forgotten++);
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');
        h.Port.LastHandle!.CommitRefusal = "The text layer could not be added.";

        Assert.False(await h.Tool.CommitLiveAsync());

        Assert.Equal(1, armed);
        Assert.Equal(1, forgotten);
        Assert.Contains("The text layer could not be added.", h.Reports);
    }

    [Fact]
    public async Task ASuccessfulCommit_LeavesTheNewLayerSelectionArmed()
    {
        int forgotten = 0;
        var h = New(selectNextAddedLayers: () => { }, forgetNextAddedLayers: () => forgotten++);
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('x');

        Assert.True(await h.Tool.CommitLiveAsync());

        Assert.Equal(0, forgotten);
    }

    private static ClipboardService Clipboard(FakeClipboardTransport transport) =>
        new(transport, new FakeClipboardPort(), (_, _) => Task.CompletedTask);

    [Fact]
    public async Task TextCommands_ActOnTheLiveText()
    {
        var h = New();
        var transport = new FakeClipboardTransport { Text = "yz" };
        var clipboard = Clipboard(transport);
        var ct = TestContext.Current.CancellationToken;
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('a');
        var handle = h.Port.LastHandle!;

        await h.Tool.RunTextCommandAsync(CommandId.Paste, clipboard, ct);
        Assert.Equal("ayz", handle.Inserted);

        await h.Tool.RunTextCommandAsync(CommandId.SelectAll, clipboard, ct);
        Assert.Equal(1, handle.SelectAlls);

        await h.Tool.RunTextCommandAsync(CommandId.Copy, clipboard, ct);
        Assert.Equal("ayz", transport.Text);

        transport.Text = null;
        await h.Tool.RunTextCommandAsync(CommandId.Cut, clipboard, ct);
        Assert.Equal("ayz", transport.Text);
        Assert.Equal(1, handle.Backspaces);
    }

    [Fact]
    public async Task APasteLongerThanTheLimit_IsCut_AndTheStatusLineSaysSo()
    {
        var h = New();
        var transport = new FakeClipboardTransport { Text = new string('q', TypeToolController.MaxPastedCharacters + 5) };
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('a');
        var handle = h.Port.LastHandle!;

        await h.Tool.RunTextCommandAsync(CommandId.Paste, Clipboard(transport), TestContext.Current.CancellationToken);

        Assert.Equal(1 + TypeToolController.MaxPastedCharacters, handle.Inserted.Length);
        Assert.Contains(TypeToolController.PasteCut, h.Reports);
    }

    [Fact]
    public async Task ABusyClipboard_SaysSo_AndCutRemovesNothing()
    {
        var h = New();
        var transport = new FakeClipboardTransport { BusyFailuresRemaining = ClipboardService.MaxAttempts };
        Click(h.Tool, 40, 60);
        h.Tool.HandleChar('a');
        var handle = h.Port.LastHandle!;
        handle.SelectedText = "a";

        await h.Tool.RunTextCommandAsync(CommandId.Cut, Clipboard(transport), TestContext.Current.CancellationToken);

        Assert.Equal(0, handle.Backspaces);
        Assert.Contains(ClipboardCommandRegistrar.ClipboardBusy, h.Reports);
    }

    [Fact]
    public async Task ACommandThatIsNotATextCommand_IsRefusedLoudly()
    {
        var h = New();
        Click(h.Tool, 40, 60);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            h.Tool.RunTextCommandAsync(CommandId.NewLayer, Clipboard(new FakeClipboardTransport()))
        );
    }
}
