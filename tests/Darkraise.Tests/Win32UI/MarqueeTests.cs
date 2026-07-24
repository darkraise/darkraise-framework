namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MarqueeTests
{
    public MarqueeTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_ClipsScrollingTextToTheContentArea()
    {
        var marquee = new Marquee
        {
            Width = 500,
            Height = 24,
            Text = "Deploy succeeded • 4 jobs queued • Cache warmed • All systems nominal.    ",
        };
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        marquee.PaintContentForTest(ctx, content);

        // The scrolling copies run past the box edges; the clip is what keeps them inside.
        var clip = Assert.Single(ctx.Clips);
        Assert.Equal(content.X, clip.X, 1f);
        Assert.Equal(content.Y, clip.Y, 1f);
        Assert.Equal(content.Width, clip.W, 1f);
        Assert.Equal(content.Height, clip.H, 1f);
    }

    // ── Reduced motion (Task 5.3, M-27): feedback.md — offset rests at 0, no ticking. The
    // ellipsis/tooltip/"Show all" affordance is out of scope, ledgered for a later phase. ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 500, Height = 24 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void FrameTick_RestsOffsetAtZero_AndUnregisters_WhenAnimationsAreDisabledMidScroll()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // registers with the FrameScheduler

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        Assert.True(marquee.OffsetForTest > 0f);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-scroll
        fx.OnFrameTick(16f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee), "a frozen Marquee must stop ticking");
    }

    [Fact]
    public void OnPaintContent_ReRegisters_AfterAnimationsAreReEnabled()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        var ctx = new RecordingDrawingContext();
        var content = new Rectangle(0, 0, 500, 24);

        using (var scope = new MotionSettingsScope(false))
        {
            marquee.OwnerWindow = window;
            marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // reduced motion: never registers
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

            marquee.PaintContentForTest(ctx, content);
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee)); // still reduced
        }

        // Animations back on (scope disposed) — the next paint pass (the WM_SETTINGCHANGE
        // handler's invalidate) must re-arm it.
        marquee.PaintContentForTest(ctx, content);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    // ── Stop + visibility gating (Task 5.5, M-26): composes with the 5.3 reduced-motion gate above —
    // same OnFrameTick rest-and-unregister / paint-time re-arm shape, extended to also read IsScrolling
    // and Visible rather than adding a second mechanism. ──

    [Fact]
    public void IsScrolling_False_UnregistersAndRestsOffsetAtZero()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        Assert.True(marquee.OffsetForTest > 0f);

        marquee.IsScrolling = false;

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void IsScrolling_SameValue_IsNoOp()
    {
        var marquee = new Marquee();
        Assert.True(marquee.IsScrolling);

        marquee.IsScrolling = true; // guarded setter — no-op on the same value

        Assert.True(marquee.IsScrolling);
    }

    [Fact]
    public void IsScrolling_TrueAgain_ReRegistersAfterPaint_NotBeforeAPaintPass()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        marquee.IsScrolling = false;
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.IsScrolling = true;
        Assert.False(
            window.FrameScheduler!.IsRegisteredContinuousForTest(marquee),
            "flipping the flag alone must not register — only a paint pass re-arms, mirroring the reduced-motion gate"
        );

        var ctx = new RecordingDrawingContext();
        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void Visible_False_UnregistersOnNextTick_NotImmediately()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.Visible = false;
        Assert.True(
            window.FrameScheduler!.IsRegisteredContinuousForTest(marquee),
            "still registered until the next tick observes the hidden state"
        );

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(16f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    [Fact]
    public void Visible_TrueAgain_ReArmsOnPaint()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));
        marquee.Visible = false;
        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(16f);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.Visible = true;
        var ctx = new RecordingDrawingContext();
        marquee.PaintContentForTest(ctx, new Rectangle(0, 0, 500, 24));

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));
    }

    // ── Pause on hover (Task 3.10): holds the offset in place rather than routing through
    // IsScrolling, whose setter resets the offset to 0 — that would snap the strip back to the
    // start on every mouse-over instead of freezing it where it stands. ──

    [Fact]
    public void PauseOnHover_OnMouseEnter_HoldsOffsetAcrossTicks()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float heldOffset = marquee.OffsetForTest;
        Assert.True(heldOffset > 0f);

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);
        fx.OnFrameTick(500f);

        Assert.Equal(heldOffset, marquee.OffsetForTest);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee), "must stay registered to resume on leave");
    }

    [Fact]
    public void PauseOnHover_OnMouseLeave_ResumesFromTheHeldOffset_NotFromZero()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float heldOffset = marquee.OffsetForTest;

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f); // paused — offset must not move

        // Anti-IsScrolling-trap assertion: the offset must still be the pre-leave value, not 0 —
        // if pause were wired through IsScrolling, this would already have snapped to 0.
        Assert.Equal(heldOffset, marquee.OffsetForTest);

        marquee.OnMouseLeave();
        fx.OnFrameTick(500f);

        Assert.True(marquee.OffsetForTest > heldOffset, "resuming must advance from the held offset, not restart from 0");
    }

    [Fact]
    public void PauseOnHover_False_OnMouseEnter_DoesNotFreeze()
    {
        var marquee = new Marquee { IsVisualNode = true, Text = "status ticker" }; // PauseOnHover defaults to false
        var window = WireWindow();
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24));

        var fx = (IFrameTickable)marquee;
        fx.OnFrameTick(500f);
        float offsetBeforeHover = marquee.OffsetForTest;

        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);

        Assert.True(marquee.OffsetForTest > offsetBeforeHover);
    }

    [Fact]
    public void PauseOnHover_ReducedMotion_OffsetStaysZero_TickerUnaffected()
    {
        var marquee = new Marquee
        {
            IsVisualNode = true,
            Text = "status ticker",
            PauseOnHover = true,
        };
        var window = WireWindow();

        using var scope = new MotionSettingsScope(false);
        marquee.OwnerWindow = window;
        marquee.ArrangeOverride(new Rectangle(0, 0, 500, 24)); // reduced motion: never registers

        var fx = (IFrameTickable)marquee;
        marquee.OnMouseEnter();
        fx.OnFrameTick(500f);

        Assert.Equal(0f, marquee.OffsetForTest);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(marquee));

        marquee.OnMouseLeave();
        fx.OnFrameTick(500f);

        Assert.Equal(0f, marquee.OffsetForTest);
    }
}
