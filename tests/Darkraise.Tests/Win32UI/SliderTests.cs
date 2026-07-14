namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 6.6 (§13.1): Slider is a genuinely fill-type control (no content semantics to hug), so an
/// unbounded measure must guard down to a finite fallback rather than echo the constraint back.
/// </summary>
[Collection("ThemeManager")]
public class SliderTests
{
    public SliderTests() => ThemeManager.Initialize();

    [Fact]
    public void Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var slider = new Slider();
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(200, size.Width); // Slider.DefaultWidth
    }

    [Fact]
    public void Bounded_ReportsAvailableWidth()
    {
        var slider = new Slider();
        Assert.Equal(300, slider.MeasureOverride(new Size(300, 40)).Width);
    }

    [Fact]
    public void Horizontal_BelowMinimum_ClampsUpTo120()
    {
        var slider = new Slider();
        Assert.Equal(120, slider.MeasureOverride(new Size(50, 40)).Width);
    }

    // ── Phase 7.10 D1: vertical orientation measure (Cell cross × 200 default, 96 minimum) ──

    [Fact]
    public void Vertical_Unbounded_FallsBackToFiniteDefaultLength()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        var size = slider.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(200, size.Height);
        Assert.Equal(ThemeManager.Current.Cell, size.Width);
    }

    [Fact]
    public void Vertical_Bounded_ReportsAvailableHeight()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(300, slider.MeasureOverride(new Size(40, 300)).Height);
    }

    [Fact]
    public void Vertical_BelowMinimum_ClampsUpTo96()
    {
        var slider = new Slider { Orientation = Orientation.Vertical };
        Assert.Equal(96, slider.MeasureOverride(new Size(40, 50)).Height);
    }

    [Fact]
    public void Vertical_ExplicitHeight_IsHonored()
    {
        var slider = new Slider { Orientation = Orientation.Vertical, Height = 250 };
        Assert.Equal(250, slider.MeasureOverride(new Size(40, 40)).Height);
    }
}
