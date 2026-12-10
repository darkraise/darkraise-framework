using System.Reflection;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class CropToolControllerTests
{
    // Same virtual-key codes CropToolController itself uses for Enter/Escape.
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;

    private static (CropToolController Tool, CropOptionsViewModel Options) NewCrop(SizeI canvas)
    {
        var options = new CropOptionsViewModel();
        var tool = new CropToolController(ToolId.Crop, options);
        tool.Activate(ContextFor(canvas));
        return (tool, options);
    }

    /// <summary>
    /// A crop tool wired to a <see cref="FakeLayerEditPort"/> so a test can inspect
    /// what Enter actually sent it, the same edit-port seam <see cref="ToolContext.GetEdit"/> exists for.
    /// <paramref name="postToUi"/> defaults to null, which <see cref="CropToolController"/> treats as
    /// "run the post-commit reset inline" — correct for a test, since nothing here posts to a message
    /// loop; supplying a spy is how <c>Enter_OnSuccess_PostsTheStateResetToTheUiThreadRatherThanMutatingInline</c>
    /// proves the reset is actually routed through it rather than applied directly.
    /// </summary>
    private static (CropToolController Tool, CropOptionsViewModel Options, FakeLayerEditPort Edit) NewCropWithEdit(
        SizeI canvas,
        Action<Action>? postToUi = null,
        Action? invalidate = null
    )
    {
        var options = new CropOptionsViewModel();
        var edit = new FakeLayerEditPort();
        var tool = new CropToolController(ToolId.Crop, options, postToUi: postToUi);
        tool.Activate(ContextFor(canvas, edit: edit, invalidate: invalidate));
        return (tool, options, edit);
    }

    private static ToolContext ContextFor(
        SizeI canvas,
        double scale = 1.0,
        FakeLayerEditPort? edit = null,
        Action? invalidate = null
    )
    {
        Func<ILayerEditPort?>? getEdit = edit is null ? null : () => edit;
        return new(
            () => new CanvasViewState(scale, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null,
            GetCanvasSize: () => canvas,
            GetEdit: getEdit,
            Invalidate: invalidate
        );
    }

    private static KeyChord Key(int vkCode) => new(vkCode, false, false, false);

    /// <summary>
    /// <see cref="CropCommand"/> exposes none of its constructor arguments publicly (by design —
    /// <see cref="FakeLayerEditPort"/>'s own doc comment: "Engine command objects expose none of their
    /// constructor arguments"), so this reflects the primary constructor's compiler-captured fields,
    /// matched by TYPE rather than by name since the field names are a compiler implementation detail.
    /// The four constructor parameters (RectD, double, bool, ResampleFilter) have no two of the same
    /// type, so matching by type alone is unambiguous.
    /// </summary>
    private static T GetCtorArg<T>(CropCommand command)
        where T : struct
    {
        var field = typeof(CropCommand)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(f => f.FieldType == typeof(T));
        object boxed =
            field.GetValue(command)
            ?? throw new InvalidOperationException($"CropCommand's captured {typeof(T).Name} field was unexpectedly null.");
        return (T)boxed;
    }

    private static CanvasPointerEvent At(
        double x,
        double y,
        PointerButton button = PointerButton.Left,
        KeyModifiers modifiers = KeyModifiers.None
    ) => new(new PointD(x, y), new PointD(x, y), button, modifiers, 1);

    [Fact]
    public void OnActivate_TheRectStartsAsTheWholeCanvas()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        Assert.Equal(new RectD(0, 0, 400, 300), tool.CropRect);
    }

    [Fact]
    public void DraggingFromEmpty_DrawsANewRect()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));
        Assert.Equal(new RectD(50, 40, 100, 100), tool.CropRect);
    }

    [Fact]
    public void DraggingACornerHandle_ResizesFromThatCorner()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(0, 0)); // top-left handle of the initial full-canvas rect
        tool.PointerMove(At(100, 60));
        tool.PointerUp(At(100, 60));
        Assert.Equal(new RectD(100, 60, 300, 240), tool.CropRect);
    }

    [Fact]
    public void WithASquarePreset_TheRectStaysSquare()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.Preset = AspectPreset.Square;
        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(100, 40)); // asymmetric drag
        tool.PointerUp(At(100, 40));
        Assert.Equal(tool.CropRect!.Value.Width, tool.CropRect!.Value.Height, precision: 6);
    }

    [Fact]
    public void ChangingThePreset_RefitsTheRectAboutItsOwnCentre()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 400));
        var before = tool.CropRect!.Value;
        options.Preset = AspectPreset.SixteenNine;
        var after = tool.CropRect!.Value;
        Assert.Equal(before.X + before.Width / 2, after.X + after.Width / 2, precision: 6);
        Assert.Equal(before.Y + before.Height / 2, after.Y + after.Height / 2, precision: 6);
    }

    [Fact]
    public void TheRectIsClampedToTheCanvas()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(200, 150));
        tool.PointerMove(At(900, 900));
        tool.PointerUp(At(900, 900));
        var r = tool.CropRect!.Value;
        Assert.True(r.X + r.Width <= 400.0001 && r.Y + r.Height <= 300.0001);
    }

    [Fact]
    public void PaintsOverlay_IsTrueWhileTheToolIsActive()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        Assert.True(tool.PaintsOverlay);
    }

    [Fact]
    public void PointerUp_AwayFromTheLastMove_RepaintsTheFinalRect()
    {
        int repaints = 0;
        var options = new CropOptionsViewModel();
        var tool = new CropToolController(ToolId.Crop, options);
        tool.Activate(ContextFor(new SizeI(400, 300), invalidate: () => repaints++));

        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        int beforeUp = repaints;
        tool.PointerUp(At(160, 150));

        // The up landed away from the last move, so the rect finalized to a shape no move ever
        // painted; without a release-time repaint it would stay drawn where it no longer is.
        Assert.Equal(new RectD(50, 40, 110, 110), tool.CropRect);
        Assert.True(repaints > beforeUp);
    }

    // ---- coverage beyond the brief's given assertions ----

    [Fact]
    public void WithASquarePreset_TheRefitRectIsExactlyCentred()
    {
        // Pins the exact numbers behind WithASquarePreset_TheRectStaysSquare: 400x300 fit to 1:1 about
        // its own centre (200,150) is the largest square that fits inside the original rect, i.e. 300x300.
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.Preset = AspectPreset.Square;
        Assert.Equal(new RectD(50, 0, 300, 300), tool.CropRect);
    }

    [Fact]
    public void DraggingACornerHandleWithARatio_KeepsTheRatio()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.Preset = AspectPreset.Square; // refits the full canvas to (50,0,300,300)
        tool.PointerDown(At(350, 0)); // that rect's top-right handle
        tool.PointerMove(At(300, 60)); // asymmetric drag
        tool.PointerUp(At(300, 60));
        Assert.Equal(new RectD(50, 50, 250, 250), tool.CropRect);
    }

    [Fact]
    public void DraggingAnEdgeHandleWithARatio_AdjustsTheFreeAxis()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.Preset = AspectPreset.Square; // refits the full canvas to (50,0,300,300)
        tool.PointerDown(At(350, 150)); // that rect's right-edge handle
        tool.PointerMove(At(320, 150));
        tool.PointerUp(At(320, 150));
        // Width alone was dragged (270); height is DERIVED from it and re-centred vertically, not taken
        // from the drag's own (unmoved) y.
        Assert.Equal(new RectD(50, 15, 270, 270), tool.CropRect);
    }

    [Fact]
    public void WithOriginalPreset_AHandleDragKeepsTheDocumentsOwnRatio()
    {
        // RatioFor(Original) is null by design (CropOptionsViewModel has no document to ask); resolving
        // it against the ACTIVE document is this controller's own job.
        var (tool, options) = NewCrop(canvas: new SizeI(400, 200)); // document ratio 2:1
        options.Preset = AspectPreset.Original;
        tool.PointerDown(At(0, 0)); // top-left handle
        tool.PointerMove(At(100, 80));
        tool.PointerUp(At(100, 80));
        Assert.Equal(new RectD(100, 50, 300, 150), tool.CropRect);
    }

    [Fact]
    public void DraggingInsideAnExistingRect_MovesItWithoutResizing()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140)); // rect is now (50,40,100,100); HasGesture is now true

        tool.PointerDown(At(100, 90)); // inside the rect, nowhere near a handle
        tool.PointerMove(At(120, 100));
        tool.PointerUp(At(120, 100));

        Assert.Equal(new RectD(70, 50, 100, 100), tool.CropRect);
    }

    [Fact]
    public void MovingARectAgainstTheEdge_SlidesRatherThanShrinks()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140)); // rect is now (50,40,100,100)

        tool.PointerDown(At(100, 90));
        tool.PointerMove(At(500, 90)); // drag far past the right edge
        tool.PointerUp(At(500, 90));

        // Clamped to slide against the edge, at its ORIGINAL size — not intersected down to a sliver.
        Assert.Equal(new RectD(300, 40, 100, 100), tool.CropRect);
    }

    [Fact]
    public void HasGesture_IsFalseUntilAGestureHappensThenStaysTrue()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        Assert.False(tool.HasGesture);

        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));

        Assert.True(tool.HasGesture);
    }

    [Fact]
    public void Deactivate_ResetsHasGestureAndLeavesNoStaleGestureMode()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40)); // starts a draw-new gesture, never released
        tool.Deactivate();

        tool.Activate(ContextFor(new SizeI(500, 500))); // a different document

        Assert.False(tool.HasGesture);
        Assert.Equal(new RectD(0, 0, 500, 500), tool.CropRect);

        // No gesture is open on the new document, so a stray move must not touch its fresh rect.
        tool.PointerMove(At(999, 999));
        Assert.Equal(new RectD(0, 0, 500, 500), tool.CropRect);
    }

    [Fact]
    public void WithNoDocumentOpen_APointerDownReportsRatherThanThrows()
    {
        var reported = new List<string>();
        var tool = new CropToolController(ToolId.Crop, new CropOptionsViewModel(), reported.Add);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null
            // no GetCanvasSize seam supplied: no document is open
            )
        );

        Assert.Null(tool.CropRect);
        tool.PointerDown(At(10, 10));
        Assert.Equal("Open a picture to crop.", Assert.Single(reported));
    }

    [Fact]
    public void HandleKey_WithNothingLiveToActOn_ClaimsNothing()
    {
        // Mirrors LassoToolController's own discipline: Escape claims the key only when there
        // is something live to abandon — a straighten angle, or a rect that already differs from the
        // whole canvas. A freshly activated tool has neither, so it declines like any other unclaimed key.
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        Assert.False(tool.HandleKey(Key(VkEscape)));
    }

    [Fact]
    public void RectFor_ProjectsInDipsNotPhysicalPixels()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.Activate(ContextFor(new SizeI(400, 300), scale: 2.0));

        // Document (0,0)-(400,300) at scale 2 is PHYSICAL (0,0)-(800,600); into a DIP context at 150%
        // that is (0,0)-(533.33,400). The brush outline once shipped without this divide.
        var rect = tool.RectFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.5);
        Assert.NotNull(rect);
        Assert.Equal(800.0 / 1.5, rect!.Value.Width, 4);
        Assert.Equal(600.0 / 1.5, rect.Value.Height, 4);
    }

    // ---- fix round 1: Important A — a ratio-constrained clamp must not distort the ratio ----

    [Fact]
    public void ResizingAnEdgeWithARatioPastTheCanvasEdge_ShrinksUniformlyKeepingTheRatio()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 150));
        tool.PointerUp(At(200, 150)); // rect is now (100,100,100,50)
        options.Preset = AspectPreset.Square; // refits about its own centre to (125,100,50,50)

        tool.PointerDown(At(175, 125)); // that rect's right-edge handle
        tool.PointerMove(At(390, 125)); // drag far past the right edge
        tool.PointerUp(At(390, 125));

        var r = tool.CropRect!.Value;
        Assert.Equal(new RectD(125, 0, 250, 250), r);
        Assert.Equal(1.0, r.Width / r.Height, precision: 6);
    }

    [Fact]
    public void ResizingACornerWithARatioPastTheCanvasEdge_ShrinksUniformlyKeepingTheRatio()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 150));
        tool.PointerUp(At(200, 150)); // rect is now (100,100,100,50)
        options.Preset = AspectPreset.Square; // refits about its own centre to (125,100,50,50)

        tool.PointerDown(At(175, 150)); // that rect's bottom-right handle
        tool.PointerMove(At(390, 390)); // drag far past both edges
        tool.PointerUp(At(390, 390));

        var r = tool.CropRect!.Value;
        Assert.Equal(new RectD(125, 100, 200, 200), r);
        Assert.Equal(1.0, r.Width / r.Height, precision: 6);
    }

    [Fact]
    public void DrawingNewWithARatioPastTheCanvasEdge_ShrinksUniformlyKeepingTheRatio()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        // Pressed while the frame still covers the canvas and clear of its handles, so the press draws a new
        // frame: once Square has refit the frame to (50,0,300,300), a press outside it turns the frame instead.
        tool.PointerDown(At(20, 20));
        options.Preset = AspectPreset.Square;
        tool.PointerMove(At(900, 900)); // drag far past both edges
        tool.PointerUp(At(900, 900));

        var r = tool.CropRect!.Value;
        Assert.Equal(new RectD(20, 20, 280, 280), r);
        Assert.Equal(1.0, r.Width / r.Height, precision: 6);
    }

    // ---- fix round 1: Important B — canvas size must be read through, not snapshotted ----

    [Fact]
    public void AfterTheCanvasSizeChanges_ClampingUsesTheCurrentSizeNotTheOneAtActivation()
    {
        var canvas = new SizeI(400, 300);
        var options = new CropOptionsViewModel();
        var tool = new CropToolController(ToolId.Crop, options);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                GetCanvasSize: () => canvas
            )
        );

        // Simulates a crop commit shrinking the document while this tool stays active on it: nothing
        // re-activates the tool, so only a live read of GetCanvasSize can see this.
        canvas = new SizeI(200, 150);

        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(900, 900));
        tool.PointerUp(At(900, 900));

        var r = tool.CropRect!.Value;
        Assert.True(r.X + r.Width <= 200.0001 && r.Y + r.Height <= 150.0001);
    }

    // ---- fix round 1: Important C — the everyday case is resizing a rect just drawn, not moving it ----

    [Fact]
    public void AfterDrawingARect_ItsOwnCornerHandleStillResizesRatherThanMoves()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140)); // rect is now (50,40,100,100); HasGesture is now true

        tool.PointerDown(At(150, 140)); // that rect's OWN bottom-right handle
        tool.PointerMove(At(200, 180));
        tool.PointerUp(At(200, 180));

        // A resize keeps the OPPOSITE corner (50,40) fixed; a move would translate the whole rect instead
        // and land on (100,80,100,100). The point (150,140) is simultaneously the handle centre AND on
        // the rect's own boundary, which is exactly why the order in PointerDown matters here.
        Assert.Equal(new RectD(50, 40, 150, 140), tool.CropRect);
    }

    // ---- fix round 1: Important D — the predicate is "does not cover the canvas", not "history" ----

    [Fact]
    public void ChangingThePresetWithNoPriorGesture_MakesTheSmallerRectMovableRatherThanReplaceable()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 400));
        options.Preset = AspectPreset.SixteenNine; // refits with no drag at all: (0, 87.5, 400, 225)
        Assert.True(tool.HasGesture);

        var before = tool.CropRect!.Value;
        tool.PointerDown(At(before.X + 10, before.Y + 10)); // well inside the refit rect, no handle
        tool.PointerMove(At(before.X + 10, before.Y + 30)); // vertical-only: horizontal has no headroom
        tool.PointerUp(At(before.X + 10, before.Y + 30));

        var after = tool.CropRect!.Value;
        // A move preserves size; the bug this covers would have replaced it with a fresh small rect
        // anchored at the press point instead.
        Assert.Equal(before.Width, after.Width, precision: 6);
        Assert.Equal(before.Height, after.Height, precision: 6);
        Assert.Equal(before.Y + 20, after.Y, precision: 6);
    }

    // ---- minor: the rotate band TransformHandles offers is Free Transform's concept, not crop's ----

    [Fact]
    public void APointInTheRotateBandIsNotTreatedAsAHandle()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        // (-10,-10) is ~14.1 units from the top-left corner (0,0): outside the 8-unit grab tolerance but
        // inside TransformHandles' rotation band (up to tolerance + 12).
        tool.PointerDown(At(-10, -10));
        tool.PointerMove(At(50, 50));
        tool.PointerUp(At(50, 50));

        // Had Rotate been mistaken for a real handle, UnconstrainedResize's switch would have fallen to
        // its default case and left the rect completely unchanged at (0,0,400,300) regardless of where
        // the drag went. A draw-new anchors at the press point and is clamped to (0,0,50,50) instead.
        Assert.Equal(new RectD(0, 0, 50, 50), tool.CropRect);
    }

    // ---- straighten ----

    [Fact]
    public void AHorizonDraggedTiltedDown_StraightensBackUp()
    {
        // The line runs down-to-the-right at ~+10 degrees; to make it horizontal the image rotates -10.
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 100 + 100 * Math.Tan(10 * Math.PI / 180)));
        tool.PointerUp(At(200, 100 + 100 * Math.Tan(10 * Math.PI / 180)));
        Assert.Equal(-10.0, tool.StraightenDegrees, precision: 3);
    }

    [Fact]
    public void AHorizonDraggedTiltedUp_StraightensBackDown()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 200));
        tool.PointerMove(At(200, 200 - 100 * Math.Tan(10 * Math.PI / 180)));
        tool.PointerUp(At(200, 200 - 100 * Math.Tan(10 * Math.PI / 180)));
        Assert.Equal(10.0, tool.StraightenDegrees, precision: 3);
    }

    [Fact]
    public void DraggingRightToLeft_GivesTheSameAngleAsLeftToRight()
    {
        // A horizon is a line, not a vector: dragging it backwards must not flip the correction.
        var (a, oa) = NewCrop(canvas: new SizeI(400, 300));
        oa.StraightenMode = true;
        a.PointerDown(At(100, 100));
        a.PointerMove(At(200, 120));
        a.PointerUp(At(200, 120));

        var (b, ob) = NewCrop(canvas: new SizeI(400, 300));
        ob.StraightenMode = true;
        b.PointerDown(At(200, 120));
        b.PointerMove(At(100, 100));
        b.PointerUp(At(100, 100));

        Assert.Equal(a.StraightenDegrees, b.StraightenDegrees, precision: 6);
    }

    [Fact]
    public void AZeroLengthStraightenDrag_LeavesTheAngleAlone()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerUp(At(100, 100));
        Assert.Equal(0.0, tool.StraightenDegrees, precision: 6);
    }

    [Fact]
    public void StraightenModeDoesNotDisturbTheRect()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        var before = tool.CropRect!.Value;
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 120));
        tool.PointerUp(At(200, 120));
        Assert.Equal(before, tool.CropRect!.Value);
    }

    // ---- coverage beyond the brief's given assertions (straighten) ----

    [Fact]
    public void StraightenLineFor_IsNullWhenNoStraightenDragIsLive()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        Assert.Null(tool.StraightenLineFor(new CanvasViewState(1.0, new PointD(0, 0)), dpiScale: 1.0));
    }

    [Fact]
    public void StraightenLineFor_ProjectsInDipsWhileLiveThenClearsOnRelease()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        tool.Activate(ContextFor(new SizeI(400, 300), scale: 2.0));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 120));

        // Document points through DocumentToScreen at scale 2, then into a DIP context at 150% — the
        // same two divides RectFor_ProjectsInDipsNotPhysicalPixels already pins for the rect.
        var line = tool.StraightenLineFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.5);
        Assert.NotNull(line);
        Assert.Equal(100.0 * 2 / 1.5, line!.Value.Start.X, 4);
        Assert.Equal(100.0 * 2 / 1.5, line.Value.Start.Y, 4);
        Assert.Equal(200.0 * 2 / 1.5, line.Value.End.X, 4);
        Assert.Equal(120.0 * 2 / 1.5, line.Value.End.Y, 4);

        tool.PointerUp(At(200, 120));
        Assert.Null(tool.StraightenLineFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.5));
    }

    [Fact]
    public void ActivatingANewDocument_ResetsStraightenDegrees()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 120));
        tool.PointerUp(At(200, 120));
        Assert.NotEqual(0.0, tool.StraightenDegrees);

        tool.Activate(ContextFor(new SizeI(500, 500)));

        Assert.Equal(0.0, tool.StraightenDegrees);
    }

    // ---- commit and cancel ----

    [Fact]
    public async Task Enter_IssuesACropCommandWithTheGesturesValues()
    {
        var (tool, options, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        options.Preset = AspectPreset.Free;
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));

        Assert.True(tool.HandleKey(Key(VkReturn)));
        await tool.LastOperation;

        var sent = Assert.Single(edit.Commands.OfType<CropCommand>());
        Assert.Equal(new RectD(50, 40, 100, 100), GetCtorArg<RectD>(sent));
        Assert.Equal(0.0, GetCtorArg<double>(sent));
        Assert.False(GetCtorArg<bool>(sent)); // the owner-ruled default
        Assert.Equal(ResampleFilter.Bicubic, GetCtorArg<ResampleFilter>(sent));
    }

    [Fact]
    public async Task WithDeleteCroppedPixelsTicked_TheCommandSaysSo()
    {
        var (tool, options, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        options.DeleteCroppedPixels = true;
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));
        tool.HandleKey(Key(VkReturn));
        await tool.LastOperation;
        Assert.True(GetCtorArg<bool>(Assert.Single(edit.Commands.OfType<CropCommand>())));
    }

    [Fact]
    public void Escape_DuringStraighten_ReturnsToRectEditing()
    {
        var (tool, options, _) = NewCropWithEdit(canvas: new SizeI(400, 300));
        var before = tool.CropRect;
        options.StraightenMode = true;
        Assert.True(tool.HandleKey(Key(VkEscape)));
        Assert.False(options.StraightenMode);
        // A single-stage Escape that ALSO wiped the rect would satisfy the line above; stage 1 must
        // touch nothing but StraightenMode (and a live drag's _mode — see the mid-drag test below).
        Assert.Equal(before, tool.CropRect);
    }

    [Fact]
    public void EscapeTwice_AfterAStraightenDragThatNeverTouchedTheRect_ClearsTheAngle()
    {
        // The everyday straighten flow: turn it on, drag a horizon (which by design never touches
        // CropRect), release. _mode is back to None and the rect still covers the whole canvas, so
        // stage 2's old gate (_mode == None && !HasGesture) saw nothing live and refused the SECOND
        // Escape — leaving a nonzero angle with no way to abandon it short of committing and undoing.
        var (tool, options, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 120));
        tool.PointerUp(At(200, 120));
        Assert.NotEqual(0.0, tool.StraightenDegrees);

        Assert.True(tool.HandleKey(Key(VkEscape))); // stage 1: out of straighten mode
        Assert.False(options.StraightenMode);
        Assert.NotEqual(0.0, tool.StraightenDegrees); // the angle survives stage 1 alone

        Assert.True(tool.HandleKey(Key(VkEscape))); // stage 2: abandon, now that straighten is off
        Assert.Equal(0.0, tool.StraightenDegrees);
        Assert.Equal(new RectD(0, 0, 400, 300), tool.CropRect); // intact: it was never touched
        Assert.Empty(edit.Commands);
    }

    [Fact]
    public void EscapeMidStraightenDrag_StopsTheDragFromContinuingToWriteTheAngle()
    {
        // PointerMove dispatches on _mode, not on StraightenMode. Escape's stage 1 turning the OPTION
        // off is not enough on its own if the pointer button is still down: without also ending the
        // live _mode, the next PointerMove (still no PointerUp) would keep overwriting StraightenDegrees
        // as though Escape had never been pressed.
        var (tool, options, _) = NewCropWithEdit(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 120));
        var angleAtEscape = tool.StraightenDegrees;

        Assert.True(tool.HandleKey(Key(VkEscape))); // button still held; no PointerUp yet
        Assert.False(options.StraightenMode);

        tool.PointerMove(At(300, 500)); // would compute a very different angle if the drag were still live
        Assert.Equal(angleAtEscape, tool.StraightenDegrees);
    }

    [Fact]
    public void Escape_WithNoStraighten_AbandonsTheGesture()
    {
        var (tool, _, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));
        Assert.True(tool.HandleKey(Key(VkEscape)));
        Assert.Empty(edit.Commands);
        Assert.Equal(new RectD(0, 0, 400, 300), tool.CropRect); // back to the whole canvas
    }

    [Fact]
    public async Task AZeroAreaRect_IsRefusedRatherThanCommitted()
    {
        var (tool, _, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(50, 40));
        tool.PointerUp(At(50, 40));
        tool.HandleKey(Key(VkReturn));
        await tool.LastOperation;
        Assert.Empty(edit.Commands);
    }

    [Fact]
    public void Deactivate_RepaintsSoTheFrameDoesNotStayOverThePicture()
    {
        int repaints = 0;
        var (tool, _, _) = NewCropWithEdit(canvas: new SizeI(400, 300), invalidate: () => repaints++);
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));
        int afterGesture = repaints;

        tool.Deactivate();

        Assert.Equal(afterGesture + 1, repaints);
    }

    [Fact]
    public async Task Enter_OnSuccess_RepaintsWhenThePostedResetRuns()
    {
        int repaints = 0;
        var posted = new List<Action>();
        var (tool, _, _) = NewCropWithEdit(canvas: new SizeI(400, 300), postToUi: posted.Add, invalidate: () => repaints++);
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));
        int afterGesture = repaints;

        tool.HandleKey(Key(VkReturn));
        await tool.LastOperation;
        // Nothing may repaint from the commit continuation itself — the reset, and its repaint, must
        // wait for the posted action so they run on the UI thread.
        Assert.Equal(afterGesture, repaints);

        Assert.Single(posted)();

        Assert.Equal(afterGesture + 1, repaints);
    }

    [Fact]
    public void Deactivate_CancelsAnOpenGesture()
    {
        var (tool, _, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.Deactivate();
        Assert.Empty(edit.Commands);
    }

    [Fact]
    public async Task Enter_OnSuccess_PostsTheStateResetRatherThanMutatingInline()
    {
        // A spy postToUi in place of the default (null -> run inline): proves the reset is genuinely
        // routed through the marshalling seam rather than applied directly from the commit continuation,
        // which is exactly what would race PaintOverlay/RectFor/HasGesture reading _rect on the UI thread.
        var posted = new List<Action>();
        var (tool, _, _) = NewCropWithEdit(canvas: new SizeI(400, 300), postToUi: posted.Add);
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));

        tool.HandleKey(Key(VkReturn));
        await tool.LastOperation;

        var toPost = Assert.Single(posted);
        // Not yet applied: the reset is sitting in `posted`, unexecuted.
        Assert.Equal(new RectD(50, 40, 100, 100), tool.CropRect);

        toPost();
        Assert.Equal(new RectD(0, 0, 400, 300), tool.CropRect);
    }

    [Fact]
    public async Task Enter_AfterAStraightenDrag_PassesTheExactAngleToCropCommand()
    {
        // Same geometry as AHorizonDraggedTiltedDown_StraightensBackUp, which already pins
        // tool.StraightenDegrees at -10 for this drag; this test pins that the SAME signed value reaches
        // CropCommand, not just the controller's own property. A stray sign flip in HandleEnter would be
        // silent (nothing crashes) and this was the only test standing between that and 1633 green tests.
        var (tool, options, edit) = NewCropWithEdit(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 100 + 100 * Math.Tan(10 * Math.PI / 180)));
        tool.PointerUp(At(200, 100 + 100 * Math.Tan(10 * Math.PI / 180)));
        Assert.Equal(-10.0, tool.StraightenDegrees, precision: 3);

        tool.HandleKey(Key(VkReturn));
        await tool.LastOperation;

        var sent = Assert.Single(edit.Commands.OfType<CropCommand>());
        Assert.Equal(-10.0, GetCtorArg<double>(sent), precision: 3);
    }

    [Fact]
    public void SwapOnOriginal_TurnsTheCanvasRatioOnItsSide()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 200));
        options.Preset = AspectPreset.Original;

        options.Portrait = true;

        var frame = tool.CropRect!.Value;
        Assert.Equal(0.5, frame.Width / frame.Height, 2);
    }

    [Fact]
    public void DraggingOutsideASmallerFrame_TurnsIt_AndLeavesTheFrameWhereItIs()
    {
        var (tool, _) = NewCrop(canvas: new SizeI(400, 300));
        tool.PointerDown(At(100, 100));
        tool.PointerMove(At(200, 200));
        tool.PointerUp(At(200, 200));
        var frame = tool.CropRect;

        tool.PointerDown(At(300, 150));
        tool.PointerMove(At(300, 180));
        tool.PointerUp(At(300, 180));

        Assert.NotEqual(0.0, tool.StraightenDegrees);
        Assert.Equal(frame, tool.CropRect);
    }

    [Fact]
    public void APlainStraightenClick_ChangesNothing()
    {
        var (tool, options) = NewCrop(canvas: new SizeI(400, 300));
        options.StraightenMode = true;
        tool.PointerDown(At(50, 50));
        tool.PointerMove(At(250, 85));
        tool.PointerUp(At(250, 85));
        double straightened = tool.StraightenDegrees;
        Assert.NotEqual(0.0, straightened);

        tool.PointerDown(At(120, 120));
        tool.PointerUp(At(120, 120));

        Assert.Equal(straightened, tool.StraightenDegrees);
        Assert.True(options.StraightenMode);
    }

    private static (CropToolController Tool, Func<SizeI, SizeI> Resize, FakeLayerEditPort Edit) ResizableCrop(SizeI start)
    {
        var canvas = start;
        var edit = new FakeLayerEditPort();
        var tool = new CropToolController(ToolId.Crop, new CropOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                GetCanvasSize: () => canvas,
                GetEdit: () => edit
            )
        );
        return (tool, size => canvas = size, edit);
    }

    [Fact]
    public void ResetFrame_FitsTheFrameToTheCanvasAsItIsNow()
    {
        var (tool, resize, _) = ResizableCrop(new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));

        resize(new SizeI(200, 100));
        tool.ResetFrame();

        Assert.Equal(new RectD(0, 0, 200, 100), tool.CropRect);
    }

    [Fact]
    public void EnterOnACanvasThatChangedSize_ResetsInsteadOfCroppingTheOldRegion()
    {
        var (tool, resize, edit) = ResizableCrop(new SizeI(400, 300));
        tool.PointerDown(At(50, 40));
        tool.PointerMove(At(150, 140));
        tool.PointerUp(At(150, 140));

        resize(new SizeI(200, 100));
        Assert.True(tool.HandleKey(Key(VkReturn)));

        Assert.Empty(edit.Commands);
        Assert.Equal(new RectD(0, 0, 200, 100), tool.CropRect);
    }
}
