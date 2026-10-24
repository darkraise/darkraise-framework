using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class FreeTransformControllerTests
{
    private static (FreeTransformController Controller, FakeTransformPort Port, List<string> Reported) New(
        bool hasSelection = false,
        LayerId? target = null,
        RectD? bounds = null
    )
    {
        var port = new FakeTransformPort();
        if (bounds is { } source)
            port.SourceBounds = source;
        var reported = new List<string>();
        var controller = new FreeTransformController(
            () => port,
            () => target ?? new LayerId(1),
            () => new FakeSelectionPort { HasSelection = hasSelection },
            reported.Add
        );
        return (controller, port, reported);
    }

    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    [Fact]
    public void CtrlTBeginsATransformOverTheActiveLayer()
    {
        var (controller, port, _) = New();

        controller.Begin();

        Assert.True(controller.IsActive);
        Assert.False(Assert.Single(port.Transforms).SelectionPixels);
    }

    [Fact]
    public void WithASelectionTheTransformTargetsTheSelectionPixels()
    {
        var (controller, port, _) = New(hasSelection: true);

        controller.Begin();

        Assert.True(Assert.Single(port.Transforms).SelectionPixels);
    }

    [Fact]
    public void BeginningTwiceDoesNotStartASecondSession()
    {
        var (controller, port, _) = New();

        controller.Begin();
        controller.Begin();

        // Document.BeginInteractive allows exactly one live session (Documents/Document.cs:205), so a
        // second begin could only ever be refused — and pressing Ctrl+T twice is something a person does.
        Assert.Single(port.Transforms);
    }

    [Fact]
    public async Task EnterCommitsAndHandsTheCanvasBack()
    {
        var (controller, port, _) = New();
        var ended = 0;
        controller.Ended += () => ended++;
        controller.Begin();

        bool handled = controller.HandleKey(new KeyChord(0x0D, false, false, false));
        await controller.LastOperation;

        Assert.True(handled);
        Assert.False(controller.IsActive);
        Assert.Equal(1, Assert.Single(port.Handles).Commits);
        Assert.Equal(1, ended);
    }

    [Fact]
    public async Task ARefusedCommitSaysWhy()
    {
        var (controller, port, reported) = New();
        port.NextCommitRefusal = "The layer was deleted while it was being transformed.";
        controller.Begin();
        controller.PointerDown(At(100, 25));
        controller.PointerMove(At(150, 25));

        controller.HandleKey(new KeyChord(0x0D, false, false, false));
        await controller.LastOperation;

        Assert.Equal(1, port.Handles[0].Commits);
        Assert.Equal("The layer was deleted while it was being transformed.", Assert.Single(reported));
    }

    [Fact]
    public void EscapeCancelsAndCommitsNothing()
    {
        var (controller, port, _) = New();
        var ended = 0;
        controller.Ended += () => ended++;
        controller.Begin();

        bool handled = controller.HandleKey(new KeyChord(0x1B, false, false, false));

        Assert.True(handled);
        Assert.False(controller.IsActive);
        var handle = Assert.Single(port.Handles);
        Assert.Equal(0, handle.Commits);
        Assert.Equal(1, handle.Cancels);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void WithNoTransformLiveNeitherKeyIsClaimed()
    {
        var (controller, _, _) = New();

        // Swallowing Enter and Escape when no transform is open would take them from the lasso, from a
        // dialog, and from anything else that wants them.
        Assert.False(controller.HandleKey(new KeyChord(0x0D, false, false, false)));
        Assert.False(controller.HandleKey(new KeyChord(0x1B, false, false, false)));
    }

    [Fact]
    public void ARefusalIsReportedAndTheGestureDoesNotStart()
    {
        var (controller, _, reported) = New();
        var (_, port, _) = New();

        var refusing = new FakeTransformPort { NextRefusal = "A group layer cannot be transformed." };
        var messages = new List<string>();
        var blocked = new FreeTransformController(
            () => refusing,
            () => new LayerId(1),
            () => new FakeSelectionPort(),
            messages.Add
        );

        blocked.Begin();

        Assert.False(blocked.IsActive);
        Assert.Equal("A group layer cannot be transformed.", Assert.Single(messages));
        Assert.Empty(reported);
        Assert.Empty(port.Handles);
        Assert.False(controller.IsActive);
    }

    [Fact]
    public void WithNoLayerSelectedItSaysSoRatherThanDoingNothing()
    {
        var port = new FakeTransformPort();
        var reported = new List<string>();
        var controller = new FreeTransformController(() => port, () => null, () => new FakeSelectionPort(), reported.Add);

        controller.Begin();

        Assert.Equal("Select a layer to transform.", Assert.Single(reported));
        Assert.Empty(port.Transforms);
    }

    [Fact]
    public void WithNothingToTransformItSaysSo()
    {
        var port = new FakeTransformPort { SourceBounds = null };
        var reported = new List<string>();
        var controller = new FreeTransformController(
            () => port,
            () => new LayerId(1),
            () => new FakeSelectionPort(),
            reported.Add
        );

        controller.Begin();

        // Checked BEFORE the session starts, so an empty layer leaves nothing to cancel.
        Assert.Equal("There is nothing to transform on this layer.", Assert.Single(reported));
        Assert.Empty(port.Transforms);
    }

    [Fact]
    public void DraggingAHandleSendsAMatrix()
    {
        var (controller, port, _) = New();
        controller.Begin();

        // SourceBounds is the fake's (0,0,100,50); the bottom-right handle is at (100,50).
        controller.PointerDown(At(100, 50));
        controller.PointerMove(At(200, 100));

        var matrix = Assert.Single(Assert.Single(port.Handles).Matrices);
        // Doubling about the fixed top-left corner.
        var moved = matrix.Transform(new PointD(100, 50));
        Assert.Equal(200, moved.X, 6);
        Assert.Equal(100, moved.Y, 6);
    }

    [Fact]
    public void ADragFarOutsideTheFrameSendsNothing()
    {
        var (controller, port, _) = New();
        controller.Begin();

        controller.PointerDown(At(400, 400));
        controller.PointerMove(At(450, 450));

        Assert.Empty(Assert.Single(port.Handles).Matrices);
    }

    [Fact]
    public void DraggingInsideTheFrameMovesTheLayer()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();

        controller.PointerDown(At(40, 20));
        controller.PointerMove(At(70, 10));

        Assert.Equal(Matrix3x2D.Translation(30, -10), Assert.Single(port.Handles).Matrices[^1]);
        Assert.Equal(new PointD(30, -10), controller.Frame.TopLeft);
    }

    [Fact]
    public void AMoveAddsToAnEarlierScale()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(100, 50));
        controller.PointerMove(At(200, 100));
        controller.PointerUp(At(200, 100));

        controller.PointerDown(At(100, 50));
        controller.PointerMove(At(110, 70));
        controller.PointerUp(At(110, 70));

        // The doubling about the origin, then the whole frame shifted by (10, 20).
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(2.0, total.M11, 6);
        Assert.Equal(2.0, total.M22, 6);
        Assert.Equal(10.0, total.Tx, 6);
        Assert.Equal(20.0, total.Ty, 6);
        Assert.Equal(0, port.Handles[0].Commits);
    }

    [Fact]
    public void AnInsideDragOnAQuadShiftsEveryCorner()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(120, 0, KeyModifiers.Ctrl));
        controller.PointerUp(At(120, 0));

        controller.PointerDown(At(50, 25));
        controller.PointerMove(At(55, 40));

        var corners = Assert.Single(port.Handles).Corners[^1];
        Assert.Equal(new PointD(5, 15), corners.TopLeft);
        Assert.Equal(new PointD(125, 15), corners.TopRight);
        Assert.Equal(new PointD(105, 65), corners.BottomRight);
        Assert.Equal(new PointD(5, 65), corners.BottomLeft);
    }

    [Fact]
    public void ReleasingAHandleKeepsTheGestureLive()
    {
        var (controller, port, _) = New();
        controller.Begin();

        controller.PointerDown(At(100, 50));
        controller.PointerMove(At(200, 100));
        controller.PointerUp(At(200, 100));

        // FR-XFRM-05 commits on Enter, not on mouse-up, so several handles can be dragged into one step.
        Assert.True(controller.IsActive);
        Assert.Equal(0, Assert.Single(port.Handles).Commits);
    }

    [Fact]
    public void TheChromeIsProjectedInDipsNotPhysicalPixels()
    {
        var (controller, _, _) = New();
        controller.Begin();

        // Source (0,0,100,50) at scale 2 is PHYSICAL (0,0,200,100); into a DIP context at 150% that is
        // 133.33 wide. v0.5's brush outline shipped without this divide.
        var chrome = controller.ChromeFor(new CanvasViewState(2.0, new PointD(0, 0)), dpiScale: 1.5);

        Assert.NotNull(chrome);
        Assert.Equal(200.0 / 1.5, chrome!.Value.Frame[1].X - chrome.Value.Frame[0].X, 4);
        Assert.Equal(8, chrome.Value.Handles.Count);
    }

    [Fact]
    public void EachFrameEdgeIsBackedByADarkStrokeUnderItsWhiteLine()
    {
        var (controller, _, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        var dc = new RecordingDrawingContext();

        controller.PaintOverlay(dc, new CanvasViewState(1.0, new PointD(0, 0)), 1.0);

        // A lone white line vanishes over a light picture; the dark backing keeps it visible on any one.
        Assert.Equal(8, dc.Lines.Count);
        for (int edge = 0; edge < 4; edge++)
        {
            var backing = dc.Lines[edge * 2];
            var line = dc.Lines[(edge * 2) + 1];
            Assert.Equal((backing.X1, backing.Y1, backing.X2, backing.Y2), (line.X1, line.Y1, line.X2, line.Y2));
            Assert.Equal(CanvasChrome.Backing, backing.Color);
            Assert.True(backing.Thickness > line.Thickness);
            Assert.Equal(new Win32UI.Graphics.Color(255, 255, 255), line.Color);
        }
    }

    [Fact]
    public void ThereIsNoChromeWhenNoTransformIsLive()
    {
        var (controller, _, _) = New();

        Assert.Null(controller.ChromeFor(new CanvasViewState(1.0, new PointD(0, 0)), 1.0));
        Assert.False(((IToolController)controller).PaintsOverlay);
    }

    [Fact]
    public void ASecondDragAddsToTheFirstRatherThanReplacingIt()
    {
        var (controller, port, _) = New();
        controller.Begin();

        controller.PointerDown(At(0, 25));
        controller.PointerMove(At(-100, 25));
        controller.PointerUp(At(-100, 25));
        controller.PointerDown(At(100, 25));
        controller.PointerMove(At(200, 25));

        // Source (0,0,100,50). The first drag doubles about the right edge: x -> 2x - 100, frame -100..100.
        // The second drag takes the right handle, now at x = 100, to x = 200 about the left edge at -100:
        // the frame becomes -100..200, which is x -> 3x - 100. IGestureHandle.UpdateMatrix takes the TOTAL
        // from the gesture's start, so sending only the second drag would leave Tx at 0.
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(3.0, total.M11, 6);
        Assert.Equal(0.0, total.M12, 6);
        Assert.Equal(0.0, total.M21, 6);
        Assert.Equal(1.0, total.M22, 6);
        Assert.Equal(-100.0, total.Tx, 6);
        Assert.Equal(0.0, total.Ty, 6);
    }

    [Fact]
    public void TypingAWidthMatchesDraggingToIt()
    {
        var (dragged, draggedPort, _) = New(bounds: new RectD(0, 0, 200, 100));
        dragged.Begin();
        dragged.PointerDown(At(200, 50));
        dragged.PointerMove(At(300, 50));
        var byDrag = Assert.Single(Assert.Single(draggedPort.Handles).Matrices);

        var (typed, typedPort, _) = New(bounds: new RectD(0, 0, 200, 100));
        typed.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(typed.Options);
        options.Width = 300;
        var byNumber = Assert.Single(Assert.Single(typedPort.Handles).Matrices);

        // A 200-wide source stretched to 300 about its own left edge, and nothing else moved.
        Assert.Equal(1.5, byDrag.M11, 6);
        Assert.Equal(0.0, byDrag.M12, 6);
        Assert.Equal(0.0, byDrag.M21, 6);
        Assert.Equal(1.0, byDrag.M22, 6);
        Assert.Equal(0.0, byDrag.Tx, 6);
        Assert.Equal(0.0, byDrag.Ty, 6);
        Assert.Equal(byDrag, byNumber);
    }

    [Fact]
    public void DraggingUpdatesTheOptionsBar()
    {
        var (controller, _, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);

        // The strip opens on the layer's own size rather than on zeroes.
        Assert.Equal(200.0, options.Width, 6);
        Assert.Equal(100.0, options.Height, 6);

        controller.PointerDown(At(200, 50));
        controller.PointerMove(At(300, 50));

        Assert.Equal(300.0, options.Width, 6);
        Assert.Equal(100.0, options.Height, 6);
        Assert.Equal(0.0, options.X, 6);
        Assert.Equal(0.0, options.Y, 6);
        Assert.Equal(0.0, options.AngleDegrees, 6);
    }

    [Fact]
    public void OptionsIsNullWhenNoGestureIsActive()
    {
        var (controller, _, _) = New();

        Assert.Null(controller.Options);

        controller.Begin();
        Assert.NotNull(controller.Options);

        controller.HandleKey(new KeyChord(0x1B, false, false, false));
        Assert.Null(controller.Options);
    }

    [Fact]
    public void ATypedValueKeepsWhatTheDragAlreadyDid()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        controller.PointerDown(At(200, 50));
        controller.PointerMove(At(300, 50));
        controller.PointerUp(At(300, 50));

        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);
        options.Y = 40;

        // Typing one field states the whole transform, so the drag's 1.5x stretch has to come back out of
        // the six values the drag put into the strip.
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(1.5, total.M11, 6);
        Assert.Equal(1.0, total.M22, 6);
        Assert.Equal(0.0, total.Tx, 6);
        Assert.Equal(40.0, total.Ty, 6);
    }

    [Fact]
    public void ATypedAngleTurnsTheLayerTheWayItReads()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);

        options.AngleDegrees = 90;

        // The source's top-right corner swings a quarter turn onto (0, 200) — DOWN the page, since
        // document y grows downward. A negated angle would land it at (0, -200).
        var moved = Assert.Single(port.Handles).Matrices[^1].Transform(new PointD(200, 0));
        Assert.Equal(0.0, moved.X, 6);
        Assert.Equal(200.0, moved.Y, 6);
    }

    [Fact]
    public void CtrlDraggingAnEdgeReadsBackAsASkewAngle()
    {
        var (controller, _, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(150, 0, KeyModifiers.Ctrl));

        // The top edge slid 50 to the right about the bottom edge 100 below it: a shear factor of -0.5
        // against a downward y, which is atan(-0.5). The size is untouched and the whole rectangle's
        // top-left corner has moved 50 with the edge it sits on.
        Assert.Equal(-26.565051, options.SkewXDegrees, 5);
        Assert.Equal(0.0, options.AngleDegrees, 6);
        Assert.Equal(200.0, options.Width, 6);
        Assert.Equal(100.0, options.Height, 6);
        Assert.Equal(50.0, options.X, 6);
        Assert.Equal(0.0, options.Y, 6);
    }

    [Fact]
    public void TypedSkewsShearWithoutFlatteningTheLayer()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);

        options.SkewXDegrees = 45;
        options.SkewYDegrees = 45;

        // Composed as two shears in turn, which keeps the determinant at 1. Carried as one matrix's two
        // off-diagonals instead, 45° both ways would give 1 - 1 = 0 and collapse the layer onto a line.
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(1.0, total.Determinant, 6);
        Assert.Equal(2.0, total.M11, 6);
        Assert.Equal(1.0, total.M12, 6);
        Assert.Equal(1.0, total.M21, 6);
        Assert.Equal(1.0, total.M22, 6);
    }

    [Fact]
    public void AZeroExtentIsHeldOffZeroSoTheStripAndTheTransformAgree()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);

        options.Width = 0;
        options.Height = 0;

        Assert.Equal(TransformOptionsViewModel.MinExtent, options.Width, 6);
        Assert.Equal(TransformOptionsViewModel.MinExtent, options.Height, 6);

        // A zero extent gives a zero determinant, which TransformSession and TransformSelectionSession
        // both drop without a word — the strip would read 0 while the canvas kept the old size and Enter
        // committed the old size. The matrix has to stay invertible AND has to describe the number now
        // showing in the strip, so the source's own width really does come out as 0.1.
        var total = Assert.Single(port.Handles).Matrices[^1];
        // 0.1/200 on x and 0.1/100 on y: small, but five orders of magnitude above the 1e-12 the engine
        // treats as singular.
        Assert.Equal(5e-7, total.Determinant, 12);
        var left = total.Transform(new PointD(0, 0));
        var right = total.Transform(new PointD(200, 0));
        var bottom = total.Transform(new PointD(0, 100));
        Assert.Equal(0.1, right.X - left.X, 6);
        Assert.Equal(0.1, bottom.Y - left.Y, 6);
    }

    [Fact]
    public void AVerticalFlipSpendsItsSignOnTheHeight()
    {
        var (controller, _, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();

        // The bottom edge dragged PAST its fixed top edge, to y = -50.
        controller.PointerDown(At(100, 100));
        controller.PointerMove(At(100, -50));
        controller.PointerUp(At(100, -50));

        // The companion to the horizontal case above, and the reason the reading is chosen per matrix
        // rather than by always negating the width: each mirror keeps its sign on its OWN axis.
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);
        Assert.Equal(200.0, options.Width, 6);
        Assert.Equal(-50.0, options.Height, 6);
        Assert.Equal(0.0, options.AngleDegrees, 6);
    }

    [Fact]
    public void TheOptionsStripIsAnnouncedWhenTheGestureStartsAndWhenItEnds()
    {
        var (controller, _, _) = New();
        var announced = new List<bool>();
        controller.OptionsChanged += (_, _) => announced.Add(controller.Options is not null);

        controller.Begin();
        controller.HandleKey(new KeyChord(0x1B, false, false, false));

        // Ctrl+T is not a rail tool, so ToolManager.ActiveChanged never fires for it: this event is the
        // options bar's only notice that a strip appeared and then went away again.
        Assert.Equal([true, false], announced);
    }

    [Fact]
    public void AFlippedDragKeepsItsSignThroughAImmediateTypedEdit()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 200, 100));
        controller.Begin();

        // The right edge dragged PAST its fixed left edge, to x = -100: a mirror at half scale.
        controller.PointerDown(At(200, 50));
        controller.PointerMove(At(-100, 50));
        controller.PointerUp(At(-100, 50));

        // A mirror reads as a negative WIDTH at no rotation, which is the pair a person would have
        // written: the other exact reading, half a turn plus a negative height, describes the same
        // matrix but not the same gesture to a reader. The clamp must leave that sign alone.
        var options = Assert.IsType<TransformOptionsViewModel>(controller.Options);
        Assert.Equal(-100.0, options.Width, 6);
        Assert.Equal(100.0, options.Height, 6);
        Assert.Equal(0.0, options.AngleDegrees, 6);

        options.X = 10;

        // Typing an unrelated field recomposes from all seven, so a clamp that had forced Height positive
        // would quietly un-mirror the layer here: M11 would come back +0.5 instead of -0.5.
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(-0.5, total.M11, 6);
        Assert.Equal(0.0, total.M12, 6);
        Assert.Equal(0.0, total.M21, 6);
        Assert.Equal(1.0, total.M22, 6);
        Assert.Equal(10.0, total.Tx, 6);
        Assert.Equal(0.0, total.Ty, 6);
    }

    [Fact]
    public void TheFrameFollowsTheTransform()
    {
        var (controller, _, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();

        controller.PointerDown(At(50, 50));
        controller.PointerMove(At(50, 100));
        controller.PointerUp(At(50, 100));

        // The bottom edge dragged down 50 about the top: the frame's bottom is at 100 now.
        Assert.Equal(100, controller.Frame.BottomLeft.Y, 6);
        Assert.Equal(TransformHandleId.Bottom, TransformHandles.HitTest(controller.Frame, new PointD(50, 100), 8));
    }

    [Fact]
    public void TheNextGrabTakesTheHandleWhereTheFrameMovedIt()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(50, 50));
        controller.PointerMove(At(50, 100));
        controller.PointerUp(At(50, 100));

        controller.PointerDown(At(50, 100));
        controller.PointerMove(At(50, 150));

        // The bottom handle, now at y = 100, dragged to 150 about the top: y -> 3y over the source.
        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(3.0, total.M22, 6);
        Assert.Equal(0.0, total.Ty, 6);
    }

    [Fact]
    public void TheNextGrabFindsNoHandleWhereTheHandleUsedToBe()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(50, 50));
        controller.PointerMove(At(50, 100));
        controller.PointerUp(At(50, 100));

        // (50, 50) is where the bottom handle started, and is now inside the frame, away from every
        // handle: the drag moves the frame rather than scaling it again.
        controller.PointerDown(At(50, 50));
        controller.PointerMove(At(50, 80));

        var total = Assert.Single(port.Handles).Matrices[^1];
        Assert.Equal(2.0, total.M22, 6);
        Assert.Equal(30.0, total.Ty, 6);
    }

    [Fact]
    public void CtrlOnACornerDistortsAndSendsCorners()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(130, -20, KeyModifiers.Ctrl));

        var handle = Assert.Single(port.Handles);
        var corners = Assert.Single(handle.Corners);
        Assert.Equal(new PointD(130, -20), corners.TopRight);
        Assert.Equal(new PointD(0, 0), corners.TopLeft);
        Assert.True(controller.IsQuadMode);
        Assert.False(Assert.IsType<TransformOptionsViewModel>(controller.Options).IsNumericEntryEnabled);
    }

    [Fact]
    public void WithQuadChordsOffACtrlCornerDragStaysAnOrdinaryTransform()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null)
        {
            AllowQuadChords = false,
        };
        controller.Begin();

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(130, -20, KeyModifiers.Ctrl));

        var handle = Assert.Single(port.Handles);
        Assert.Empty(handle.Corners);
        Assert.NotEmpty(handle.Matrices);
        Assert.False(controller.IsQuadMode);
    }

    [Fact]
    public void AfterAnUpgradeEveryDragSendsCorners()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(120, 0, KeyModifiers.Ctrl));
        controller.PointerUp(At(120, 0));
        int matrices = port.Handles[0].Matrices.Count;

        // The bottom edge's handle, still at (50, 50): the distort moved only the top-right corner.
        controller.PointerDown(At(50, 50));
        controller.PointerMove(At(50, 80));

        Assert.Equal(matrices, port.Handles[0].Matrices.Count);
        Assert.Equal(2, port.Handles[0].Corners.Count);
    }

    [Fact]
    public void AFoldingDragIsNotSent()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();

        // The top-right corner dragged past the bottom-left one crosses two edges.
        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(-50, 80, KeyModifiers.Ctrl));

        Assert.Empty(port.Handles[0].Corners);
    }

    [Fact]
    public void CornerChordsOnAnAffineOnlyTargetScaleAndExplainOnce()
    {
        var (controller, port, reported) = New(bounds: new RectD(0, 0, 100, 50));
        port.SupportsPerspectiveAnswer = false;
        controller.Begin();

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(120, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(140, 0, KeyModifiers.Ctrl));

        Assert.Empty(port.Handles[0].Corners);
        Assert.Equal(2, port.Handles[0].Matrices.Count);
        Assert.Single(reported, m => m.Contains("Distort", StringComparison.Ordinal));
    }

    [Fact]
    public void OverASelectionTheRefusalBlamesTheSelectionNotTheLayer()
    {
        var (controller, _, reported) = New(hasSelection: true);
        controller.Begin();

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(120, 0, KeyModifiers.Ctrl));

        var message = Assert.Single(reported);
        Assert.Contains("selection", message, StringComparison.Ordinal);
        Assert.DoesNotContain("raster", message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverALayerThatCannotTakeItTheRefusalBlamesTheLayer()
    {
        var (controller, port, reported) = New();
        port.SupportsPerspectiveAnswer = false;
        controller.Begin();

        controller.PointerDown(At(100, 0, KeyModifiers.Ctrl));
        controller.PointerMove(At(120, 0, KeyModifiers.Ctrl));

        var message = Assert.Single(reported);
        Assert.Contains("raster", message, StringComparison.Ordinal);
        Assert.DoesNotContain("selection", message, StringComparison.Ordinal);
    }

    [Fact]
    public void DistortModeMovesACornerWithoutAChord()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Distort);

        controller.PointerDown(At(0, 50));
        controller.PointerMove(At(-10, 70));

        Assert.True(Assert.Single(port.Transforms).StartAsPerspective);
        var corners = Assert.Single(port.Handles[0].Corners);
        Assert.Equal(new PointD(-10, 70), corners.BottomLeft);
        // A plain corner scale would also land the dragged corner on the pointer, but it would carry the
        // top-left corner with it; a distort leaves every other corner where it was.
        Assert.Equal(new PointD(0, 0), corners.TopLeft);
    }

    [Fact]
    public void APerspectiveDragKeepsItsAxisWhenItCrossesTheDiagonal()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Perspective);

        controller.PointerDown(At(0, 0));
        controller.PointerMove(At(20, 5));
        controller.PointerMove(At(20, 22));

        var last = port.Handles[0].Corners[^1];
        Assert.Equal(new PointD(20, 0), last.TopLeft);
        Assert.Equal(new PointD(80, 0), last.TopRight);
        Assert.Equal(new PointD(0, 50), last.BottomLeft);
    }

    [Fact]
    public void APerspectiveDragChoosesItsAxisOnlyOnceItHasMovedEnough()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Perspective);

        // A one-pixel wobble that leans vertical must not lock the axis the drag then runs across.
        controller.PointerDown(At(0, 0));
        controller.PointerMove(At(1, 2));
        Assert.Empty(port.Handles[0].Corners);

        controller.PointerMove(At(20, 5));
        var last = port.Handles[0].Corners[^1];
        Assert.Equal(new PointD(20, 0), last.TopLeft);
        Assert.Equal(new PointD(0, 50), last.BottomLeft);
    }

    [Fact]
    public void EachGrabChoosesItsOwnAxis()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Perspective);
        controller.PointerDown(At(0, 0));
        controller.PointerMove(At(20, 0));
        controller.PointerUp(At(20, 0));

        // The bottom-left corner, still at (0, 50), pulled downward this time.
        controller.PointerDown(At(0, 50));
        controller.PointerMove(At(0, 70));

        var last = port.Handles[0].Corners[^1];
        Assert.Equal(new PointD(0, 70), last.BottomLeft);
        Assert.Equal(new PointD(20, -20), last.TopLeft);
    }

    [Fact]
    public void ChoosingPerspectiveDuringAFreeTransformSwitchesTheLiveGesture()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin();
        controller.PointerDown(At(100, 25));
        controller.PointerMove(At(200, 25));
        controller.PointerUp(At(200, 25));

        controller.Begin(TransformStartMode.Perspective);

        // No chord: the mode, not the modifiers, makes this a perspective pull, and it starts from the
        // frame the scale left rather than from the untransformed bounds.
        controller.PointerDown(At(200, 0));
        controller.PointerMove(At(230, 0));

        Assert.Single(port.Transforms);
        var corners = Assert.Single(port.Handles[0].Corners);
        Assert.Equal(new PointD(230, 0), corners.TopRight);
        Assert.Equal(new PointD(-30, 0), corners.TopLeft);
        Assert.Equal(new PointD(200, 50), corners.BottomRight);
    }

    [Fact]
    public void ChoosingDistortDuringAPerspectiveGestureSwitchesToIt()
    {
        var (controller, port, _) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Perspective);

        controller.Begin(TransformStartMode.Distort);
        controller.PointerDown(At(100, 0));
        controller.PointerMove(At(130, -20));

        var corners = Assert.Single(port.Handles[0].Corners);
        Assert.Equal(new PointD(130, -20), corners.TopRight);
        Assert.Equal(new PointD(0, 0), corners.TopLeft);
    }

    [Fact]
    public void ChoosingPerspectiveOverAnAffineOnlyGestureExplainsAndKeepsScaling()
    {
        var (controller, port, reported) = New(bounds: new RectD(0, 0, 100, 50));
        port.SupportsPerspectiveAnswer = false;
        controller.Begin();

        controller.Begin(TransformStartMode.Perspective);
        controller.PointerDown(At(100, 0));
        controller.PointerMove(At(120, 0));

        Assert.Single(reported, m => m.Contains("Perspective", StringComparison.Ordinal));
        Assert.Empty(port.Handles[0].Corners);
        Assert.Single(port.Handles[0].Matrices);
    }

    [Fact]
    public async Task EnterBeforeAnyDistortDragEndsQuietly()
    {
        var (controller, port, reported) = New(bounds: new RectD(0, 0, 100, 50));
        controller.Begin(TransformStartMode.Perspective);

        controller.HandleKey(new KeyChord(0x0D, false, false, false));
        await controller.LastOperation;

        Assert.False(controller.IsActive);
        Assert.Equal(0, port.Handles[0].Commits);
        Assert.Equal(1, port.Handles[0].Cancels);
        Assert.Empty(reported);
    }

    [Fact]
    public void TheGrabRadiusFollowsAZoomMadeMidTransform()
    {
        var (controller, _, _) = New();
        controller.SetViewScale(1.0);
        double before = controller.GrabRadiusForTest;

        controller.SetViewScale(4.0);

        Assert.Equal(before / 4.0, controller.GrabRadiusForTest, 9);
    }

    [Fact]
    public async Task CommitLive_AppliesTheLiveTransform()
    {
        var (controller, port, _) = New();
        controller.Begin();

        Assert.True(await controller.CommitLiveAsync());

        Assert.False(controller.IsActive);
        Assert.Equal(1, Assert.Single(port.Handles).Commits);
    }

    [Fact]
    public async Task CommitLive_ARefusedCommit_AnswersFalseAndSaysWhy()
    {
        var (controller, port, reported) = New();
        port.NextCommitRefusal = "The layer is locked.";
        controller.Begin();

        Assert.False(await controller.CommitLiveAsync());

        Assert.Contains("The layer is locked.", reported);
    }

    [Fact]
    public async Task CommitLive_WithNothingLive_AnswersTrue()
    {
        var (controller, port, _) = New();

        Assert.True(await controller.CommitLiveAsync());

        Assert.Empty(port.Handles);
    }
}
