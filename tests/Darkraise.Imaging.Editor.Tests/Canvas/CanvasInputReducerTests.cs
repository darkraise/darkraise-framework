using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasInputReducerTests
{
    private static CanvasViewState View(double scale = 1.0) => new(scale, new PointD(0, 0));

    [Fact]
    public void CtrlWheel_ZoomsAndKeepsTheDocumentPointUnderTheCursorFixed()
    {
        var r = new CanvasInputReducer();
        var v = View();
        var cursor = new PointD(500, 400);
        var before = v.ScreenToDocument(cursor);

        var outcome = r.Wheel(v, new MouseWheelEventArgs(120, false, KeyModifiers.Ctrl, 500, 400));

        Assert.Equal(CanvasInputEffect.ViewChanged, outcome.Effect);
        Assert.True(outcome.View.Scale > v.Scale);
        Assert.Equal(before.X, outcome.View.ScreenToDocument(cursor).X, 6);
        Assert.Equal(before.Y, outcome.View.ScreenToDocument(cursor).Y, 6);
    }

    [Fact]
    public void CtrlWheel_HonoursTheDpiScale_WhenAnchoringTheZoom()
    {
        var r = new CanvasInputReducer { DpiScale = 2.0 };
        var v = View();
        var physicalCursor = new PointD(200, 100); // 100,50 DIP at 200% DPI
        var before = v.ScreenToDocument(physicalCursor);

        var outcome = r.Wheel(v, new MouseWheelEventArgs(120, false, KeyModifiers.Ctrl, 100, 50));

        Assert.Equal(before.X, outcome.View.ScreenToDocument(physicalCursor).X, 6);
    }

    [Fact]
    public void PlainWheel_ScrollsVerticallyByAnExactAmount_AndNeverZooms()
    {
        var r = new CanvasInputReducer();
        var v = View(scale: 2.0);

        var outcome = r.Wheel(v, new MouseWheelEventArgs(120, false, KeyModifiers.None, 10, 10));

        Assert.Equal(v.Scale, outcome.View.Scale, 9);
        Assert.Equal(0.0, outcome.View.DocumentOrigin.X, 9);
        Assert.Equal(-60.0, outcome.View.DocumentOrigin.Y, 6); // 120 physical px / scale 2, wheel forward scrolls up
    }

    [Fact]
    public void HighResolutionWheel_ScalesWithTheDelta_NotItsSign()
    {
        var r = new CanvasInputReducer();
        var v = View();

        var half = r.Wheel(v, new MouseWheelEventArgs(60, false, KeyModifiers.None, 0, 0));
        var full = r.Wheel(v, new MouseWheelEventArgs(120, false, KeyModifiers.None, 0, 0));
        var back = r.Wheel(v, new MouseWheelEventArgs(-120, false, KeyModifiers.None, 0, 0));

        Assert.Equal(-60.0, half.View.DocumentOrigin.Y, 6); // Math.Sign() would give -120 here
        Assert.Equal(-120.0, full.View.DocumentOrigin.Y, 6);
        Assert.Equal(120.0, back.View.DocumentOrigin.Y, 6);
    }

    [Fact]
    public void HorizontalWheel_PansTheXAxis_AndLeavesYAlone()
    {
        var r = new CanvasInputReducer();

        // Window.HandleRetainedMouseWheel folds Shift+wheel into Horizontal, so the flag alone selects the axis.
        var outcome = r.Wheel(View(), new MouseWheelEventArgs(120, true, KeyModifiers.Shift, 0, 0));

        Assert.Equal(-120.0, outcome.View.DocumentOrigin.X, 6);
        Assert.Equal(0.0, outcome.View.DocumentOrigin.Y, 9);
    }

    [Fact]
    public void MiddleDrag_Pans_ByThePhysicalDelta_AndTakesCapture()
    {
        var r = new CanvasInputReducer();
        var v = View(scale: 2.0);

        var down = r.MouseDown(v, MouseButton.Middle, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(CanvasInputEffect.BeginCapture, down.Effect);
        Assert.True(r.IsPanning);

        var move = r.MouseMove(down.View, 20, 0, KeyModifiers.None);
        Assert.Equal(CanvasInputEffect.ViewChanged, move.Effect);
        Assert.Equal(-10.0, move.View.DocumentOrigin.X, 6);

        var up = r.MouseUp(move.View, MouseButton.Middle, 20, 0, KeyModifiers.None);
        Assert.Equal(CanvasInputEffect.EndCapture, up.Effect);
        Assert.False(r.IsPanning);

        var after = r.MouseMove(up.View, 500, 0, KeyModifiers.None);
        Assert.Equal(CanvasInputEffect.ToolPointerMove, after.Effect); // pan is over; the tool gets it
        Assert.Equal(-10.0, after.View.DocumentOrigin.X, 6);
    }

    [Fact]
    public void PanDelta_IsIncremental_NotMeasuredFromTheAnchor()
    {
        var r = new CanvasInputReducer();
        var v = r.MouseDown(View(scale: 2.0), MouseButton.Middle, 0, 0, KeyModifiers.None, 1).View;

        v = r.MouseMove(v, 20, 0, KeyModifiers.None).View;
        v = r.MouseMove(v, 40, 0, KeyModifiers.None).View;

        Assert.Equal(-20.0, v.DocumentOrigin.X, 6); // 40 physical total; a non-re-anchoring reducer gives -30
    }

    [Fact]
    public void SpaceHeld_TurnsALeftDragIntoAPan_AndReleasingRestoresTheTool()
    {
        var r = new CanvasInputReducer();
        r.BeginTemporaryPan();
        r.BeginTemporaryPan(); // key auto-repeat: must stay idempotent
        Assert.True(r.SpaceHeld);

        var down = r.MouseDown(View(), MouseButton.Left, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(CanvasInputEffect.BeginCapture, down.Effect);
        Assert.True(r.IsPanning);
        var up = r.MouseUp(down.View, MouseButton.Left, 0, 0, KeyModifiers.None);

        r.EndTemporaryPan();
        Assert.False(r.SpaceHeld);
        var toolDown = r.MouseDown(up.View, MouseButton.Left, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(
            CanvasInputEffect.BeginCapture | CanvasInputEffect.ToolPointerDown,
            toolDown.Effect
        );
    }

    [Fact]
    public void ToolMouseUp_ReleasesCaptureAndForwardsThePointerUpToTheTool()
    {
        var r = new CanvasInputReducer();
        var v = View();
        var down = r.MouseDown(v, MouseButton.Left, 3, 4, KeyModifiers.None, 1);
        Assert.False(r.IsPanning);

        var up = r.MouseUp(down.View, MouseButton.Left, 3, 4, KeyModifiers.None);

        Assert.Equal(CanvasInputEffect.EndCapture | CanvasInputEffect.ToolPointerUp, up.Effect);
        Assert.Equal(PointerButton.Left, up.Pointer.Button);
        Assert.Equal(3.0, up.Pointer.Document.X, 9);
        Assert.Equal(4.0, up.Pointer.Document.Y, 9);
    }

    [Fact]
    public void ToolPointerEvents_CarryDocumentSpace_Modifiers_AndClickCount()
    {
        var r = new CanvasInputReducer { DpiScale = 2.0 };
        var v = new CanvasViewState(2.0, new PointD(5, 7));

        var outcome = r.MouseDown(v, MouseButton.Right, 50, 25, KeyModifiers.Ctrl, clickCount: 2);

        Assert.True(outcome.Effect.HasFlag(CanvasInputEffect.ToolPointerDown));
        Assert.Equal(PointerButton.Right, outcome.Pointer.Button);
        Assert.Equal(KeyModifiers.Ctrl, outcome.Pointer.Modifiers);
        Assert.Equal(2, outcome.Pointer.ClickCount);
        Assert.Equal(100.0, outcome.Pointer.Physical.X, 9); // 50 DIP * 2.0
        Assert.Equal(55.0, outcome.Pointer.Document.X, 6); // 5 + 100/2
        Assert.Equal(32.0, outcome.Pointer.Document.Y, 6); // 7 + 50/2
    }

    [Fact]
    public void MoveDuringADrag_CarriesTheHeldButton_AndClearsItOnRelease()
    {
        var r = new CanvasInputReducer();

        var down = r.MouseDown(View(), MouseButton.Left, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(
            PointerButton.Left,
            r.MouseMove(down.View, 10, 10, KeyModifiers.None).Pointer.Button
        );

        var up = r.MouseUp(down.View, MouseButton.Left, 10, 10, KeyModifiers.None);
        Assert.Equal(
            PointerButton.None,
            r.MouseMove(up.View, 20, 20, KeyModifiers.None).Pointer.Button
        );

        // A hardcoded Left would satisfy the first arm; the right-drag arm is what rules it out.
        var rightDown = r.MouseDown(up.View, MouseButton.Right, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(
            PointerButton.Right,
            r.MouseMove(rightDown.View, 5, 5, KeyModifiers.None).Pointer.Button
        );
    }

    [Fact]
    public void CtrlWheel_AccumulatesPartialNotches_SoThreeThirdsMatchOneWholeNotch()
    {
        var hiRes = new CanvasInputReducer();
        var v = View();
        for (var i = 0; i < 3; i++)
            v = hiRes.Wheel(v, new MouseWheelEventArgs(40, false, KeyModifiers.Ctrl, 0, 0)).View;

        var standard = new CanvasInputReducer()
            .Wheel(View(), new MouseWheelEventArgs(120, false, KeyModifiers.Ctrl, 0, 0))
            .View;

        Assert.Equal(1.25, v.Scale, 9); // rounding each event up would land on 2.0
        Assert.Equal(standard.Scale, v.Scale, 9);
        Assert.Equal(0.0, v.DocumentOrigin.X, 9);
    }

    [Fact]
    public void CtrlWheel_PartialNotchAlone_LeavesTheLadderWhereItWas()
    {
        var r = new CanvasInputReducer();

        var outcome = r.Wheel(View(), new MouseWheelEventArgs(40, false, KeyModifiers.Ctrl, 0, 0));

        Assert.Equal(1.0, outcome.View.Scale, 9);
    }

    [Fact]
    public void CtrlWheel_CoalescedNotches_ZoomOneRungEach()
    {
        var r = new CanvasInputReducer();

        // A fast flick, or a driver that folds two notches into one WM_MOUSEWHEEL.
        var two = r.Wheel(View(), new MouseWheelEventArgs(240, false, KeyModifiers.Ctrl, 0, 0));
        Assert.Equal(1.5, two.View.Scale, 9); // 1.0 -> 1.25 -> 1.5, not a single rung

        var back = r.Wheel(two.View, new MouseWheelEventArgs(-360, false, KeyModifiers.Ctrl, 0, 0));
        Assert.Equal(0.6667, back.View.Scale, 9); // 1.5 -> 1.25 -> 1.0 -> 0.6667
    }

    [Fact]
    public void CtrlWheel_SubNotchEvent_ReportsNoViewChangeAtAll()
    {
        var r = new CanvasInputReducer();
        var v = View();

        var outcome = r.Wheel(v, new MouseWheelEventArgs(40, false, KeyModifiers.Ctrl, 0, 0));

        // ViewChanged drives a viewport re-spec and a repaint; an identity view still pays for both.
        Assert.Equal(CanvasInputEffect.None, outcome.Effect);
        Assert.Equal(v.Scale, outcome.View.Scale, 9);
        Assert.Equal(v.DocumentOrigin.X, outcome.View.DocumentOrigin.X, 9);
        Assert.Equal(v.DocumentOrigin.Y, outcome.View.DocumentOrigin.Y, 9);
    }

    [Fact]
    public void CtrlWheel_ReversingDirection_DiscardsResidueEarnedTheOtherWay()
    {
        var r = new CanvasInputReducer();
        var v = r.Wheel(View(), new MouseWheelEventArgs(80, false, KeyModifiers.Ctrl, 0, 0)).View;
        Assert.Equal(1.0, v.Scale, 9);

        v = r.Wheel(v, new MouseWheelEventArgs(-120, false, KeyModifiers.Ctrl, 0, 0)).View;

        // Carrying the +80 forward would net -40 and swallow a deliberate whole notch backwards.
        Assert.Equal(0.6667, v.Scale, 9);
    }

    [Fact]
    public void CaptureLostMidPan_LeavesNoLatchedAnchor()
    {
        var r = new CanvasInputReducer();
        var down = r.MouseDown(View(scale: 2.0), MouseButton.Middle, 0, 0, KeyModifiers.None, 1);
        Assert.True(r.IsPanning); // positive control: the drag really was armed

        // The framework raises WM_CAPTURECHANGED only inside the popup families, so an ordinary
        // control loses capture — alt-tab, a modal, WM_CANCELMODE — with no MouseUp to close the drag.
        r.Reset();

        Assert.False(r.IsPanning);
        var hover = r.MouseMove(down.View, 200, 0, KeyModifiers.None);
        // A latched anchor pans the canvas on every hover move with no button held.
        Assert.Equal(CanvasInputEffect.ToolPointerMove, hover.Effect);
        Assert.Equal(0.0, hover.View.DocumentOrigin.X, 9);

        // And the next press must reach the tool rather than fall out of MouseDown's IsPanning
        // early return, which returns Effect.None forever.
        var next = r.MouseDown(hover.View, MouseButton.Left, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(
            CanvasInputEffect.BeginCapture | CanvasInputEffect.ToolPointerDown,
            next.Effect
        );
    }

    [Fact]
    public void FocusLostWhileSpaceIsHeld_DoesNotLatchTemporaryPanForever()
    {
        var r = new CanvasInputReducer();
        r.BeginTemporaryPan();
        Assert.True(r.SpaceHeld); // positive control

        // Alt-tabbing away delivers the Space key-up to whichever window took focus, never here.
        r.Reset();

        Assert.False(r.SpaceHeld);
        var down = r.MouseDown(View(), MouseButton.Left, 0, 0, KeyModifiers.None, 1);
        // A latched SpaceHeld turns every left press into a pan, so no tool receives another
        // pointer-down for the rest of the session.
        Assert.Equal(
            CanvasInputEffect.BeginCapture | CanvasInputEffect.ToolPointerDown,
            down.Effect
        );
        Assert.False(r.IsPanning);
    }

    [Fact]
    public void Reset_ClearsTheHeldButton_SoALaterMoveReportsNoButton()
    {
        var r = new CanvasInputReducer();
        var down = r.MouseDown(View(), MouseButton.Right, 0, 0, KeyModifiers.None, 1);
        Assert.Equal(
            PointerButton.Right,
            r.MouseMove(down.View, 5, 5, KeyModifiers.None).Pointer.Button
        );

        r.Reset();

        // Button on a move sample means "the button currently held", so a stale Right tells the
        // active tool a drag is still in flight after the drag was cancelled out from under it.
        Assert.Equal(
            PointerButton.None,
            r.MouseMove(down.View, 10, 10, KeyModifiers.None).Pointer.Button
        );
    }

    [Fact]
    public void Reset_DiscardsPartialWheelResidue()
    {
        var r = new CanvasInputReducer();
        var v = r.Wheel(View(), new MouseWheelEventArgs(80, false, KeyModifiers.Ctrl, 0, 0)).View;
        Assert.Equal(1.0, v.Scale, 9); // two thirds of a notch, banked but not yet spent

        r.Reset();

        // A wheel gesture does not span a focus change: carrying the banked 80 forward completes
        // the next event's 40 into a whole notch the user never rolled in one motion.
        v = r.Wheel(v, new MouseWheelEventArgs(40, false, KeyModifiers.Ctrl, 0, 0)).View;
        Assert.Equal(1.0, v.Scale, 9);
    }

    [Fact]
    public void DoubleClickDuringAPan_IsSwallowed()
    {
        // Control.OnMouseDoubleClick fires in addition to OnMouseDown, so a pan drag must not see a
        // second BeginCapture and must not leak the click to the tool.
        var r = new CanvasInputReducer();
        var v = r.MouseDown(View(), MouseButton.Middle, 0, 0, KeyModifiers.None, 1).View;

        var second = r.MouseDown(v, MouseButton.Middle, 0, 0, KeyModifiers.None, 2);

        Assert.Equal(CanvasInputEffect.None, second.Effect);
        Assert.True(r.IsPanning);
    }

    // ── The 125% display-scaling question (docs/v0.10a-deferred-findings.md §2, experiment 2) ──
    //
    // Production contract, read from framework source: Window's WM_MOUSEMOVE handler converts the
    // physical lParam through ToLogical(physical) = (int)MathF.Round(physical / scale) before
    // InputRouter forwards control-local logical ints to OnMouseMove, and ToPhysical multiplies them
    // back. Everything below pins what that round trip can and cannot lose at DpiScale = 1.25,
    // headlessly, so no desktop is involved.

    /// <summary>
    /// Experiment 2's headline case: the exact logical edges the failing crop-and-rotate check drags
    /// between, which are divisible by four and therefore map exactly at 1.25. If the reducer alone
    /// could produce the check's observed ±0.5 offsets from these inputs, this would fail; it passing
    /// attributes those offsets to a layer above this type.
    /// </summary>
    [Fact]
    public void CropDrag_At125Dpi_MapsDivisibleByFourLogicalEdgesExactly()
    {
        var r = new CanvasInputReducer { DpiScale = 1.25 };
        var v = View();

        var down = r.MouseDown(v, MouseButton.Left, 128, 92, KeyModifiers.None, 1);
        var up = r.MouseUp(down.View, MouseButton.Left, 452, 324, KeyModifiers.None);

        Assert.Equal(new PointD(160, 115), down.Pointer.Physical);
        Assert.Equal(new PointD(565, 405), up.Pointer.Physical);
        Assert.Equal(new PointD(160, 115), down.Pointer.Document);
        Assert.Equal(new PointD(565, 405), up.Pointer.Document);
    }

    /// <summary>
    /// The derivation the deferred finding rests on: every delivered logical int maps to a physical
    /// position on the 1.25 grid — a multiple of a quarter pixel — so a pointer position between grid
    /// points cannot be expressed by any tool, whatever it does afterwards. Exact equality is safe to
    /// assert because x * 1.25 is exact in double across this whole range.
    /// </summary>
    [Fact]
    public void At125Dpi_EveryDeliveredLogicalInt_LandsOnTheQuarterPixelGrid()
    {
        var r = new CanvasInputReducer { DpiScale = 1.25 };

        for (int x = -64; x <= 4096; x++)
        {
            var outcome = r.MouseMove(View(), x, 0, KeyModifiers.None);
            Assert.Equal(x * 1.25, outcome.Pointer.Physical.X, 9);
        }
    }

    /// <summary>
    /// Worst-case precision loss of the delivery contract itself, independent of any consumer: the
    /// framework delivers Round(p / 1.25) — MathF.Round, banker's rounding, exactly as DpiUtil computes
    /// it — and the reducer returns delivered * 1.25. The gap is bounded by half a delivery step
    /// (0.625 physical px) and reaches it (p = 1.25·m ± 0.625 lands on a sixteenth-step sample), so
    /// "sub-pixel crop precision at 125%" has a hard ceiling of ±0.625 per edge BEFORE any harness or
    /// view arithmetic joins in.
    /// </summary>
    [Fact]
    public void At125Dpi_IntegerDelivery_QuantizesTheTruePointerByAtMost0_625PhysicalPixels()
    {
        const float scale = 1.25f;
        double worst = 0;

        for (int step = -400; step <= 80000; step += 1)
        {
            double truePhysical = step * 0.0625;
            int delivered = (int)MathF.Round((float)(truePhysical / scale));
            double mapped = delivered * 1.25;
            worst = Math.Max(worst, Math.Abs(mapped - truePhysical));
        }

        Assert.Equal(0.625, worst, 3);
    }
}
