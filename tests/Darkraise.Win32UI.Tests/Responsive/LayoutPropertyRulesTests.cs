namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class LayoutPropertyRulesTests
{
    public LayoutPropertyRulesTests() => ThemeManager.Initialize();

    [Fact]
    public void GridColsCascade()
    {
        var grid = new Grid { IsVisualNode = true, Cols = Grid.GridCols.Cols1 };
        grid.AddResponsiveRule(ResponsiveProperty.GridCols, 768, Grid.GridCols.Cols2);
        grid.AddResponsiveRule(ResponsiveProperty.GridCols, 1280, Grid.GridCols.Cols4);

        grid.ApplyResponsive(500);
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);

        grid.ApplyResponsive(900);
        Assert.Equal(Grid.GridCols.Cols2, grid.Cols);

        grid.ApplyResponsive(1400);
        Assert.Equal(Grid.GridCols.Cols4, grid.Cols);

        grid.ApplyResponsive(500);
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);
    }

    [Fact]
    public void GridGapCascades()
    {
        var grid = new Grid { IsVisualNode = true, Gap = Grid.GridGap.Sm };
        grid.AddResponsiveRule(ResponsiveProperty.GridGap, 1024, Grid.GridGap.Xl);

        grid.ApplyResponsive(800);
        Assert.Equal(Grid.GridGap.Sm, grid.Gap);

        grid.ApplyResponsive(1100);
        Assert.Equal(Grid.GridGap.Xl, grid.Gap);
    }

    [Fact]
    public void LayoutManagerSwapFlipsOrientation()
    {
        var panel = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 8) };
        panel.AddResponsiveRule(ResponsiveProperty.LayoutManager, 1024, new StackLayout(Orientation.Horizontal, 8));

        panel.ApplyResponsive(800);
        Assert.Equal(Orientation.Vertical, ((StackLayout)panel.Layout!).Orientation);

        panel.ApplyResponsive(1100);
        Assert.Equal(Orientation.Horizontal, ((StackLayout)panel.Layout!).Orientation);

        panel.ApplyResponsive(800);
        Assert.Equal(Orientation.Vertical, ((StackLayout)panel.Layout!).Orientation);
    }

    [Fact]
    public void GridResponsiveNoOpIsGone()
    {
        Assert.Null(typeof(Grid).GetProperty("Responsive"));
        Assert.Null(typeof(GridBuilder).GetMethod("Responsive"));
    }

    [Fact]
    public void ColsAtBuilderDeclaresRule()
    {
        var grid = View.Grid().Cols(Grid.GridCols.Cols1).ColsAt(Breakpoint.Md, Grid.GridCols.Cols3).Build();
        grid.IsVisualNode = true;

        grid.ApplyResponsive(500);
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);

        grid.ApplyResponsive(900);
        Assert.Equal(Grid.GridCols.Cols3, grid.Cols);
    }

    [Fact]
    public void LayoutAtBuilderDeclaresRule()
    {
        var panel = View.Panel().LayoutAt(Breakpoint.Lg, new StackLayout(Orientation.Horizontal, 4)).Build();
        panel.Layout = new StackLayout(Orientation.Vertical, 4);
        panel.IsVisualNode = true;

        panel.ApplyResponsive(1100);

        Assert.Equal(Orientation.Horizontal, ((StackLayout)panel.Layout!).Orientation);
    }

    /// <summary>End to end: a Grid inside a wide panel really renders more columns.</summary>
    [Fact]
    public void GridColumnsChangeUnderARealLayoutPass()
    {
        var host = new Panel { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical) };
        var grid = View.Grid().Cols(Grid.GridCols.Cols1).ColsAt(Breakpoint.Md, Grid.GridCols.Cols4).Build();
        for (int i = 0; i < 4; i++)
            grid.Add(new Panel { IsVisualNode = true, Height = 20 });
        host.Add(grid);

        host.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        Assert.Equal(Grid.GridCols.Cols1, grid.Cols);

        host.ArrangeOverride(new Rectangle(0, 0, 1000, 300));
        Assert.Equal(Grid.GridCols.Cols4, grid.Cols);
    }
}
