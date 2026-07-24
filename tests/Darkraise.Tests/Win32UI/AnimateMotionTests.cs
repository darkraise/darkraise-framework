namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Reduced motion (Task 5.3, M-27): media-motion.md's per-preset rows — Spin keeps running (progress
// exception), Pulse holds a static 70% dim, Ping shows the resting dot, Bounce comes to rest. Non-Spin
// presets also stop ticking while reduced and re-arm on the next paint pass once animations return.
[Collection("ThemeManager")]
public class AnimateMotionTests
{
    public AnimateMotionTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 80, Height = 80 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void Spin_KeepsAdvancing_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var a = new Animate { Type = AnimationType.Spin };

        float before = a.ProgressForTest;
        ((IFrameTickable)a).OnFrameTick(200f);

        Assert.True(a.ProgressForTest > before, "Spin is the reduced-motion exception — it keeps rotating");
    }

    [Fact]
    public void Pulse_FreezesAtStaticDim_AndUnregisters_WhenDisabledMidFlight()
    {
        var a = new Animate { Type = AnimationType.Pulse, IsVisualNode = true };
        var window = WireWindow();
        a.OwnerWindow = window;

        using (new MotionSettingsScope(true))
        {
            a.ArrangeOverride(new Rectangle(0, 0, 40, 40)); // registers while animations are on
            ((IFrameTickable)a).OnFrameTick(250f);
            Assert.True(a.ProgressForTest > 0f);
            Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(a));
        }

        float frozen = a.ProgressForTest;
        using (new MotionSettingsScope(false))
        {
            ((IFrameTickable)a).OnFrameTick(16f); // OS animations off mid-pulse

            Assert.Equal(frozen, a.ProgressForTest); // frozen — no further advance
            Assert.Equal(0.7f, a.GetAnimationOpacity()); // static 70% dim
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(a), "a frozen Pulse must stop ticking");
        }
    }

    [Fact]
    public void Ping_ShowsStaticDot_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var a = new Animate { Type = AnimationType.Ping };

        Assert.False(a.NeedsDualRender, "no expanding ring under reduced motion");
        Assert.Equal(1f, a.GetAnimationOpacity()); // the resting dot at full opacity, not the fading ring
    }

    [Fact]
    public void Bounce_RestsAndDoesNotRegister_WhenAnimationsAreDisabled()
    {
        var a = new Animate { Type = AnimationType.Bounce, IsVisualNode = true };
        var window = WireWindow();
        a.OwnerWindow = window;

        using var scope = new MotionSettingsScope(false);
        a.ArrangeOverride(new Rectangle(0, 0, 40, 40)); // reduced from the start — never registers
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(a));

        ((IFrameTickable)a).OnFrameTick(200f); // even if forced, it stays at rest
        Assert.Equal(0f, a.ProgressForTest);
        Assert.Equal(1f, a.GetAnimationOpacity());
    }

    [Fact]
    public void OnPaintContent_ReArms_AfterAnimationsAreReEnabled()
    {
        var a = new Animate { Type = AnimationType.Pulse, IsVisualNode = true };
        var window = WireWindow();
        var ctx = new RecordingDrawingContext();
        a.OwnerWindow = window;

        using (new MotionSettingsScope(false))
        {
            a.ArrangeOverride(new Rectangle(0, 0, 40, 40)); // reduced: never registers
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(a));
            a.PaintContentForTest(ctx);
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(a)); // still reduced
        }

        // Animations back on — the next paint pass (the WM_SETTINGCHANGE handler's invalidate) re-arms it.
        using (new MotionSettingsScope(true))
        {
            a.PaintContentForTest(ctx);
            Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(a));
        }
    }

    [Fact]
    public void Pulse_OpacityRange_IsWidened_30To100Percent()
    {
        using var scope = new MotionSettingsScope(true);
        var a = new Animate { Type = AnimationType.Pulse };

        // At _progress == 0: cos(0) = 1, opacity = 0.65 + 0.35 * 1 = 1.00 (max)
        a.SetProgressForTest(0f);
        Assert.InRange(a.GetAnimationOpacity(), 0.999f, 1.001f);

        // At _progress == 0.5: cos(π) = -1, opacity = 0.65 + 0.35 * (-1) = 0.30 (min)
        a.SetProgressForTest(0.5f);
        Assert.InRange(a.GetAnimationOpacity(), 0.299f, 0.301f);
    }
}
