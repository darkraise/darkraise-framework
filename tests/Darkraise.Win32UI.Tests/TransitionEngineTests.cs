using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class TransitionEngineTests
{
    [Fact]
    public void Start_SetsCurrentToFrom()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0), Opacity = 1f };
        var to = new BoxStyle { Background = new Color(255, 255, 255), Opacity = 0.5f };
        engine.Start(from, to, 150f);

        Assert.Equal(from.Background, engine.Current.Background);
        Assert.True(engine.IsAnimating);
    }

    [Fact]
    public void Tick_FullDuration_ReachesTarget()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0), Opacity = 1f };
        var to = new BoxStyle { Background = new Color(200, 100, 50), Opacity = 0.5f };
        engine.Start(from, to, 100f);

        engine.Tick(100f);

        Assert.Equal(to.Background, engine.Current.Background);
        Assert.Equal(0.5f, engine.Current.Opacity, 0.01f);
        Assert.False(engine.IsAnimating);
    }

    [Fact]
    public void Tick_Partial_InterpolatesColor()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0) };
        var to = new BoxStyle { Background = new Color(200, 200, 200) };
        engine.Start(from, to, 100f);

        engine.Tick(50f); // half-way (but eased, not linear)

        // The entrance bezier front-loads progress, so the color should already be well past
        // the linear midpoint without having reached the target.
        var bg = engine.Current.Background!.Value;
        Assert.True(bg.R > 100, $"Expected R > 100, got {bg.R}");
        Assert.True(bg.R < 200, $"Expected R < 200, got {bg.R}");
    }

    [Fact]
    public void Tick_OvershootDuration_Clamps()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0) };
        var to = new BoxStyle { Background = new Color(100, 100, 100) };
        engine.Start(from, to, 50f);

        engine.Tick(200f);

        Assert.Equal(to.Background, engine.Current.Background);
        Assert.False(engine.IsAnimating);
    }

    [Fact]
    public void NullBackground_InterpolatesFromTransparent()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = null };
        var to = new BoxStyle { Background = new Color(200, 100, 50) };
        engine.Start(from, to, 100f);

        engine.Tick(100f);

        Assert.Equal(to.Background, engine.Current.Background);
    }

    [Fact]
    public void Radius_IsInstant_NotInterpolated()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Radius = new CornerRadius(4f) };
        var to = new BoxStyle { Radius = new CornerRadius(12f) };
        engine.Start(from, to, 100f);

        engine.Tick(1f); // tiny tick

        // Radius should be the target immediately
        Assert.Equal(12f, engine.Current.Radius.Uniform);
    }

    [Fact]
    public void BackgroundGradient_IsInstant_NotInterpolated()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { BackgroundGradient = LinearGradient.Vertical(new Color(0, 0, 0), new Color(10, 10, 10)) };
        var to = new BoxStyle
        {
            BackgroundGradient = LinearGradient.Vertical(new Color(200, 200, 200), new Color(255, 255, 255)),
        };
        engine.Start(from, to, 100f);

        engine.Tick(1f); // tiny tick

        // The gradient should be the target immediately — a step-change like Radius/Shadows.
        Assert.Equal(to.BackgroundGradient, engine.Current.BackgroundGradient);
    }

    [Fact]
    public void Opacity_InterpolatesOverTime()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Opacity = 0f };
        var to = new BoxStyle { Opacity = 1f };
        engine.Start(from, to, 100f);

        engine.Tick(50f);

        // The entrance bezier front-loads progress, so opacity should already exceed the linear midpoint.
        Assert.True(engine.Current.Opacity > 0.5f, $"Expected Opacity > 0.5, got {engine.Current.Opacity}");
        Assert.True(engine.Current.Opacity < 1f, $"Expected Opacity < 1, got {engine.Current.Opacity}");
    }

    [Fact]
    public void Transition_FromTransparent_FadesAlphaOnly_NoDarkFlash()
    {
        var engine = new TransitionEngine();
        var to = new BoxStyle { Background = new Color(200, 200, 200, 255) };
        engine.Start(new BoxStyle { Background = Color.Transparent }, to, 100f);

        var mid = engine.Tick(50f);

        // The fade must be a pure alpha ramp of the TARGET color — lerping from
        // transparent BLACK blends a dark tint over the surface midway (the
        // sidebar hover "dark flick").
        Assert.Equal(200, mid.Background!.Value.R);
        Assert.Equal(200, mid.Background.Value.G);
        Assert.Equal(200, mid.Background.Value.B);
        Assert.InRange(mid.Background.Value.A, 1, 254);
    }

    [Fact]
    public void Transition_ToTransparent_FadesAlphaOnly()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(200, 200, 200, 255) };
        engine.Start(from, new BoxStyle { Background = Color.Transparent }, 100f);

        var mid = engine.Tick(50f);

        Assert.Equal(200, mid.Background!.Value.R);
        Assert.Equal(200, mid.Background.Value.G);
        Assert.Equal(200, mid.Background.Value.B);
        Assert.InRange(mid.Background.Value.A, 1, 254);
    }

    [Fact]
    public void Transition_NullBackground_AdoptsTargetRgbWhileFading()
    {
        var engine = new TransitionEngine();
        var to = new BoxStyle { Background = new Color(50, 120, 70, 255) };
        engine.Start(new BoxStyle { Background = null }, to, 100f);

        var mid = engine.Tick(50f);

        Assert.Equal(50, mid.Background!.Value.R);
        Assert.Equal(120, mid.Background.Value.G);
        Assert.Equal(70, mid.Background.Value.B);
    }

    [Fact]
    public void ZeroDuration_SnapsToTarget()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0) };
        var to = new BoxStyle { Background = new Color(255, 255, 255) };
        engine.Start(from, to, 0f);

        engine.Tick(0f);

        Assert.Equal(to.Background, engine.Current.Background);
        Assert.False(engine.IsAnimating);
    }

    // ── Reduced motion (Task 5.3, M-27): Start's durationMs default clamps through MotionSettings so
    // a future caller that omits the duration argument also honors the OS setting, not just callers
    // that explicitly resolve it from a §7 token. ──

    [Fact]
    public void Start_UsesDefaultDuration_WhenAnimationsAreEnabled()
    {
        using var scope = new MotionSettingsScope(true);
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0) };
        var to = new BoxStyle { Background = new Color(255, 255, 255) };
        engine.Start(from, to); // default durationMs = 150f

        engine.Tick(149f);
        Assert.True(engine.IsAnimating);
    }

    [Fact]
    public void Start_DefaultDuration_SnapsInOneTick_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var engine = new TransitionEngine();
        var from = new BoxStyle { Background = new Color(0, 0, 0) };
        var to = new BoxStyle { Background = new Color(255, 255, 255) };
        engine.Start(from, to); // default durationMs = 150f, clamped to 0 by the seam

        engine.Tick(1f);

        Assert.Equal(to.Background, engine.Current.Background);
        Assert.False(engine.IsAnimating);
    }

    [Fact]
    public void Tick_CarriesClipContent_SoAnAnimatingControlKeepsItsContentClip()
    {
        // CurrentBoxStyle reads Transition.Current while animating, so a flag the interpolation
        // forgets to copy silently drops the clip for the whole hover/press transition.
        var engine = new TransitionEngine();
        engine.Start(new BoxStyle { ClipContent = true }, new BoxStyle { ClipContent = true }, 100f);

        engine.Tick(50f);

        Assert.True(engine.Current.ClipContent);
    }
}
