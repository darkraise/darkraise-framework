namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CheckBoxRadioTransitionTests
{
    public CheckBoxRadioTransitionTests() => ThemeManager.Initialize();

    [Fact]
    public void CheckBox_CheckTransition_EasesInAndOut()
    {
        var cb = new CheckBox();

        cb.BeginCheckAnimForTests(true); // target checked, progress starts at 0
        Assert.Equal(0.0, cb.CheckProgressForTests);
        cb.TickForTests(50f);
        Assert.InRange(cb.CheckProgressForTests, 0.01, 0.99); // eased partway, not snapped
        for (int i = 0; i < 60; i++)
            cb.TickForTests(50f);
        Assert.Equal(1.0, cb.CheckProgressForTests, 2); // settles fully checked

        cb.BeginCheckAnimForTests(false); // uncheck — progress starts at 1
        Assert.Equal(1.0, cb.CheckProgressForTests);
        cb.TickForTests(50f);
        Assert.InRange(cb.CheckProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            cb.TickForTests(50f);
        Assert.Equal(0.0, cb.CheckProgressForTests, 2);
    }

    [Fact]
    public void CheckBox_InitialChecked_SnapsWithoutAnimation()
    {
        var cb = new CheckBox { IsChecked = true };
        Assert.Equal(1.0, cb.CheckProgressForTests); // initial value snaps, never animates from 0
    }

    [Fact]
    public void CheckBox_Checked_RendersFullCheckmark_UncheckedRendersNone()
    {
        var checkd = new CheckBox { IsChecked = true };
        RenderTo(checkd, out var checkedCtx);
        Assert.Equal(2, checkedCtx.Rects.Count(r => r.Op == "DrawLine")); // the V, both segments

        var empty = new CheckBox();
        RenderTo(empty, out var emptyCtx);
        Assert.DoesNotContain(emptyCtx.Rects, r => r.Op == "DrawLine");
    }

    private static void RenderTo(CheckBox cb, out RecordingDrawingContext ctx)
    {
        cb.IsVisualNode = true;
        cb.ArrangeOverride(new Rectangle(0, 0, 24, 24));
        ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, 24, 24);
    }

    [Fact]
    public void RadioButton_SelectTransition_EasesInAndOut()
    {
        var rb = new RadioButton();

        rb.BeginSelectAnimForTests(true);
        Assert.Equal(0.0, rb.SelectProgressForTests);
        rb.TickForTests(50f);
        Assert.InRange(rb.SelectProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            rb.TickForTests(50f);
        Assert.Equal(1.0, rb.SelectProgressForTests, 2);

        rb.BeginSelectAnimForTests(false);
        rb.TickForTests(50f);
        Assert.InRange(rb.SelectProgressForTests, 0.01, 0.99);
        for (int i = 0; i < 60; i++)
            rb.TickForTests(50f);
        Assert.Equal(0.0, rb.SelectProgressForTests, 2);
    }

    [Fact]
    public void RadioButton_DotGrowsWithProgress()
    {
        var rb = new RadioButton { IsSelected = true }; // snaps to selected
        rb.IsVisualNode = true;
        rb.ArrangeOverride(new Rectangle(0, 0, 24, 24));

        var dotColor = ThemeManager.Current.Primary.Foreground;
        var full = new RecordingDrawingContext();
        VisualTreeRenderer.Render(rb, full, 24, 24);
        var fullDot = Assert.Single(full.Rects, r => r.Op == "FillEllipse" && r.Color == dotColor);
        Assert.InRange(fullDot.W, rb.InnerDotDiameter - 0.5f, rb.InnerDotDiameter + 0.5f); // full dot when selected

        // Mid-transition: half progress -> half-diameter dot.
        rb.BeginSelectAnimForTests(true);
        for (int i = 0; i < 60; i++)
            rb.TickForTests(50f);
        // settled to 1 again; drive a fresh half-way state
        rb.BeginSelectAnimForTests(true);
        rb.TickForTests(50f); // partway
        var partial = new RecordingDrawingContext();
        VisualTreeRenderer.Render(rb, partial, 24, 24);
        var partialDot = Assert.Single(partial.Rects, r => r.Op == "FillEllipse" && r.Color == dotColor);
        Assert.True(partialDot.W < fullDot.W, "growing dot is smaller than the full dot mid-transition");
    }

    // ── Tempo (Task 5.4, M-31): elapsed-ms progress tweens replace the old per-tick exponentials.
    // CheckBox/RadioButton: 150ms Entrance forward (unchecked/unselected -> checked/selected), 90ms
    // (150 * MotionExitFactor) Exit reverse — selection.md:51-54 / :114-117. ──

    [Fact]
    public void CheckBox_ForwardTransition_SettlesAt150ms_NotBefore()
    {
        var cb = new CheckBox();
        cb.BeginCheckAnimForTests(true);

        cb.TickForTests(149f);
        Assert.True(cb.CheckProgressForTests < 1.0, "150ms forward tempo must not settle at 149ms");

        cb.TickForTests(1f); // total 150ms
        Assert.Equal(1.0, cb.CheckProgressForTests, 3);
    }

    [Fact]
    public void CheckBox_ReverseTransition_SettlesAt90ms_NotBefore()
    {
        var cb = new CheckBox();
        cb.BeginCheckAnimForTests(false); // reverse leg: starts at 1, target 0

        cb.TickForTests(89f);
        Assert.True(cb.CheckProgressForTests > 0.0, "90ms reverse tempo must not settle at 89ms");

        cb.TickForTests(1f); // total 90ms
        Assert.Equal(0.0, cb.CheckProgressForTests, 3);
    }

    [Fact]
    public void RadioButton_ForwardTransition_SettlesAt150ms_NotBefore()
    {
        var rb = new RadioButton();
        rb.BeginSelectAnimForTests(true);

        rb.TickForTests(149f);
        Assert.True(rb.SelectProgressForTests < 1.0, "150ms forward tempo must not settle at 149ms");

        rb.TickForTests(1f); // total 150ms
        Assert.Equal(1.0, rb.SelectProgressForTests, 3);
    }

    [Fact]
    public void RadioButton_ReverseTransition_SettlesAt90ms_NotBefore()
    {
        var rb = new RadioButton();
        rb.BeginSelectAnimForTests(false); // reverse leg: starts at 1, target 0

        rb.TickForTests(89f);
        Assert.True(rb.SelectProgressForTests > 0.0, "90ms reverse tempo must not settle at 89ms");

        rb.TickForTests(1f); // total 90ms
        Assert.Equal(0.0, rb.SelectProgressForTests, 3);
    }

    // ── Frame-rate independence (M-31 acceptance): the eased progress after a given amount of
    // ELAPSED time must be the same regardless of how many ticks it took to accumulate that time —
    // the old per-tick exponential ran 2x faster on an 8ms scheduler than a 16ms HWND-timer fallback. ──

    [Fact]
    public void CheckBox_ForwardTransition_ProducesSameProgress_AtDifferentFrameCadences()
    {
        var eightMs = new CheckBox();
        eightMs.BeginCheckAnimForTests(true);
        var sixteenMs = new CheckBox();
        sixteenMs.BeginCheckAnimForTests(true);

        for (int i = 0; i < 10; i++)
            eightMs.TickForTests(8f); // 80ms total
        for (int i = 0; i < 5; i++)
            sixteenMs.TickForTests(16f); // 80ms total

        Assert.Equal(sixteenMs.CheckProgressForTests, eightMs.CheckProgressForTests, 3);

        for (int i = 0; i < 10; i++)
            eightMs.TickForTests(8f); // total 160ms -> past the 150ms duration
        for (int i = 0; i < 5; i++)
            sixteenMs.TickForTests(16f); // total 160ms

        Assert.Equal(1.0, eightMs.CheckProgressForTests, 3);
        Assert.Equal(1.0, sixteenMs.CheckProgressForTests, 3);
    }

    [Fact]
    public void RadioButton_ReverseTransition_ProducesSameProgress_AtDifferentFrameCadences()
    {
        var eightMs = new RadioButton();
        eightMs.BeginSelectAnimForTests(false);
        var sixteenMs = new RadioButton();
        sixteenMs.BeginSelectAnimForTests(false);

        for (int i = 0; i < 5; i++)
            eightMs.TickForTests(8f); // 40ms total
        for (int i = 0; i < 2; i++)
        {
            sixteenMs.TickForTests(16f);
        }
        sixteenMs.TickForTests(8f); // 40ms total (16+16+8)

        Assert.Equal(sixteenMs.SelectProgressForTests, eightMs.SelectProgressForTests, 3);

        for (int i = 0; i < 10; i++)
            eightMs.TickForTests(8f); // total 120ms -> past the 90ms reverse duration
        for (int i = 0; i < 5; i++)
            sixteenMs.TickForTests(16f); // total 120ms

        Assert.Equal(0.0, eightMs.SelectProgressForTests, 3);
        Assert.Equal(0.0, sixteenMs.SelectProgressForTests, 3);
    }

    // ── Mid-flight direction reversal (the old exponential got this for free) ──

    [Fact]
    public void CheckBox_MidFlightReversal_ResumesFromCurrentProgress_NoJump()
    {
        var cb = new CheckBox();
        cb.BeginCheckAnimForTests(true);
        cb.TickForTests(50f);
        double midProgress = cb.CheckProgressForTests;
        Assert.InRange(midProgress, 0.01, 0.99);

        cb.IsChecked = false; // reverse mid-flight via the real setter
        Assert.Equal(midProgress, cb.CheckProgressForTests, 6); // no jump the instant direction flips

        cb.TickForTests(1f);
        Assert.True(cb.CheckProgressForTests < midProgress, "progress must now move back toward 0, not continue up");
    }

    [Fact]
    public void RadioButton_MidFlightReversal_ResumesFromCurrentProgress_NoJump()
    {
        var rb = new RadioButton();
        rb.BeginSelectAnimForTests(true);
        rb.TickForTests(50f);
        double midProgress = rb.SelectProgressForTests;
        Assert.InRange(midProgress, 0.01, 0.99);

        rb.IsSelected = false; // reverse mid-flight via the real setter
        Assert.Equal(midProgress, rb.SelectProgressForTests, 6);

        rb.TickForTests(1f);
        Assert.True(rb.SelectProgressForTests < midProgress, "progress must now move back toward 0, not continue up");
    }

    // ── Registration + reduced motion (Task 5.3 seam, M-27 clamp) ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void CheckBox_Animating_IsRegistered_AndUnregistersOnceSettled()
    {
        var cb = new CheckBox { IsVisualNode = true };
        var window = WireWindow();
        cb.OwnerWindow = window;
        cb.ArrangeOverride(new Rectangle(0, 0, 24, 24)); // first layout: initializes, no animation yet

        cb.IsChecked = true; // real setter -> StartAnimation -> registers with the live scheduler
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(cb));

        var fx = (IFrameTickable)cb;
        fx.OnFrameTick(160f); // past the 150ms forward duration
        Assert.Equal(1.0, cb.CheckProgressForTests, 3);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(cb), "a settled CheckBox must stop ticking");
    }

    [Fact]
    public void CheckBox_ReducedMotion_SnapsOnNextTick_AndUnregistersImmediately()
    {
        var cb = new CheckBox { IsVisualNode = true };
        var window = WireWindow();
        cb.OwnerWindow = window;
        cb.ArrangeOverride(new Rectangle(0, 0, 24, 24));

        using var scope = new MotionSettingsScope(false);
        cb.IsChecked = true; // still registers -- the clamp lives in the tempo, not the registration gate
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(cb));

        var fx = (IFrameTickable)cb;
        fx.OnFrameTick(1f); // duration reads 0 under reduced motion -> settles on this very first tick
        Assert.Equal(1.0, cb.CheckProgressForTests, 3);
        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(cb),
            "reduced motion must leave no lingering registration"
        );
    }

    [Fact]
    public void RadioButton_Animating_IsRegistered_AndUnregistersOnceSettled()
    {
        var rb = new RadioButton { IsVisualNode = true };
        var window = WireWindow();
        rb.OwnerWindow = window;
        rb.ArrangeOverride(new Rectangle(0, 0, 24, 24));

        rb.IsSelected = true;
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(rb));

        var fx = (IFrameTickable)rb;
        fx.OnFrameTick(160f);
        Assert.Equal(1.0, rb.SelectProgressForTests, 3);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(rb), "a settled RadioButton must stop ticking");
    }

    [Fact]
    public void RadioButton_ReducedMotion_SnapsOnNextTick_AndUnregistersImmediately()
    {
        var rb = new RadioButton { IsVisualNode = true };
        var window = WireWindow();
        rb.OwnerWindow = window;
        rb.ArrangeOverride(new Rectangle(0, 0, 24, 24));

        using var scope = new MotionSettingsScope(false);
        rb.IsSelected = true;
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(rb));

        var fx = (IFrameTickable)rb;
        fx.OnFrameTick(1f);
        Assert.Equal(1.0, rb.SelectProgressForTests, 3);
        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(rb),
            "reduced motion must leave no lingering registration"
        );
    }
}
