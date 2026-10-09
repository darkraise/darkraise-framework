namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SkeletonTests
{
    public SkeletonTests() => ThemeManager.Initialize();

    [Fact]
    public void BoxRadius_TracksTheThemeRadiusAxis()
    {
        // A hardcoded literal wouldn't move with the axis — assert against non-default
        // settings so the test only passes when the radius genuinely tracks the token.
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0, (int)new Skeleton().CurrentBoxStyle.Radius.TopLeft); // square corners

            ThemeManager.SetRadius(Radius.Pill);
            Assert.Equal(ThemeManager.Current.RadiusSm, (int)new Skeleton().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    // ── Reduced motion (Task 5.3, M-27): status.md — the pulse freezes at 0.8 opacity, progress
    // stops, and the control unregisters from the FrameScheduler while reduced ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void Opacity_FreezesAt0_8_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var skeleton = new Skeleton();
        Assert.Equal(0.8f, skeleton.CurrentBoxStyle.Opacity);
    }

    [Fact]
    public void FrameTick_FreezesProgress_AndUnregisters_WhenAnimationsAreDisabledMidFlight()
    {
        var skeleton = new Skeleton { IsVisualNode = true };
        var window = WireWindow();
        skeleton.OwnerWindow = window;
        skeleton.ArrangeOverride(new Rectangle(0, 0, 100, 16)); // registers with the FrameScheduler

        var fx = (IFrameTickable)skeleton;
        fx.OnFrameTick(500f); // partway through the 2000ms pulse
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(skeleton));
        float midOpacity = skeleton.CurrentBoxStyle.Opacity;
        Assert.NotEqual(1f, midOpacity);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-pulse
        fx.OnFrameTick(16f);

        Assert.Equal(0.8f, skeleton.CurrentBoxStyle.Opacity);
        Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(skeleton), "a frozen Skeleton must stop ticking");

        // Further ticks (defensive — shouldn't be delivered once unregistered) must not move it.
        fx.OnFrameTick(500f);
        Assert.Equal(0.8f, skeleton.CurrentBoxStyle.Opacity);
    }

    [Fact]
    public void OnPaintContent_ReRegisters_AfterAnimationsAreReEnabled()
    {
        var skeleton = new Skeleton { IsVisualNode = true };
        var window = WireWindow();
        var ctx = new RecordingDrawingContext();
        using (var scope = new MotionSettingsScope(false))
        {
            skeleton.OwnerWindow = window;
            skeleton.ArrangeOverride(new Rectangle(0, 0, 100, 16)); // reduced motion: never registers
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(skeleton));

            skeleton.PaintContentForTest(ctx);
            Assert.False(window.FrameScheduler!.IsRegisteredContinuousForTest(skeleton)); // still reduced
        }

        // Animations back on (scope disposed) — the next paint pass (the WM_SETTINGCHANGE
        // handler's invalidate) must re-arm it.
        skeleton.PaintContentForTest(ctx);
        Assert.True(window.FrameScheduler!.IsRegisteredContinuousForTest(skeleton));
    }
}
