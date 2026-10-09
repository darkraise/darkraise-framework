namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class SpinnerTests
{
    public SpinnerTests() => ThemeManager.Initialize();

    private static List<RecordingDrawingContext.RecordedRect> Paint(Spinner s, int box = 24)
    {
        var ctx = new RecordingDrawingContext();
        s.PaintContentForTest(ctx, new Rectangle(0, 0, box, box));
        return ctx.Rects;
    }

    [Fact]
    public void Paint_DrawsFaintTrackAndForegroundArc()
    {
        var s = new Spinner { Size = Spinner.SpinnerSize.Lg, Variant = Spinner.SpinnerVariant.Primary };
        var strokes = Paint(s).Where(r => r.Op == "StrokePath").ToList();
        Assert.Equal(2, strokes.Count); // faint track + foreground arc

        var primary = ThemeManager.Current.Primary.Base;
        Assert.Contains(strokes, r => r.Color.Equals(primary)); // foreground arc, full colour
        Assert.Contains(strokes, r => r.Color.A < 255 && r.Color.R == primary.R); // track, same hue but faint
    }

    [Fact]
    public void IsFrameTickable_AndSpinAdvances()
    {
        var s = new Spinner();
        Assert.IsAssignableFrom<IFrameTickable>(s);
        Assert.Equal(0f, s.SpinDegreesForTest, 2);
        ((IFrameTickable)s).OnFrameTick(250f); // a quarter of the 1s revolution → 90°
        Assert.Equal(90f, s.SpinDegreesForTest, 1);
    }

    [Fact]
    public void Spin_WrapsAtOneRevolution()
    {
        var s = new Spinner();
        ((IFrameTickable)s).OnFrameTick(1500f); // 1.5 revolutions → wraps to 0.5 → 180°
        Assert.Equal(180f, s.SpinDegreesForTest, 1);
    }

    [Fact]
    public void MeasureOverride_UsesSizePreset()
    {
        var sz = new Spinner { Size = Spinner.SpinnerSize.Lg }.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(24, sz.Width); // Lg preset
        Assert.Equal(24, sz.Height);
    }
}
