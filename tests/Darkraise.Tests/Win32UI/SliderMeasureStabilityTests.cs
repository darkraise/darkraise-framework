using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// MeasureOverride must not read back the size a previous arrange wrote into Width/Height and add
/// its reserve on top: that compounds one reserve per layout pass, which is what made the Slider
/// demo page grow taller on every theme switch.
/// </summary>
[Collection("ThemeManager")]
public class SliderMeasureStabilityTests
{
    public SliderMeasureStabilityTests() => ThemeManager.Initialize();

    /// <summary>Measure, arrange at the measured size, and measure again — the layout round-trip a
    /// theme switch performs.</summary>
    private static Size MeasureArrangeMeasure(Control control, Size available)
    {
        var first = control.Measure(available);
        control.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));
        return control.Measure(available);
    }

    [Fact]
    public void Horizontal_WithTicks_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Horizontal_WithValueTooltip_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            ShowValueTooltip = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Vertical_WithTicks_WidthIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Orientation = Orientation.Vertical,
            Height = 200,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Width, MeasureArrangeMeasure(slider, available).Width);
    }

    /// <summary>An explicit size on the reserve-receiving cross axis must not re-read the previous
    /// pass's already-reserved arranged value: that compounds the reserve exactly like the unset case
    /// the tests above cover, just gated behind HasExplicit* instead of the > 0 check.</summary>
    [Fact]
    public void Horizontal_WithTicksAndExplicitHeight_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            Height = 48,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Horizontal_WithValueTooltipAndExplicitHeight_HeightIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Width = 320,
            Height = 48,
            ShowValueTooltip = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Height, MeasureArrangeMeasure(slider, available).Height);
    }

    [Fact]
    public void Vertical_WithTicksAndExplicitWidth_WidthIsStableAcrossRepeatedLayoutPasses()
    {
        var slider = new Slider
        {
            Min = 0,
            Max = 100,
            Value = 40,
            Orientation = Orientation.Vertical,
            Height = 200,
            Width = 40,
            ShowTicks = true,
        };
        var available = new Size(400, 400);

        var first = slider.Measure(available);
        slider.ArrangeOverride(new Rectangle(0, 0, first.Width, first.Height));

        for (int pass = 0; pass < 5; pass++)
            Assert.Equal(first.Width, MeasureArrangeMeasure(slider, available).Width);
    }

    [Fact]
    public void ExplicitHeight_IsStillHonouredAndStillGetsItsReserve()
    {
        var withReserve = new Slider
        {
            Min = 0,
            Max = 100,
            Width = 320,
            Height = 48,
            ShowTicks = true,
        };
        var withoutReserve = new Slider
        {
            Min = 0,
            Max = 100,
            Width = 320,
            Height = 48,
        };

        var a = withReserve.Measure(new Size(400, 400));
        var b = withoutReserve.Measure(new Size(400, 400));

        Assert.True(a.Height > b.Height); // the reserve is added on top of the explicit height
        Assert.Equal(48, b.Height);
    }
}
