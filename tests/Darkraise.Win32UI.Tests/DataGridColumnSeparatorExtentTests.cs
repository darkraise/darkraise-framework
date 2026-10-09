namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

// Covers the fill-below-the-rows case for column separators: when a grid has fewer rows than fit
// its data area, the separators between columns must keep ruling all the way to the data-area
// bottom instead of stopping at the last row — otherwise a short grid reads as half-empty.
[Collection("ThemeManager")]
public class DataGridColumnSeparatorExtentTests
{
    public DataGridColumnSeparatorExtentTests() => ThemeManager.Initialize();

    // Three fixed-width columns (no Flex) so CalculateColumnWidths hands back exactly [80, 80, 80]
    // regardless of viewport width — the boundary x-offsets below are then deterministic.
    private static DataGrid MakeGrid(int rowCount, int height)
    {
        var grid = new DataGrid { Width = 300, Height = height };
        for (int c = 0; c < 3; c++)
            grid.Columns.Add(
                new DataGridColumn
                {
                    Header = $"Col{c}",
                    Width = 80,
                    ValueGetter = o => o?.ToString() ?? "",
                }
            );
        grid.ItemsSource = Enumerable.Range(0, rowCount).Select(i => (object)$"row {i}").ToList();
        return grid;
    }

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, grid.Width - 2, grid.Height - 2));
        return ctx;
    }

    // Separator lines at both internal boundaries (after column 0 and column 1 — the last column has
    // no trailing separator), matching the in-loop `x + cw` accumulation. The +0.5 is the pixel-centre
    // snap ThemeRenderer.DrawDivider applies to every hairline so a 1px stroke lands on one pixel
    // column instead of straddling two.
    private static (float First, float Second) BoundaryX(int originX) => (originX + 80.5f, originX + 160.5f);

    [Fact]
    public void ShortGrid_ExtendsColumnSeparators_ToDataAreaBottom()
    {
        var grid = MakeGrid(rowCount: 3, height: 300);
        var ctx = Paint(grid);

        const int originX = 1,
            originY = 1;
        int dataAreaTop = originY + grid.HeaderHeight;
        int contentHeight = 3 * grid.RowHeight;
        int dataAreaHeight = grid.Height - grid.HeaderHeight - 2;
        Assert.True(contentHeight < dataAreaHeight); // sanity: this grid is the short-grid case

        int extTop = dataAreaTop + contentHeight;
        int extBottom = dataAreaTop + dataAreaHeight;
        var (x0, x1) = BoundaryX(originX);

        foreach (var x in new[] { x0, x1 })
        {
            var extension = Assert.Single(
                ctx.Rects,
                r => r.Op == "DrawLine" && System.Math.Abs(r.X - x) < 0.5f && System.Math.Abs(r.Y - extTop) < 0.5f
            );
            Assert.Equal(extBottom - extTop, extension.H, 0.5f);
        }
    }

    [Fact]
    public void FullGrid_DrawsNoExtensionLines()
    {
        // Enough rows to fill (and overflow) the 162px data area — the row loop alone rules every
        // boundary all the way down, so no extension line should be emitted at all.
        var grid = MakeGrid(rowCount: 6, height: 200);
        var ctx = Paint(grid);

        const int originX = 1,
            originY = 1;
        int dataAreaTop = originY + grid.HeaderHeight;
        int contentHeight = 6 * grid.RowHeight;
        int dataAreaHeight = grid.Height - grid.HeaderHeight - 2;
        Assert.True(contentHeight >= dataAreaHeight); // sanity: this grid is the full/scrolling case

        var (firstVisible, lastVisible) = RowWindow.Compute(offset: 0, dataAreaHeight, grid.RowHeight, grid.ItemsSource!.Count);
        int expectedRows = lastVisible - firstVisible + 1;
        var (x0, x1) = BoundaryX(originX);

        foreach (var x in new[] { x0, x1 })
        {
            int count = ctx.Rects.Count(r => r.Op == "DrawLine" && System.Math.Abs(r.X - x) < 0.5f && r.Y >= dataAreaTop);
            Assert.Equal(expectedRows, count); // exactly one per rendered row — nothing extra
        }
    }
}
