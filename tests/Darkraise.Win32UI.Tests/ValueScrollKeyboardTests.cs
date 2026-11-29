namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 4.5b (DR-3, DR-14, DR-18, CL-22): keyboard operation for the four value/scroll-position
/// controls — Slider, AngleSlider, RatingGroup, ScrollViewer. Exact key maps come from
/// range-pickers.md ("Slider"/"AngleSlider"/"RatingGroup" Keyboard &amp; accessibility sections)
/// and containers.md ("ScrollViewer" Keyboard &amp; accessibility).
/// </summary>
[Collection("ThemeManager")]
public class ValueScrollKeyboardTests
{
    public ValueScrollKeyboardTests() => ThemeManager.Initialize();

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkPageUp = 0x21;
    private const int VkPageDown = 0x22;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkDelete = 0x2E;
    private const int VkBack = 0x08;
    private const int VkEscape = 0x1B;

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    // ── Slider (DR-3) ──

    [Fact]
    public void Slider_RightArrow_IncrementsByStep()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 10,
            Step = 2,
            Value = 4,
        };
        Assert.True(s.OnKeyDown(VkRight));
        Assert.Equal(6, s.Value);
    }

    [Fact]
    public void Slider_UpArrow_IncrementsByStep()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 10,
            Step = 2,
            Value = 4,
        };
        Assert.True(s.OnKeyDown(VkUp));
        Assert.Equal(6, s.Value);
    }

    [Fact]
    public void Slider_LeftArrow_DecrementsByStep()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 10,
            Step = 2,
            Value = 4,
        };
        Assert.True(s.OnKeyDown(VkLeft));
        Assert.Equal(2, s.Value);
    }

    [Fact]
    public void Slider_DownArrow_DecrementsByStep()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 10,
            Step = 2,
            Value = 4,
        };
        Assert.True(s.OnKeyDown(VkDown));
        Assert.Equal(2, s.Value);
    }

    [Fact]
    public void Slider_ShiftArrow_UsesTenTimesStep()
    {
        // NativeMethods.GetKeyState reads the real keyboard and isn't settable from a test
        // (see InputRouter.HandleTabKey's own doc comment on the same constraint) — Slider's
        // OnKeyDown(int) reads it and forwards to this explicit-shift overload, which is what
        // the test drives directly, mirroring InputRouter.HandleTabKey(ctrl, shift).
        var s = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 2,
            Value = 50,
        };
        Assert.True(s.OnKeyDown(VkRight, shift: true));
        Assert.Equal(70, s.Value);

        Assert.True(s.OnKeyDown(VkLeft, shift: true));
        Assert.Equal(50, s.Value);
    }

    [Fact]
    public void Slider_PageUpPageDown_UseTenTimesStep()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 100,
            Step = 2,
            Value = 50,
        };
        Assert.True(s.OnKeyDown(VkPageUp));
        Assert.Equal(70, s.Value);

        Assert.True(s.OnKeyDown(VkPageDown));
        Assert.Equal(50, s.Value);
    }

    [Fact]
    public void Slider_HomeEnd_JumpToMinAndMax()
    {
        var s = new Slider
        {
            Min = 5,
            Max = 50,
            Value = 20,
        };
        Assert.True(s.OnKeyDown(VkEnd));
        Assert.Equal(50, s.Value);

        Assert.True(s.OnKeyDown(VkHome));
        Assert.Equal(5, s.Value);
    }

    [Fact]
    public void Slider_UnhandledKey_ReturnsFalse_AndBubbles()
    {
        var s = new Slider
        {
            Min = 0,
            Max = 10,
            Value = 5,
        };
        Assert.False(s.OnKeyDown((int)'A'));
        Assert.Equal(5, s.Value);
    }

    [Fact]
    public void Slider_EscDuringDrag_RestoresPreDragValue()
    {
        // Drives the real router path (Task 4.3's HandleEscape) rather than calling
        // OnKeyDown directly — this is the mandated Esc-precedence check: no overlay is open
        // and no activation is armed, so HandleEscape must fall through to BubbleKeyDown and
        // reach the focused Slider's own OnKeyDown, where the drag-cancel lives.
        var (window, router) = WireWindow();
        var s = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 30,
            IsVisualNode = true,
        };
        s.OwnerWindow = window;
        s.ArrangeOverride(new Rectangle(0, 0, 200, 32)); // gives the track a nonzero width to click into
        router.SetFocus(s, focusVisible: true);

        s.OnMouseDown(MouseButton.Left, 80, 8); // drag jumps the value away from 30
        Assert.NotEqual(30, s.Value);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(30, s.Value);
    }

    [Fact]
    public void Slider_EscNotDragging_FallsThroughNormally_NoOverlayNoArmedActivation()
    {
        // Companion to the drag-cancel test: confirms 4.3's HandleEscape does NOT
        // unconditionally swallow Esc — with nothing armed and no overlay open, the key
        // reaches the focused Slider's OnKeyDown (which has nothing to cancel, so it
        // declines and the value is untouched).
        var (window, router) = WireWindow();
        var s = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 30,
            IsVisualNode = true,
        };
        s.OwnerWindow = window;
        router.SetFocus(s, focusVisible: true);

        Assert.False(router.HandleKeyDown(VkEscape));
        Assert.Equal(30, s.Value);
    }

    // ── AngleSlider (DR-14) ──

    [Fact]
    public void AngleSlider_Step_DefaultsToOneDegree()
    {
        Assert.Equal(1f, new AngleSlider().Step);
    }

    [Fact]
    public void AngleSlider_RightArrow_IncrementsByStep()
    {
        var a = new AngleSlider { ValueDegrees = 10, Step = 5 };
        Assert.True(a.OnKeyDown(VkRight));
        Assert.Equal(15f, a.ValueDegrees);
    }

    [Fact]
    public void AngleSlider_UpArrow_IncrementsByStep()
    {
        var a = new AngleSlider { ValueDegrees = 10, Step = 5 };
        Assert.True(a.OnKeyDown(VkUp));
        Assert.Equal(15f, a.ValueDegrees);
    }

    [Fact]
    public void AngleSlider_LeftDownArrow_DecrementsByStep()
    {
        var a = new AngleSlider { ValueDegrees = 10, Step = 5 };
        Assert.True(a.OnKeyDown(VkLeft));
        Assert.Equal(5f, a.ValueDegrees);

        a.ValueDegrees = 10;
        Assert.True(a.OnKeyDown(VkDown));
        Assert.Equal(5f, a.ValueDegrees);
    }

    [Fact]
    public void AngleSlider_ShiftArrow_Uses15Degrees()
    {
        // Same explicit-shift test seam as Slider — see the comment on Slider_ShiftArrow_UsesTenTimesStep.
        var a = new AngleSlider { ValueDegrees = 10, Step = 1 };
        Assert.True(a.OnKeyDown(VkRight, shift: true));
        Assert.Equal(25f, a.ValueDegrees);

        Assert.True(a.OnKeyDown(VkLeft, shift: true));
        Assert.Equal(10f, a.ValueDegrees);
    }

    [Fact]
    public void AngleSlider_Home_SetsZero()
    {
        var a = new AngleSlider { ValueDegrees = 200 };
        Assert.True(a.OnKeyDown(VkHome));
        Assert.Equal(0f, a.ValueDegrees);
    }

    [Fact]
    public void AngleSlider_WrapsAcross0And360()
    {
        var a = new AngleSlider { ValueDegrees = 359, Step = 2 };
        Assert.True(a.OnKeyDown(VkRight)); // 359 + 2 = 361 -> wraps to 1
        Assert.Equal(1f, a.ValueDegrees);
    }

    // ── RatingGroup (DR-18) ──

    [Fact]
    public void RatingGroup_InteractiveInstance_IsFocusable()
    {
        Assert.True(new RatingGroup().Focusable);
    }

    [Fact]
    public void RatingGroup_ReadOnlyInstance_IsNotFocusable()
    {
        Assert.False(new RatingGroup { IsReadOnly = true }.Focusable);
    }

    [Fact]
    public void RatingGroup_TogglingReadOnly_UpdatesFocusable_BothDirections()
    {
        var r = new RatingGroup();
        Assert.True(r.Focusable);
        r.IsReadOnly = true;
        Assert.False(r.Focusable);
        r.IsReadOnly = false;
        Assert.True(r.Focusable);
    }

    [Fact]
    public void RatingGroup_RightUpArrow_IncrementsByOne_WithoutAllowHalf()
    {
        var r = new RatingGroup { Max = 5, Value = 2 };
        Assert.True(r.OnKeyDown(VkRight));
        Assert.Equal(3.0, r.Value);

        Assert.True(r.OnKeyDown(VkUp));
        Assert.Equal(4.0, r.Value);
    }

    [Fact]
    public void RatingGroup_LeftDownArrow_DecrementsByOne_WithoutAllowHalf()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        Assert.True(r.OnKeyDown(VkLeft));
        Assert.Equal(2.0, r.Value);

        Assert.True(r.OnKeyDown(VkDown));
        Assert.Equal(1.0, r.Value);
    }

    [Fact]
    public void RatingGroup_Arrows_StepByHalf_WithAllowHalf()
    {
        var r = new RatingGroup
        {
            Max = 5,
            Value = 2,
            AllowHalf = true,
        };
        Assert.True(r.OnKeyDown(VkRight));
        Assert.Equal(2.5, r.Value);
    }

    [Fact]
    public void RatingGroup_Home_SetsLowestNonZeroRating()
    {
        // range-pickers.md:347-348 — "Home = 1 (lowest real rating)", not 0.
        var r = new RatingGroup { Max = 5, Value = 3.5 };
        Assert.True(r.OnKeyDown(VkHome));
        Assert.Equal(1.0, r.Value);
    }

    [Fact]
    public void RatingGroup_End_SetsMax()
    {
        var r = new RatingGroup { Max = 5, Value = 1 };
        Assert.True(r.OnKeyDown(VkEnd));
        Assert.Equal(5.0, r.Value);
    }

    [Fact]
    public void RatingGroup_DeleteOrBackspace_ClearsToZero()
    {
        var r = new RatingGroup { Max = 5, Value = 3 };
        Assert.True(r.OnKeyDown(VkDelete));
        Assert.Equal(0.0, r.Value);

        r.Value = 3;
        Assert.True(r.OnKeyDown(VkBack));
        Assert.Equal(0.0, r.Value);
    }

    [Fact]
    public void RatingGroup_ReadOnly_ArrowKeys_DoNotChangeValue()
    {
        var r = new RatingGroup
        {
            Max = 5,
            Value = 2,
            IsReadOnly = true,
        };
        Assert.False(r.OnKeyDown(VkRight));
        Assert.Equal(2.0, r.Value);
    }

    [Fact]
    public void RatingGroup_FocusVisible_ShowsFocusRing_WithRadiusSm()
    {
        var r = new RatingGroup { Max = 5 };
        r.IsFocusVisible = true;

        Assert.NotNull(r.CurrentBoxStyle.FocusRing);
        Assert.Equal(ThemeManager.Current.RadiusSm, r.CurrentBoxStyle.Radius.Uniform);
    }

    [Fact]
    public void RatingGroup_NotFocusVisible_NoFocusRing()
    {
        var r = new RatingGroup { Max = 5 };
        Assert.Null(r.CurrentBoxStyle.FocusRing);
    }

    // ── ScrollViewer (CL-22) ──

    private static ScrollViewer CreateVerticalOverflowViewer(
        out Panel child,
        int viewW = 200,
        int viewH = 150,
        int contentH = 600
    )
    {
        child = new Panel { Height = contentH };
        var viewer = new ScrollViewer();
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, viewW, viewH));
        return viewer;
    }

    private static ScrollViewer CreateHorizontalOverflowViewer(
        out Panel child,
        int viewW = 200,
        int viewH = 150,
        int contentW = 600
    )
    {
        child = new Panel { Width = contentW, Height = viewH };
        var viewer = new ScrollViewer { HorizontalScrollEnabled = true };
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, viewW, viewH));
        return viewer;
    }

    /// <summary>A viewer whose content fits entirely within the viewport — no vertical overflow,
    /// so it must NOT be a tab stop and must NOT swallow scroll keys (CL-22 fix-round-1).</summary>
    private static ScrollViewer CreateNonOverflowingViewer(out Panel child, int viewW = 200, int viewH = 150, int contentH = 60)
    {
        child = new Panel { Height = contentH };
        var viewer = new ScrollViewer();
        viewer.Add(child);
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);
        viewer.ArrangeOverride(new Rectangle(0, 0, viewW, viewH));
        return viewer;
    }

    [Fact]
    public void ScrollViewer_OverflowingContent_IsFocusable() => Assert.True(CreateVerticalOverflowViewer(out _).Focusable);

    [Fact]
    public void ScrollViewer_OverflowingContent_WithoutAScrollTabStop_IsNotFocusable()
    {
        var viewer = new ScrollViewer { TabStopWhenScrollable = false };
        viewer.Add(new Panel { Height = 600 });
        viewer.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(viewer);

        viewer.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        Assert.False(viewer.Focusable);
    }

    [Fact]
    public void ScrollViewer_ContentShorterThanViewport_IsNotFocusable() =>
        Assert.False(CreateNonOverflowingViewer(out _).Focusable);

    [Fact]
    public void ScrollViewer_ContentShorterThanViewport_ArrowKey_ReturnsFalse_AndBubbles()
    {
        var viewer = CreateNonOverflowingViewer(out _);

        Assert.False(viewer.OnKeyDown(VkDown));
        Assert.Equal(0, viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_ContentGrowsAfterConstruction_BecomesFocusable()
    {
        var viewer = CreateNonOverflowingViewer(out var child, viewH: 150, contentH: 60);
        Assert.False(viewer.Focusable);

        child.Height = 600; // now taller than the 150px viewport
        viewer.PerformLayout();

        Assert.True(viewer.Focusable);
    }

    [Fact]
    public void ScrollViewer_DownArrow_ScrollsOneCell()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out _);

        Assert.True(viewer.OnKeyDown(VkDown));
        clock.Advance(2_000);

        Assert.Equal(ThemeManager.Current.Cell, viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_UpArrow_ScrollsBackOneCell()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out _);

        viewer.OnKeyDown(VkDown);
        clock.Advance(2_000);
        Assert.Equal(ThemeManager.Current.Cell, viewer.ScrollY);

        Assert.True(viewer.OnKeyDown(VkUp));
        clock.Advance(2_000);
        Assert.Equal(0, viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_PageDown_ScrollsViewportMinusOneLine()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out _, viewH: 150);

        Assert.True(viewer.OnKeyDown(VkPageDown));
        clock.Advance(2_000);

        Assert.Equal(150 - ThemeManager.Current.Cell, viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_PageUp_ScrollsBackViewportMinusOneLine()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out _, viewH: 150);

        viewer.OnKeyDown(VkEnd);
        clock.Advance(2_000);
        int max = viewer.MaxScrollY;

        Assert.True(viewer.OnKeyDown(VkPageUp));
        clock.Advance(2_000);

        Assert.Equal(max - (150 - ThemeManager.Current.Cell), viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_HomeEnd_JumpToExtents()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateVerticalOverflowViewer(out _);

        Assert.True(viewer.OnKeyDown(VkEnd));
        clock.Advance(2_000);
        Assert.Equal(viewer.MaxScrollY, viewer.ScrollY);

        Assert.True(viewer.OnKeyDown(VkHome));
        clock.Advance(2_000);
        Assert.Equal(0, viewer.ScrollY);
    }

    [Fact]
    public void ScrollViewer_RightArrow_ScrollsHorizontally_WhenOverflowEnabled()
    {
        using var clock = new SmoothScrollerClock();
        var viewer = CreateHorizontalOverflowViewer(out _);

        Assert.True(viewer.OnKeyDown(VkRight));
        clock.Advance(2_000);

        Assert.Equal(ThemeManager.Current.Cell, viewer.ScrollX);
    }

    [Fact]
    public void ScrollViewer_LeftRight_NotConsumed_WhenHorizontalScrollDisabled()
    {
        var viewer = CreateVerticalOverflowViewer(out _); // HorizontalScrollEnabled defaults false
        Assert.False(viewer.OnKeyDown(VkRight));
        Assert.False(viewer.OnKeyDown(VkLeft));
    }

    [Fact]
    public void ScrollViewer_UpDown_NotConsumed_WhenVerticalScrollDisabled()
    {
        var viewer = new ScrollViewer { VerticalScrollEnabled = false };
        Assert.False(viewer.OnKeyDown(VkDown));
        Assert.False(viewer.OnKeyDown(VkUp));
    }

    [Fact]
    public void ScrollViewer_FocusVisible_ShowsFocusRing()
    {
        var viewer = new ScrollViewer();
        viewer.IsFocusVisible = true;
        Assert.NotNull(viewer.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void ScrollViewer_NotFocusVisible_NoFocusRing()
    {
        var viewer = new ScrollViewer();
        Assert.Null(viewer.CurrentBoxStyle.FocusRing);
    }
}
