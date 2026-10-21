namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class EffectWrapperPaddingTests
{
    public EffectWrapperPaddingTests() => ThemeManager.Initialize();

    private static readonly Padding Edges = new(3, 5, 7, 11);

    private static ContainerControl Wrap(string kind, Control child) =>
        kind switch
        {
            "Animate" => new Animate { Child = child, Padding = Edges },
            "Transition" => new Transition { Child = child, Padding = Edges },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_MeasuresItsChildPlusItsPadding(string kind)
    {
        var child = new LayoutProbe(20, 30);
        var wrapper = Wrap(kind, child);

        Assert.Equal(new Size(30, 46), wrapper.Measure(new Size(300, 300)));
        Assert.Equal(new Size(290, 284), child.LastAvailable);
    }

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_PlacesItsChildInsideItsPadding(string kind)
    {
        var child = new LayoutProbe(20, 30);
        var wrapper = Wrap(kind, child);
        wrapper.IsVisualNode = true;

        wrapper.ArrangeOverride(new Rectangle(0, 0, 30, 46));

        Assert.Equal(new Rectangle(3, 5, 20, 30), child.ArrangedBounds);
    }

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_MeasuresItsChildsMarginAndItsOwnBorder(string kind)
    {
        var child = new LayoutProbe(20, 30) { Margin = new Margin(1, 2, 4, 8) };
        var wrapper = Wrap(kind, child);
        wrapper.BorderThickness = new BorderThickness(2, 3, 0, 0);

        Assert.Equal(new Size(20 + 5 + 10 + 2, 30 + 10 + 16 + 3), wrapper.Measure(new Size(300, 300)));
        Assert.Equal(new Size(300 - 10 - 2 - 5, 300 - 16 - 3 - 10), child.LastAvailable);
    }

    [Theory]
    [InlineData("Animate")]
    [InlineData("Transition")]
    public void TheWrapper_PlacesItsChildInsideItsBorderPaddingAndTheChildsMargin(string kind)
    {
        var child = new LayoutProbe(20, 30) { Margin = new Margin(1, 2, 4, 8) };
        var wrapper = Wrap(kind, child);
        wrapper.BorderThickness = new BorderThickness(2, 3, 0, 0);
        wrapper.IsVisualNode = true;

        wrapper.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        Assert.Equal(new Rectangle(2 + 3 + 1, 3 + 5 + 2, 20, 30), child.ArrangedBounds);
    }
}
