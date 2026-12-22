namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Button.LabelFontWeight"/>: null keeps the bold label, a regular weight paints and measures regular.
/// </summary>
[Collection("ThemeManager")]
public sealed class ButtonLabelWeightTests : IDisposable
{
    public ButtonLabelWeightTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    // Wider than the 2 x Cell minimum at either weight, so the clamp cannot hide the difference.
    private const string Label = "Measure history readers";

    private static Size Measure(Button button) => button.Measure(new Size(int.MaxValue, int.MaxValue));

    private static RecordingDrawingContext Render(Button button)
    {
        button.IsVisualNode = true;
        var size = Measure(button);
        button.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(button, ctx, button.Width, button.Height);
        return ctx;
    }

    [Fact]
    public void Default_IsNull_AndPaintsBold()
    {
        var button = new Button { Text = Label };

        Assert.Null(button.LabelFontWeight);
        Assert.Equal(1, Render(button).Texts.Single().FontStyle);
    }

    [Fact]
    public void RegularWeight_PaintsTheRegularFace()
    {
        var button = new Button { Text = Label, LabelFontWeight = ThemeManager.Current.FontWeightNormal };

        Assert.Equal(0, Render(button).Texts.Single().FontStyle);
    }

    [Fact]
    public void RegularWeight_MeasuresNarrowerThanBold_Inline()
    {
        var bold = Measure(new Button { Text = Label });
        var regular = Measure(new Button { Text = Label, LabelFontWeight = ThemeManager.Current.FontWeightNormal });

        Assert.True(regular.Width < bold.Width, $"regular {regular.Width}, bold {bold.Width}");
    }

    [Fact]
    public void RegularWeight_MeasuresNarrowerThanBold_IconAbove()
    {
        Button Stacked(int? weight) =>
            new()
            {
                Text = Label,
                Icon = IconKind.Archive,
                IconPosition = Button.IconPlacement.Above,
                LabelFontWeight = weight,
            };

        var bold = Measure(Stacked(null));
        var regular = Measure(Stacked(ThemeManager.Current.FontWeightNormal));

        Assert.True(regular.Width < bold.Width, $"regular {regular.Width}, bold {bold.Width}");
    }

    [Fact]
    public void ChangingTheWeight_RemeasuresTheLabelAtTheNextPaint()
    {
        var button = new Button { Text = Label };
        Render(button);

        button.LabelFontWeight = ThemeManager.Current.FontWeightNormal;
        var ctx = Render(button);

        Assert.Contains(Label, ctx.MeasuredTexts);
        Assert.Equal(0, ctx.Texts.Single().FontStyle);
    }
}
