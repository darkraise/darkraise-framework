namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>Covers <c>View.Dock</c> with child-position pairs and <c>ViewBuilder.Padding(Padding)</c>.</summary>
[Collection("ThemeManager")]
public class ViewDockPairsBuilderTests
{
    public ViewDockPairsBuilderTests() => ThemeManager.Initialize();

    private static Control[] Labels(int count) =>
        [.. Enumerable.Range(0, count).Select(i => (Control)View.Label($"c{i}").Build())];

    private static readonly DockPosition[] Positions =
    [
        DockPosition.Top,
        DockPosition.Left,
        DockPosition.Left,
        DockPosition.Fill,
        DockPosition.Fill,
        DockPosition.Bottom,
        DockPosition.Right,
    ];

    private static (Control Child, DockPosition Position)[] Pairs(Control[] children) =>
        [.. children.Select((child, i) => (child, Positions[i]))];

    [Fact]
    public void Dock_WithPairs_ReturnsPanelWithDockLayout()
    {
        var a = View.Label("a").Build();

        var panel = View.Dock((a, DockPosition.Fill)).Build();

        Assert.IsType<Panel>(panel);
        Assert.IsType<DockLayout>(panel.Layout);
    }

    [Fact]
    public void Dock_WithPairs_AddsChildrenInGivenOrder()
    {
        var children = Labels(Positions.Length);

        var panel = View.Dock(Pairs(children)).Build();

        Assert.Equal(children, panel.Children);
        Assert.All(children, child => Assert.Same(panel, child.Parent));
    }

    [Fact]
    public void Dock_WithPairs_DocksEachChildAtItsPosition()
    {
        var children = Labels(Positions.Length);

        var layout = (DockLayout)View.Dock(Pairs(children)).Build().Layout!;

        Assert.Equal(Positions, children.Select(layout.GetDockPosition));
    }

    [Fact]
    public void Dock_WithPairs_MatchesTheHandWrittenDockBlock()
    {
        var built = Labels(Positions.Length);
        var handWritten = Labels(Positions.Length);
        var expectedLayout = new DockLayout();
        var expected = new Panel { Layout = expectedLayout };
        foreach (var child in handWritten)
            expected.Add(child);
        for (var i = 0; i < handWritten.Length; i++)
            expectedLayout.SetDockPosition(handWritten[i], Positions[i]);

        var actual = View.Dock(Pairs(built)).Build();
        var actualLayout = (DockLayout)actual.Layout!;

        Assert.Equal(expected.Children.Count, actual.Children.Count);
        Assert.Equal(expectedLayout.DefaultPosition, actualLayout.DefaultPosition);
        Assert.Equal(expectedLayout.LastChildFill, actualLayout.LastChildFill);
        Assert.Equal(handWritten.Select(expectedLayout.GetDockPosition), built.Select(actualLayout.GetDockPosition));
        Assert.Equal(expected.Padding, actual.Padding);
        Assert.Equal(expected.Margin, actual.Margin);
    }

    [Fact]
    public void Padding_WithPadding_SetsThePadding()
    {
        var panel = View.Panel().Padding(new Padding(1, 2, 3, 4)).Build();

        Assert.Equal(new Padding(1, 2, 3, 4), panel.Padding);
    }

    [Fact]
    public void Padding_WithPaddingFromZero_SetsOnlyTheGivenSide()
    {
        var label = View.Label("x").Padding(Padding.Zero with { Left = 6 }).Build();

        Assert.Equal(new Padding(6, 0, 0, 0), label.Padding);
    }
}
