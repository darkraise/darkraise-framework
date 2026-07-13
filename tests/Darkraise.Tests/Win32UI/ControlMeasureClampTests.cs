namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

public class ControlMeasureClampTests
{
    /// <summary>Reports a fixed desired size regardless of the available budget.</summary>
    private sealed class SizedControl(int width, int height) : Control
    {
        public override Size MeasureOverride(Size available) => new(width, height);
    }

    /// <summary>No MeasureOverride of its own — exercises the base Control default (explicit Width/Height, else 0).</summary>
    private sealed class PlainControl : Control { }

    [Fact]
    public void ZeroMinMax_MeasureMatchesMeasureOverride()
    {
        var c = new SizedControl(123, 456);

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(new Size(123, 456), result);
    }

    [Fact]
    public void MaxWidth_CapsHugWidth()
    {
        var c = new SizedControl(200, 50) { MaxWidth = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(100, result.Width);
        Assert.Equal(50, result.Height); // other axis untouched
    }

    [Fact]
    public void MaxHeight_CapsHugHeight()
    {
        var c = new SizedControl(50, 200) { MaxHeight = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(50, result.Width);
        Assert.Equal(100, result.Height);
    }

    [Fact]
    public void MinWidth_RaisesHugWidth()
    {
        var c = new SizedControl(50, 50) { MinWidth = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(100, result.Width);
    }

    [Fact]
    public void MinHeight_RaisesHugHeight()
    {
        var c = new SizedControl(50, 50) { MinHeight = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(100, result.Height);
    }

    [Fact]
    public void MinWidth_BelowHug_IsInert()
    {
        var c = new SizedControl(150, 50) { MinWidth = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(150, result.Width);
    }

    [Fact]
    public void MaxWidth_AboveHug_IsInert()
    {
        var c = new SizedControl(80, 50) { MaxWidth = 100 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(80, result.Width);
    }

    // Min-wins ordering (§13.1/§13.7): max is applied first, then min — so an inverted
    // range (min above max) always resolves to min, never the hug value in between.
    [Fact]
    public void MinAboveMax_MinWins()
    {
        var c = new SizedControl(250, 250) { MinWidth = 300, MaxWidth = 200 };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(300, result.Width);
    }

    [Fact]
    public void ExplicitWidth_ClampedDownByMax()
    {
        var c = new PlainControl
        {
            Width = 500,
            Height = 40,
            MaxWidth = 100,
        };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(100, result.Width);
    }

    [Fact]
    public void ExplicitWidth_ClampedUpByMin()
    {
        var c = new PlainControl
        {
            Width = 50,
            Height = 40,
            MinWidth = 100,
        };

        var result = c.Measure(new Size(1000, 1000));

        Assert.Equal(100, result.Width);
    }

    [Fact]
    public void MinWidthSetter_SameValue_IsNoOp()
    {
        var c = new SizedControl(50, 50) { MinWidth = 100 };

        c.MinWidth = 100; // no-op path (guarded setter) — must not throw or change state

        Assert.Equal(100, c.MinWidth);
    }

    [Fact]
    public void DefaultMinMax_AreZero()
    {
        var c = new SizedControl(10, 10);

        Assert.Equal(0, c.MinWidth);
        Assert.Equal(0, c.MaxWidth);
        Assert.Equal(0, c.MinHeight);
        Assert.Equal(0, c.MaxHeight);
    }
}
