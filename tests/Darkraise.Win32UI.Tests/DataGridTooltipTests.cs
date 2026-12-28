namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridTooltipTests
{
    public DataGridTooltipTests() => ThemeManager.Initialize();

    private static DataGrid Grid(IList<object> items)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = item => (string)item,
                TooltipGetter = item => "full " + (string)item,
            }
        );
        grid.ItemsSource = new List<object>(items);
        grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(1, 1, 298, 198));
        return grid;
    }

    private static int RowY(DataGrid grid, int row) => grid.HeaderHeight + grid.RowHeight * row + grid.RowHeight / 2;

    private static (int Width, int Height) Measure(Popover popover) =>
        ((int, int))
            typeof(Popover)
                .GetMethod("MeasurePopupContent", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(popover, null)!;

    // The tooltip measures in logical pixels (theme tokens and DirectWrite sizes), so at 150 % its device width is this
    // measure times 1.5: at most 320 logical pixels keeps it within 320 × 1.5 device pixels.
    [Fact]
    public void CellTooltip_WrapsAt320LogicalPixels()
    {
        var grid = Grid([new string('w', 30) + " " + string.Join(" ", new string[54]).Replace(" ", "word ")]);

        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        var tooltip = grid.CellTooltipForTest!;
        var wrapped = Measure(tooltip);
        var oneLine = Measure(new Tooltip { Text = "word" });

        Assert.True(wrapped.Width * 1.5 <= 320 * 1.5, $"measured {wrapped.Width} logical pixels wide");
        Assert.True(wrapped.Height > oneLine.Height, $"height {wrapped.Height} is one line ({oneLine.Height})");
    }

    [Fact]
    public void CellTooltip_FollowsAReload_UnderARestingCursor()
    {
        var grid = Grid(["a", "b"]);
        grid.RouteMouseMoveForTest(20, RowY(grid, 0));
        Assert.Equal("full a", grid.CellTooltipForTest?.Text);
        grid.CellTooltipForTest!.HwndFreeOpenForTest = true;

        grid.ItemsSource = new List<object> { "c", "d" };
        grid.CellTooltipForTest?.AdvanceHoverClockForTest(5000);

        var tooltip = grid.CellTooltipForTest;
        var closed = tooltip is null || tooltip.Target is null || !tooltip.IsOpen;
        Assert.True(closed || tooltip!.Text == "full c", $"the tooltip shows '{tooltip?.Text}' after the reload");
        Assert.True(tooltip is null || tooltip.Text != "full a" || tooltip.Target is null, "the old cell's text is still live");
    }
}
