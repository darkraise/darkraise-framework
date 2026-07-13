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
}
