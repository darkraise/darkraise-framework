namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ResizableTests
{
    public ResizableTests() => ThemeManager.Initialize();

    private static Resizable TwoPane(float? leftFraction = null, Orientation orientation = Orientation.Horizontal)
    {
        var r = new Resizable
        {
            Orientation = orientation,
            Left = new Panel(),
            Right = new Panel(),
        };
        if (leftFraction is { } f)
            r.LeftFraction = f;
        return r;
    }

    private static void Arrange(Resizable r, int w, int h)
    {
        r.IsVisualNode = true;
        r.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    [Fact]
    public void TwoPane_HasTwoPanelsAndOneHandle()
    {
        var r = TwoPane();
        Assert.Equal(2, r.PanelCountForTest);
        Assert.Equal(1, r.HandleCountForTest);
    }

    [Fact]
    public void TwoPane_DefaultsToEqualSplit()
    {
        var r = TwoPane();
        Assert.Equal(50f, r.SizeForTest(0), 1);
        Assert.Equal(50f, r.SizeForTest(1), 1);
    }

    [Fact]
    public void LeftFraction_SetsSplit()
    {
        var r = TwoPane(0.3f);
        Assert.Equal(30f, r.SizeForTest(0), 1);
        Assert.Equal(70f, r.SizeForTest(1), 1);
    }

    [Fact]
    public void Layout_ArrangesPanesAndHandleNonOverlapping()
    {
        var r = TwoPane();
        Arrange(r, 520, 120);
        var left = r.PanelRectForTest(0);
        var right = r.PanelRectForTest(1);
        var handle = r.HandleForTest(0);

        Assert.Equal(0, left.X);
        Assert.Equal(left.X + left.Width, handle.X); // handle begins where left ends
        Assert.Equal(8, handle.Width); // default HandleSize
        Assert.Equal(handle.X + handle.Width, right.X); // right begins after the handle
        Assert.Equal(520, right.X + right.Width); // together they cover the full width
        Assert.Equal(120, left.Height); // full cross height
    }

    [Fact]
    public void Handle_HasHorizontalResizeCursor()
    {
        Assert.Equal(CursorType.SizeWE, TwoPane().HandleForTest(0).Cursor);
    }

    [Fact]
    public void Vertical_HandleHasVerticalResizeCursor()
    {
        Assert.Equal(CursorType.SizeNS, TwoPane(orientation: Orientation.Vertical).HandleForTest(0).Cursor);
    }

    [Fact]
    public void Drag_ResizesAndKeepsBothPanesVisible() // the no-collapse-to-full regression
    {
        var r = TwoPane();
        Arrange(r, 520, 120);
        r.ResizeFromHandleForTest(0, 130f); // drag the divider toward the left quarter

        float a = r.SizeForTest(0);
        float b = r.SizeForTest(1);
        Assert.InRange(a, 1f, 99f);
        Assert.InRange(b, 1f, 99f);
        Assert.Equal(100f, a + b, 1);
    }

    [Fact]
    public void Drag_RespectsMinSize()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 50, minSize: 30);
        r.AddPanel(new Panel(), size: 50);
        Arrange(r, 520, 120);

        r.ResizeFromHandleForTest(0, 10f); // try to crush the left pane below its min
        Assert.Equal(30f, r.SizeForTest(0), 1);
        Assert.Equal(70f, r.SizeForTest(1), 1);
    }

    [Fact]
    public void Nudge_AdjustsAdjacentPair()
    {
        var r = TwoPane();
        r.NudgeHandleForTest(0, 10f);
        Assert.Equal(60f, r.SizeForTest(0), 1);
        Assert.Equal(40f, r.SizeForTest(1), 1);
    }

    [Fact]
    public void ThreePane_HasTwoHandles_AndCoversWidth()
    {
        var r = new Resizable();
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        Assert.Equal(3, r.PanelCountForTest);
        Assert.Equal(2, r.HandleCountForTest);

        Arrange(r, 600, 100);
        var p2 = r.PanelRectForTest(2);
        Assert.Equal(600, p2.X + p2.Width); // last pane reaches the right edge
        Assert.True(System.Math.Abs(r.PanelRectForTest(0).Width - p2.Width) <= 2); // even split
    }

    [Fact]
    public void Vertical_SplitsByHeight()
    {
        var r = TwoPane(0.4f, Orientation.Vertical);
        Arrange(r, 360, 220);
        var top = r.PanelRectForTest(0);
        var bottom = r.PanelRectForTest(1);

        Assert.Equal(360, top.Width); // full cross width
        Assert.Equal(0, top.Y);
        Assert.True(top.Height < bottom.Height); // 40 / 60
        Assert.Equal(220, bottom.Y + bottom.Height);
    }

    [Fact]
    public void AddPanel_WhenAlreadySized_DoesNotThrow()
    {
        // The demo sizes the control before adding panels; a panel's Add() relayouts before its
        // handle exists, which previously indexed a missing handle and threw.
        var r = new Resizable { Width = 520, Height = 120 };
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        r.AddPanel(new Panel());
        Assert.Equal(3, r.PanelCountForTest);
        Assert.Equal(2, r.HandleCountForTest);
    }

    [Fact]
    public void Handle_PaintsGripDots()
    {
        var ctx = new RecordingDrawingContext();
        TwoPane().HandleForTest(0).PaintContentForTest(ctx, new Rectangle(0, 0, 8, 120));
        Assert.True(ctx.Rects.Count(x => x.Op == "FillEllipse") >= 3); // three grip dots
    }

    [Fact]
    public void Drag_SurvivesContentReplacement()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);
        r.ResizeFromHandleForTest(0, 350f); // drag well past the 30 seed
        float dragged = r.SizeForTest(0);
        Assert.True(dragged > 40f);

        r.Right = new Panel(); // re-runs Normalize — must not reset to the seed
        Assert.Equal(dragged, r.SizeForTest(0), 1);
    }

    [Fact]
    public void InitialLayout_HonorsMinSize()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 10, minSize: 30); // below its min
        r.AddPanel(new Panel(), size: 90);
        Assert.Equal(30f, r.SizeForTest(0), 1); // clamped up at rest, before any drag
        Assert.Equal(70f, r.SizeForTest(1), 1);
    }

    [Fact]
    public void HandleDrag_RoundTripsPointer()
    {
        var r = TwoPane();
        Arrange(r, 520, 120);
        var h = r.HandleForTest(0);
        h.BeginDragForTest(4, 60); // grab the band centre
        h.DragToForTest(4 - 130, 60); // move the pointer 130px left in owner space

        Assert.InRange(r.SizeForTest(0), 1f, 49f);
        Assert.Equal(100f, r.SizeForTest(0) + r.SizeForTest(1), 1);
    }

    [Fact]
    public void HandleDrag_GrabOffsetPreventsSnap()
    {
        var r = TwoPane();
        Arrange(r, 520, 120);
        var h = r.HandleForTest(0);
        h.BeginDragForTest(7, 60); // grab near the band's right edge
        h.DragToForTest(7, 60); // pointer unchanged → the divider must not jump
        Assert.Equal(50f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void ThreePane_MiddleHandle_LeavesFirstPaneUntouched()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 30);
        r.AddPanel(new Panel(), size: 40);
        r.AddPanel(new Panel(), size: 30);
        Arrange(r, 600, 100);
        float first = r.SizeForTest(0);

        r.ResizeFromHandleForTest(1, 400f); // drag the middle handle
        Assert.Equal(first, r.SizeForTest(0), 1); // pane 0 is unaffected
        Assert.Equal(100f, r.SizeForTest(0) + r.SizeForTest(1) + r.SizeForTest(2), 1);
    }

    [Fact]
    public void Vertical_Drag_ResizesByHeight()
    {
        var r = TwoPane(orientation: Orientation.Vertical);
        Arrange(r, 200, 400);
        r.ResizeFromHandleForTest(0, 120f); // y pointer
        Assert.InRange(r.SizeForTest(0), 1f, 99f);
        Assert.Equal(100f, r.SizeForTest(0) + r.SizeForTest(1), 1);
    }

    [Fact]
    public void Drag_RespectsMinAndMax()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 50, minSize: 20, maxSize: 80);
        r.AddPanel(new Panel(), size: 50);
        Arrange(r, 520, 120);

        r.ResizeFromHandleForTest(0, 5000f); // far past the right
        Assert.Equal(80f, r.SizeForTest(0), 1); // clamped to max
        r.ResizeFromHandleForTest(0, -5000f); // far past the left
        Assert.Equal(20f, r.SizeForTest(0), 1); // clamped to min
    }

    [Fact]
    public void KeyboardNudge_AdjustsPair()
    {
        // containers.md keyboard: "Arrow keys along the split axis nudge 1% per press".
        var r = TwoPane();
        var h = r.HandleForTest(0);
        h.KeyDownForTest(0x27); // VK_RIGHT → +1
        Assert.Equal(51f, r.SizeForTest(0), 1);
        h.KeyDownForTest(0x25); // VK_LEFT → -1
        Assert.Equal(50f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void KeyboardNudge_WithShift_UsesTenPercent()
    {
        // containers.md keyboard: "Shift+arrow nudges 10%".
        var r = TwoPane();
        var h = r.HandleForTest(0);
        h.OnKeyDown(0x27, shift: true);
        Assert.Equal(60f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void HomeEnd_SnapToThePairsMinMax()
    {
        // containers.md keyboard: "Home/End snap to the panel pair's min/max".
        var r = new Resizable { Width = 400, Height = 100 };
        r.AddPanel(new Panel(), size: 50f, minSize: 20f, maxSize: 80f);
        r.AddPanel(new Panel(), size: 50f, minSize: 10f, maxSize: 90f);
        r.ArrangeOverride(new Rectangle(0, 0, 400, 100));
        var h = r.HandleForTest(0);

        h.OnKeyDown(0x24, shift: false); // VK_HOME
        Assert.Equal(20f, r.SizeForTest(0), 1); // pane A at its min

        h.OnKeyDown(0x23, shift: false); // VK_END
        Assert.Equal(80f, r.SizeForTest(0), 1); // pane A at its max
    }

    [Fact]
    public void Enter_ResetsToTheInitialSplit()
    {
        // containers.md keyboard: "Enter or double-click resets to the initial split". Headless
        // (no FrameScheduler) the 150ms ease snaps — same convention as every animated control.
        var r = TwoPane(); // declared 50/50
        var h = r.HandleForTest(0);
        h.OnKeyDown(0x27, shift: true); // move to 60/40
        Assert.Equal(60f, r.SizeForTest(0), 1);

        h.OnKeyDown(0x0D, shift: false); // VK_RETURN
        Assert.Equal(50f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void Handle_NoBandFill_AccentOnlyWhileDragging()
    {
        // CL-33 (containers.md states, D6 recipe): hover dims the hairline/grip toward the accent
        // (Lerp(rest, Primary.Base, 0.6f)) — a hint, not the full color — NO band fill ("a filled
        // 8px bar reads as a scrollbar"); pressed/dragging stays the visibly stronger, full accent.
        var t = ThemeManager.Current;
        var hoverLine = Color.Lerp(t.Border, t.Primary.Base, 0.6f);
        var hoverDot = Color.Lerp(t.ForegroundMuted, t.Primary.Base, 0.6f);
        var r = TwoPane();
        var h = r.HandleForTest(0);
        h.OnMouseEnter();

        var ctx = new RecordingDrawingContext();
        h.PaintContentForTest(ctx, new Rectangle(0, 0, 8, 100));

        Assert.DoesNotContain(ctx.Rects, x => x.Op == "FillRectangle" && x.W > 2f && x.H > 2f); // no band fill
        Assert.Contains(ctx.Rects, x => x.Op == "FillRectangle" && x.Color.Equals(hoverLine)); // dimmed hairline
        Assert.DoesNotContain(ctx.Rects, x => x.Color.Equals(t.Primary.Base)); // full accent = drag only
        Assert.Contains(ctx.Rects, x => x.Op == "FillEllipse" && x.Color.Equals(hoverDot)); // dimmed grip

        h.IsPressed = true;
        var drag = new RecordingDrawingContext();
        h.PaintContentForTest(drag, new Rectangle(0, 0, 8, 100));
        Assert.Contains(drag.Rects, x => x.Op == "FillRectangle" && x.Color.Equals(t.Primary.Base)); // full-accent hairline
        Assert.Contains(drag.Rects, x => x.Op == "FillEllipse" && x.Color.Equals(t.Primary.Base)); // full-accent grip
    }

    [Fact]
    public void Handle_FocusVisibleWithoutHover_KeepsBorderHoverHairline()
    {
        // containers.md Focus-visible row is untouched by the D6 hover recipe: keyboard focus alone
        // (no pointer hover) must still read BorderHover, not the new dimmed-accent hover tint.
        var t = ThemeManager.Current;
        var r = TwoPane();
        var h = r.HandleForTest(0);
        h.IsFocusVisible = true;

        var ctx = new RecordingDrawingContext();
        h.PaintContentForTest(ctx, new Rectangle(0, 0, 8, 100));

        Assert.Contains(ctx.Rects, x => x.Op == "FillRectangle" && x.Color.Equals(t.BorderHover));
        Assert.DoesNotContain(ctx.Rects, x => x.Color.Equals(t.Primary.Base));
    }

    [Fact]
    public void OrientationChange_UpdatesHandleCursor()
    {
        var r = TwoPane();
        Assert.Equal(CursorType.SizeWE, r.HandleForTest(0).Cursor);
        r.Orientation = Orientation.Vertical;
        Assert.Equal(CursorType.SizeNS, r.HandleForTest(0).Cursor);
    }

    [Fact]
    public void ShowGrip_False_PaintsNoDots()
    {
        var r = TwoPane();
        r.ShowGrip = false;
        var ctx = new RecordingDrawingContext();
        r.HandleForTest(0).PaintContentForTest(ctx, new Rectangle(0, 0, 8, 120));
        Assert.DoesNotContain(ctx.Rects, x => x.Op == "FillEllipse");
    }

    // ── Unbounded measure guard (CL-7) ──

    [Fact]
    public void MeasureOverride_Horizontal_UnboundedBothAxes_SumsPanelHugWidths_MaxesCrossHeight()
    {
        var r = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = new Marker { FixedMeasure = new Size(100, 50) },
            Right = new Marker { FixedMeasure = new Size(150, 80) },
        };

        var size = r.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(100 + 150 + 8, size.Width); // both panels' hug widths + one 8px (default HandleSize) band
        Assert.Equal(80, size.Height); // max of the two panels' hug heights
    }

    [Fact]
    public void MeasureOverride_Vertical_UnboundedBothAxes_SumsPanelHugHeights_MaxesCrossWidth()
    {
        var r = new Resizable
        {
            Orientation = Orientation.Vertical,
            Left = new Marker { FixedMeasure = new Size(120, 60) },
            Right = new Marker { FixedMeasure = new Size(90, 40) },
        };

        var size = r.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(60 + 40 + 8, size.Height);
        Assert.Equal(120, size.Width); // max of the two panels' hug widths
    }

    // ── Collapse ──

    [Fact]
    public void Collapse_HidesThePaneAndItsHandle_AndTheSiblingFillsTheGroup()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);
        var right = r.Right!;

        r.SetPanelCollapsed(1, true);

        Assert.True(r.IsPanelCollapsed(1));
        Assert.False(r.IsPanelCollapsed(0));
        Assert.False(right.Visible);
        Assert.Equal(0, r.PanelRectForTest(1).Width);
        Assert.Equal(0f, r.SizeForTest(1));
        Assert.Equal(100f, r.SizeForTest(0), 1);
        Assert.Equal(new Rectangle(0, 0, 520, 120), r.PanelRectForTest(0));
        Assert.False(r.HandleForTest(0).Visible);
    }

    [Fact]
    public void Collapse_TheFirstPane_LetsTheSecondStartAtTheEdge()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);

        r.SetPanelCollapsed(0, true);

        Assert.False(r.Left!.Visible);
        Assert.Equal(new Rectangle(0, 0, 520, 120), r.PanelRectForTest(1));
        Assert.False(r.HandleForTest(0).Visible);
    }

    [Fact]
    public void Collapse_KeepsTheContentAChild_AndDoesNotDisposeIt()
    {
        var r = TwoPane();
        Arrange(r, 520, 120);
        var right = r.Right!;

        r.SetPanelCollapsed(1, true);

        Assert.Contains(right, r.Children);
        Assert.Same(r, right.Parent);
        Assert.Same(right, r.Right);
        Assert.False(right.IsDisposed);
    }

    [Fact]
    public void Restore_BringsBackTheDraggedShareAndTheHandle()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);
        r.ResizeFromHandleForTest(0, 350f);
        float dragged = r.SizeForTest(0);
        var leftBefore = r.PanelRectForTest(0);
        var rightBefore = r.PanelRectForTest(1);
        Assert.True(dragged > 40f);

        r.SetPanelCollapsed(1, true);
        Arrange(r, 520, 120);
        r.SetPanelCollapsed(1, false);
        Arrange(r, 520, 120);

        Assert.False(r.IsPanelCollapsed(1));
        Assert.True(r.Right!.Visible);
        Assert.True(r.HandleForTest(0).Visible);
        Assert.Equal(dragged, r.SizeForTest(0), 1);
        Assert.Equal(leftBefore, r.PanelRectForTest(0));
        Assert.Equal(rightBefore, r.PanelRectForTest(1));
    }

    [Fact]
    public void Collapse_IsIdempotent_AndRestoreOfAnOpenPaneChangesNothing()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);

        r.SetPanelCollapsed(1, false);
        Assert.Equal(30f, r.SizeForTest(0), 1);

        r.SetPanelCollapsed(1, true);
        r.SetPanelCollapsed(1, true);
        r.SetPanelCollapsed(1, false);
        Arrange(r, 520, 120);
        Assert.Equal(30f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void Collapse_OutOfRangeIndex_Throws()
    {
        var r = TwoPane();
        Assert.Throws<System.ArgumentOutOfRangeException>(() => r.SetPanelCollapsed(2, true));
        Assert.Throws<System.ArgumentOutOfRangeException>(() => r.IsPanelCollapsed(-1));
    }

    [Fact]
    public void Collapse_BlocksDragsAndNudgesOnTheHiddenPair()
    {
        var r = TwoPane(0.3f);
        Arrange(r, 520, 120);
        r.SetPanelCollapsed(1, true);

        r.ResizeFromHandleForTest(0, 100f);
        r.NudgeHandleForTest(0, -10f);
        r.SetPanelCollapsed(1, false);

        Assert.Equal(30f, r.SizeForTest(0), 1);
    }

    [Fact]
    public void Collapse_ContentReplacedWhileCollapsed_StaysHidden()
    {
        var r = TwoPane();
        r.SetPanelCollapsed(1, true);

        var replacement = new Panel();
        r.Right = replacement;

        Assert.False(replacement.Visible);
        Assert.True(r.IsPanelCollapsed(1));
    }

    [Fact]
    public void Collapse_LastOfThree_HidesOnlyTheHandleBesideIt()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 30);
        r.AddPanel(new Panel(), size: 30);
        r.AddPanel(new Panel(), size: 40);
        Arrange(r, 600, 100);

        r.SetPanelCollapsed(2, true);

        Assert.True(r.HandleForTest(0).Visible);
        Assert.False(r.HandleForTest(1).Visible);
        var a = r.PanelRectForTest(0);
        var b = r.PanelRectForTest(1);
        Assert.Equal(0, a.X);
        Assert.Equal(a.X + a.Width, r.HandleForTest(0).X);
        Assert.Equal(r.HandleForTest(0).X + 8, b.X);
        Assert.Equal(600, b.X + b.Width); // the two left fill the group, one handle between them
        Assert.True(System.Math.Abs(a.Width - b.Width) <= 1); // 30:30 shares
    }

    [Fact]
    public void Collapse_MiddleOfThree_HidesBothHandlesBesideIt()
    {
        var r = new Resizable();
        r.AddPanel(new Panel(), size: 30);
        r.AddPanel(new Panel(), size: 40);
        r.AddPanel(new Panel(), size: 30);
        Arrange(r, 600, 100);

        r.SetPanelCollapsed(1, true);

        Assert.False(r.HandleForTest(0).Visible);
        Assert.False(r.HandleForTest(1).Visible);
        var a = r.PanelRectForTest(0);
        var c = r.PanelRectForTest(2);
        Assert.Equal(0, a.X);
        Assert.Equal(a.X + a.Width, c.X);
        Assert.Equal(600, c.X + c.Width);
    }

    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    [Fact]
    public void Collapse_AndRestore_EachAskTheHostForOneLayout()
    {
        var host = new CountingHost();
        var r = TwoPane(0.3f);
        host.Add(r);
        Arrange(r, 520, 120);

        host.Layouts = 0;
        r.SetPanelCollapsed(1, true);
        Assert.Equal(1, host.Layouts);

        host.Layouts = 0;
        r.SetPanelCollapsed(1, false);
        Assert.Equal(1, host.Layouts);
    }

    private sealed class SeedingSplit : Resizable
    {
        public float SeedTo = 0.25f;

        public override void PerformLayout()
        {
            if (Width > 0)
                SeedLeftFraction(SeedTo);
            base.PerformLayout();
        }
    }

    [Fact]
    public void SeedLeftFraction_SetsTheSplitFromInsideLayout_WithoutAskingTheHost()
    {
        var host = new CountingHost();
        var r = new SeedingSplit { Left = new Panel(), Right = new Panel() };
        host.Add(r);
        Arrange(r, 520, 120);
        Assert.Equal(25f, r.SizeForTest(0), 1);

        host.Layouts = 0;
        r.SeedTo = 0.4f;
        r.PerformLayout();

        Assert.Equal(40f, r.SizeForTest(0), 1);
        Assert.Equal(205, r.PanelRectForTest(0).Width); // 40% of 512 usable
        Assert.Equal(0, host.Layouts);
    }

    [Fact]
    public void SeedLeftFraction_RaisesNoCommit()
    {
        var r = new SeedingSplit { Left = new Panel(), Right = new Panel() };
        bool raised = false;
        r.LeftFractionCommitted += _ => raised = true;

        Arrange(r, 520, 120);

        Assert.False(raised);
    }

    [Fact]
    public void Collapse_MeasureLeavesOutTheHiddenPaneAndHandle()
    {
        var r = new Resizable
        {
            Orientation = Orientation.Horizontal,
            Left = new Marker { FixedMeasure = new Size(100, 50) },
            Right = new Marker { FixedMeasure = new Size(150, 80) },
        };
        r.SetPanelCollapsed(1, true);

        var size = r.MeasureOverride(new Size(int.MaxValue, int.MaxValue));

        Assert.Equal(100, size.Width);
        Assert.Equal(50, size.Height);
    }
}
