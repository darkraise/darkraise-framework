namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The indicator's 1px border lies on whole pixels whatever the row's height. Centred half a pixel off, its top and
/// bottom edges smeared over two rows at half strength: 1.8:1 where ControlBorderContrast.High promises 3:1.
/// </summary>
[Collection("ThemeManager")]
public class CheckBoxRadioPixelGridTests
{
    public CheckBoxRadioPixelGridTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Control control, int height)
    {
        control.IsFocusVisible = true;
        control.IsVisualNode = true;
        control.ArrangeOverride(new Rectangle(0, 0, 160, height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(control, ctx, 160, height);
        return ctx;
    }

    [Theory]
    [InlineData(26)]
    [InlineData(27)]
    public void CheckBox_BoxAndRing_LieOnWholePixels(int height)
    {
        var cb = new CheckBox { Text = "Include untracked files" };
        var rects = Render(cb, height).Rects;

        var box = Assert.Single(rects, r => r.Op == "FillRoundedRectWithBorder");
        Assert.Equal((height - cb.IndicatorSize) / 2, box.Y);
        Assert.Equal(box.Y, Assert.Single(rects, r => r.Color.Equals(ThemeManager.Current.BorderFocus)).Y);
    }

    [Theory]
    [InlineData(26)]
    [InlineData(27)]
    public void RadioButton_CircleAndRing_LieOnWholePixels(int height)
    {
        var radio = new RadioButton { Text = "Absolute" };
        var rects = Render(radio, height).Rects;

        int top = (height - radio.IndicatorSize) / 2;
        Assert.Equal(top, Assert.Single(rects, r => r.Op == "FillEllipse" && r.W == radio.IndicatorSize).Y);
        Assert.Equal(top + 0.5f, Assert.Single(rects, r => r.Color.Equals(ThemeManager.Current.BorderFocus)).Y);
    }
}
