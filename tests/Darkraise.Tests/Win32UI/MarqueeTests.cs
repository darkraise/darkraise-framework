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
}
