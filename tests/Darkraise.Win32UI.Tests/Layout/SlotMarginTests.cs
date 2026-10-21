namespace Darkraise.Win32UI.Tests.Layout;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>A child that fills a slot it did not choose (a container with no layout, a border, a uniform grid cell) sits inside its margin.</summary>
[Collection("ThemeManager")]
public class SlotMarginTests
{
    public SlotMarginTests() => ThemeManager.Initialize();

    private static readonly Margin Edges = new(4, 6, 8, 10);

    [Fact]
    public void AContainerWithoutALayout_DeflatesItsChildByTheMargin()
    {
        var child = new LayoutProbe(30, 20) { Margin = Edges };
        var host = new ContainerControl { IsVisualNode = true };
        host.Add(child);

        host.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(4, 6, 188, 84), child.ArrangedBounds);
    }

    [Fact]
    public void APanelWithoutALayout_DeflatesItsChildInsideItsPadding()
    {
        var child = new LayoutProbe(30, 20) { Margin = Edges };
        var panel = new Panel { IsVisualNode = true, Padding = new Padding(5) };
        panel.Add(child);

        panel.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(9, 11, 178, 74), child.ArrangedBounds);
    }

    [Fact]
    public void AnExplicitlySizedChild_KeepsItsWidth_AtTheDeflatedCorner()
    {
        var child = new LayoutProbe(30, 20) { Width = 50, Margin = Edges };
        var host = new ContainerControl { IsVisualNode = true };
        host.Add(child);

        host.ArrangeOverride(new Rectangle(0, 0, 200, 100));

        Assert.Equal(new Rectangle(4, 6, 50, 84), child.ArrangedBounds);
    }

    [Fact]
    public void ABorder_ArrangesTheMarginItMeasured()
    {
        var child = new LayoutProbe(20, 20) { Margin = new Margin(5) };
        var border = new Border { Child = child, IsVisualNode = true };

        var size = border.Measure(new Size(400, 400));
        border.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));

        Assert.Equal(new Rectangle(6, 6, 20, 20), child.ArrangedBounds);
    }

    [Fact]
    public void AUniformGridCell_DeflatesItsChildByTheMargin()
    {
        var grid = new UniformGridLayout { Rows = 1, Columns = 2 };
        var margined = new LayoutProbe(10, 10) { Margin = new Margin(3, 4, 5, 6) };
        var plain = new LayoutProbe(10, 10);

        grid.Arrange([margined, plain], new Rectangle(0, 0, 200, 100), Padding.Zero);

        Assert.Equal(new Rectangle(3, 4, 92, 90), margined.ArrangedBounds);
        Assert.Equal(new Rectangle(100, 0, 100, 100), plain.ArrangedBounds);
    }
}
