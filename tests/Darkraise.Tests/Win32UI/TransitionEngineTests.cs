using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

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

        // With cubic ease-out at t=0.5: 1-(1-0.5)^3 = 0.875
        // So color should be around 0 + (200 * 0.875) = 175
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
    public void Opacity_InterpolatesOverTime()
    {
        var engine = new TransitionEngine();
        var from = new BoxStyle { Opacity = 0f };
        var to = new BoxStyle { Opacity = 1f };
        engine.Start(from, to, 100f);

        engine.Tick(50f);

        // Eased value at t=0.5 should be 0.875
        Assert.True(engine.Current.Opacity > 0.5f, $"Expected Opacity > 0.5, got {engine.Current.Opacity}");
        Assert.True(engine.Current.Opacity < 1f, $"Expected Opacity < 1, got {engine.Current.Opacity}");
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
}
