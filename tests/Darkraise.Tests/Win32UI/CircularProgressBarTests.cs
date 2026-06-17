namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class CircularProgressBarTests
{
    public CircularProgressBarTests() => ThemeManager.Initialize();

    [Fact]
    public void Value_ClampsToRange()
    {
        var c = new CircularProgressBar { Min = 0, Max = 100 };
        c.Value = 150;
        Assert.Equal(100, c.Value);
        c.Value = -20;
        Assert.Equal(0, c.Value);
    }

    [Fact]
    public void Measure_UsesSizePresetDiameter_WhenNoExplicitSize()
    {
        var md = new CircularProgressBar { Size = CircularProgressBar.CircularProgressSize.Md };
        Assert.Equal(48, md.MeasureOverride(new Size(1000, 1000)).Width);

        var lg = new CircularProgressBar { Size = CircularProgressBar.CircularProgressSize.Lg };
        Assert.Equal(64, lg.MeasureOverride(new Size(1000, 1000)).Height);
    }

    [Fact]
    public void Measure_HonorsExplicitSize()
    {
        var c = new CircularProgressBar { Width = 120, Height = 120 };
        var s = c.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(120, s.Width);
        Assert.Equal(120, s.Height);
    }
}
