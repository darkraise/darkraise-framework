namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CountdownTimerTests
{
    public CountdownTimerTests() => ThemeManager.Initialize();

    [Fact]
    public void OnPaintContent_DrawsTextInFontFamilyMonoToken()
    {
        var timer = new CountdownTimer { Width = 160, Height = 60 };
        timer.IsVisualNode = true;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(timer, ctx, 160, 60);

        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontFamilyMono, text.FontFamily);
    }

    // ── Idle-tick lifecycle (Task 5.5, M-2): "Register with FrameScheduler as continuous only while
    // IsRunning; unregister on pause, elapsed, and dispose." CountdownTimer.ArrangeOverride previously
    // registered unconditionally, so a never-started (IsRunning defaults false), paused, or elapsed
    // timer kept the window's 8ms scheduler alive forever. ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 160, Height = 60 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void NeverStarted_DoesNotRegister_AfterArrange()
    {
        var timer = new CountdownTimer { IsVisualNode = true };
        var window = WireWindow();
        timer.OwnerWindow = window;

        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));

        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));
    }

    [Fact]
    public void Start_Registers()
    {
        var timer = new CountdownTimer { IsVisualNode = true };
        var window = WireWindow();
        timer.OwnerWindow = window;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));

        timer.Start();

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));
    }

    [Fact]
    public void Pause_Unregisters_AndRemainingStopsFalling()
    {
        var timer = new CountdownTimer { IsVisualNode = true, Initial = TimeSpan.FromSeconds(5) };
        var window = WireWindow();
        timer.OwnerWindow = window;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        timer.Start();

        var fx = (IFrameTickable)timer;
        fx.OnFrameTick(1000f);
        var remainingAtPause = timer.Remaining;

        timer.Pause();
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));

        fx.OnFrameTick(1000f); // paused — OnFrameTick still early-returns even called directly
        Assert.Equal(remainingAtPause, timer.Remaining);
    }

    [Fact]
    public void Resume_AfterPause_ReRegisters()
    {
        var timer = new CountdownTimer { IsVisualNode = true };
        var window = WireWindow();
        timer.OwnerWindow = window;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        timer.Start();
        timer.Pause();
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));

        timer.Start(); // restart

        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));
    }

    [Fact]
    public void Elapsed_Unregisters_AndFiresEventOnce()
    {
        var timer = new CountdownTimer { IsVisualNode = true, Initial = TimeSpan.FromMilliseconds(100) };
        var window = WireWindow();
        timer.OwnerWindow = window;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        timer.Start();

        int elapsedCount = 0;
        timer.Elapsed += () => elapsedCount++;

        var fx = (IFrameTickable)timer;
        fx.OnFrameTick(150f); // past Initial

        Assert.Equal(1, elapsedCount);
        Assert.False(timer.IsRunning);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));

        fx.OnFrameTick(50f); // already elapsed — no-op, no second event
        Assert.Equal(1, elapsedCount);
    }

    [Fact]
    public void Dispose_WhileRunning_Unregisters()
    {
        var timer = new CountdownTimer { IsVisualNode = true };
        var window = WireWindow();
        timer.OwnerWindow = window;
        timer.ArrangeOverride(new Rectangle(0, 0, 160, 60));
        timer.Start();
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));

        timer.Dispose();

        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(timer));
    }
}
