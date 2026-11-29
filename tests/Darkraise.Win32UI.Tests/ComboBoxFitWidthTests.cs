using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Spec D12 and A10: the helper's width paints the longest item whole; the default measure is unchanged.
[Collection("ThemeManager")]
public sealed class ComboBoxFitWidthTests
{
    public ComboBoxFitWidthTests() => ThemeManager.Initialize();

    static readonly string[] Items = ["window", "local", "twenty-characters-xx"];

    [Fact]
    public void AtItsFitWidth_TheClosedBoxPaintsTheLongestItemInASlotAsWideAsTheText()
    {
        var width = ComboBox.FitWidth(Items);
        var box = new ComboBox { Width = width };
        box.Items.AddRange(Items);
        box.SelectedIndex = 2;
        var height = box.Measure(new Size(1000, 100)).Height;
        box.ArrangeOverride(new Rectangle(0, 0, width, height));
        var context = new RecordingDrawingContext();

        box.OnPaintContent(context, new Rectangle(1, 1, width - 2, height - 2));

        var text = Assert.Single(context.Texts, t => t.Text == "twenty-characters-xx");
        var measured = ThemeRenderer.MeasureText(text.Text, ThemeManager.Current.FontSizeMd).Width;
        Assert.True(text.W >= measured, $"text slot {text.W} px, text {measured} px");
    }

    [Fact]
    public void OneDipNarrower_TheSlotNoLongerHoldsTheText()
    {
        var width = ComboBox.FitWidth(Items) - 1; // the slot becomes ceil(text) - 1, always below the text's width
        var box = new ComboBox { Width = width };
        box.Items.AddRange(Items);
        box.SelectedIndex = 2;
        var height = box.Measure(new Size(1000, 100)).Height;
        box.ArrangeOverride(new Rectangle(0, 0, width, height));
        var context = new RecordingDrawingContext();

        box.OnPaintContent(context, new Rectangle(1, 1, width - 2, height - 2));

        var text = Assert.Single(context.Texts, t => t.Text.StartsWith("twenty", StringComparison.Ordinal));
        Assert.True(text.W < ThemeRenderer.MeasureText("twenty-characters-xx", ThemeManager.Current.FontSizeMd).Width);
    }

    [Fact]
    public void AnAutoWidthBox_StillMeasuresAtMost200()
    {
        var box = new ComboBox();
        box.Items.AddRange([new string('x', 80)]);

        Assert.Equal(200, box.Measure(new Size(1000, 100)).Width);
    }
}
