namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-151: a menu's rows are located through a prefix sum of their heights, so a 2,000-item menu finds the row at a
/// point, or the top of a row, without walking every row above it.
/// </summary>
[Collection("ThemeManager")]
public class MenuRowLayoutTests
{
    public MenuRowLayoutTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    // Rows 30 tall and a separator 9 tall: tops 0, 30, 39, 69, and 99 below the last row.
    private static MenuRowLayout Mixed() =>
        new([Leaf("A"), MenuItem.Separator(), Leaf("B"), Leaf("C")], itemHeight: 30, separatorHeight: 9);

    [Fact]
    public void TheTopsAreThePrefixSumOfTheRowHeights()
    {
        var rows = Mixed();

        Assert.Equal(4, rows.Count);
        Assert.Equal(new[] { 0, 30, 39, 69, 99 }, Enumerable.Range(0, 5).Select(rows.Top));
        Assert.Equal(99, rows.TotalHeight);
        Assert.Equal(9, rows.RowHeight(1));
        Assert.Equal(30, rows.RowHeight(3));
        Assert.Equal(99, rows.Top(50)); // past the last row: the bottom of the rows
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(38, 1)]
    [InlineData(39, 2)]
    [InlineData(98, 3)]
    [InlineData(99, -1)]
    [InlineData(-1, -1)]
    public void RowAt_FindsTheRowWhoseSpanHoldsY(int y, int row) => Assert.Equal(row, Mixed().RowAt(y));

    [Theory]
    [InlineData(10, 0)]
    [InlineData(34, -1)]
    [InlineData(50, 2)]
    [InlineData(120, -1)]
    public void IndexAt_IsMinusOneOverASeparator(int y, int index) => Assert.Equal(index, Mixed().IndexAt(y));

    [Fact]
    public void AnEmptyMenuHasNoRows()
    {
        var rows = new MenuRowLayout([], itemHeight: 30, separatorHeight: 9);

        Assert.Equal(0, rows.TotalHeight);
        Assert.Equal(-1, rows.RowAt(0));
        Assert.Equal(0, rows.Top(5));
    }

    [Fact]
    public void ItPlacesEveryRowWhereTheSharedRendererDoes()
    {
        var items = new List<MenuItem>();
        for (int i = 0; i < 60; i++)
            items.Add(i % 7 == 3 ? MenuItem.Separator() : Leaf($"Row {i}"));
        var rows = new MenuRowLayout(items, ThemeManager.Current.ControlHeight, MenuRendering.SeparatorHeight);

        Assert.Equal(MenuRendering.ItemsHeight(items), rows.TotalHeight);
        for (int i = 0; i < items.Count; i++)
            Assert.Equal(MenuRendering.ItemTop(items, i, startY: 0), rows.Top(i));
        for (int y = 0; y < rows.TotalHeight; y += 5)
            Assert.Equal(MenuRendering.IndexFromY(items, y, startY: 0), rows.IndexAt(y));
    }

    [Fact]
    public void Paint_StartsAtTheFirstIndex_AtStartY()
    {
        var items = Enumerable.Range(0, 6).Select(i => Leaf($"R{i}")).ToList();
        var ctx = new RecordingDrawingContext();

        MenuRendering.Paint(ctx, items, width: 200, startY: 10, highlightedIndex: -1, SurfaceLevel.Overlay, firstIndex: 3);

        Assert.Equal(new[] { "R3", "R4", "R5" }, ctx.Texts.Select(t => t.Text));
        Assert.Equal(10f, ctx.Texts[0].Y);
    }
}
