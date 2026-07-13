namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.3 (M-27): the <see cref="Transition"/> wrapper's <see cref="Transition.Duration"/> (a plain
/// literal default, not a §7 token) snaps through its existing zero-duration path
/// (<c>OnFrameTick</c> already special-cases <c>Duration.TotalMilliseconds &lt;= 0</c>) once the read
/// is clamped through <see cref="Darkraise.Win32UI.Theming.MotionSettings"/>.
/// </summary>
[Collection("ThemeManager")]
public class TransitionMotionTests
{
    public TransitionMotionTests() => ThemeManager.Initialize();

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    private static Transition WiredTransition()
    {
        var t = new Transition
        {
            IsVisualNode = true,
            Child = new Label { Text = "x" },
            Show = false,
        };
        t.OwnerWindow = WireWindow();
        t.ArrangeOverride(new Rectangle(0, 0, 100, 20));
        return t;
    }

    [Fact]
    public void FrameTick_EntersOverOneTick_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var t = WiredTransition();

        t.Show = true;
        var fx = (IFrameTickable)t;
        fx.OnFrameTick(1f);

        Assert.Equal(1f, ((IVisualEffect)t).EffectOpacity);
    }

    [Fact]
    public void FrameTick_OpeningMidFlight_SettlesOneTickAfterAnimationsAreDisabled()
    {
        var t = WiredTransition();
        t.Show = true;
        var fx = (IFrameTickable)t;
        fx.OnFrameTick((float)t.Duration.TotalMilliseconds / 2f); // partway through the default 300ms enter
        Assert.True(((IVisualEffect)t).EffectOpacity < 0.999f);

        using var scope = new MotionSettingsScope(false); // OS animations turned off mid-flight
        fx.OnFrameTick(1f);
        Assert.Equal(1f, ((IVisualEffect)t).EffectOpacity);
    }
}
