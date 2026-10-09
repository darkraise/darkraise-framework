namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridCustomHeaderTests
{
    public DataGridCustomHeaderTests() => ThemeManager.Initialize();

    private sealed record Row(string Name);

    private static DataGrid MakeHeaderGrid(
        System.Action<DataGridHeaderPaintContext>? paint = null,
        System.Action<DataGridHeaderMouseContext>? onClick = null,
        bool sortable = true
    )
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            IsSortable = true,
        };
        var col = new DataGridColumn
        {
            Header = "Name",
            Flex = 1,
            Sortable = sortable,
            ValueGetter = o => ((Row)o).Name,
        };
        col.WithCustomHeader(paint ?? (_ => { }), onClick);
        grid.Columns.Add(col);
        grid.ItemsSource = new List<object> { new Row("a") };
        return grid;
    }

    private static RecordingDrawingContext PaintGrid(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void WithCustomHeader_WiresPaintAndClick_AndReturnsSelf()
    {
        var col = new DataGridColumn();
        var same = col.WithCustomHeader(_ => { }, _ => { });
        Assert.Same(col, same);
        Assert.NotNull(col.HeaderPaint);
        Assert.NotNull(col.HeaderClick);
    }

    [Fact]
    public void HeaderPaint_IsInvoked_AndDrawsIntoTheHeaderCell()
    {
        var grid = MakeHeaderGrid(paint: c => c.Context.FillEllipse(c.Bounds.X + 2, c.Bounds.Y + 2, 8, 8, c.Tokens.Primary.Base));
        var ctx = PaintGrid(grid);
        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse");
    }

    [Fact]
    public void HeaderPaint_SuppressesTheDefaultHeaderText()
    {
        // Default header draws the uppercased header text; a custom header painter must replace it.
        var grid = MakeHeaderGrid(paint: _ => { });
        var ctx = PaintGrid(grid);
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Name");
    }

    [Fact]
    public void HeaderPaint_IsClippedToTheHeaderCell()
    {
        var grid = MakeHeaderGrid(paint: _ => { });
        var ctx = PaintGrid(grid);
        // The per-header-cell clip has height == HeaderHeight; the data-area clip is much taller.
        Assert.Contains(ctx.Clips, c => System.Math.Abs(c.H - grid.HeaderHeight) < 2f);
    }

    [Fact]
    public void HeaderClick_FiresWithCellLocalCoordinates()
    {
        DataGridHeaderMouseContext? got = null;
        var grid = MakeHeaderGrid(onClick: c => got = c);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight / 2); // inside the header band, first column

        Assert.NotNull(got);
        Assert.Equal(0, got!.ColumnIndex);
        Assert.Equal("Name", got.Header);
        Assert.InRange(got.LocalX, 0, got.Bounds.Width);
        Assert.InRange(got.LocalY, 0, grid.HeaderHeight);
    }

    [Fact]
    public void HeaderClick_Handled_SuppressesSort()
    {
        var grid = MakeHeaderGrid(onClick: c => c.Handled = true, sortable: true);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight / 2);

        Assert.Null(grid.Columns[0].SortDirection); // sort NOT toggled
    }

    [Fact]
    public void HeaderClick_NotHandled_StillSorts()
    {
        var grid = MakeHeaderGrid(onClick: _ => { }, sortable: true); // leaves Handled = false

        grid.RouteLeftClickForTest(20, grid.HeaderHeight / 2);

        Assert.Equal(SortDirection.Ascending, grid.Columns[0].SortDirection); // sort still toggled
    }

    [Fact]
    public void HeaderClick_FiresEvenOnNonSortableColumn()
    {
        // A select-all checkbox header is non-sortable but must still receive clicks.
        bool fired = false;
        var grid = MakeHeaderGrid(onClick: _ => fired = true, sortable: false);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight / 2);

        Assert.True(fired);
        Assert.Null(grid.Columns[0].SortDirection);
    }

    [Fact]
    public void MousePosition_IsPopulated_ForTheHoveredHeaderCell()
    {
        (int X, int Y)? captured = null;
        var grid = MakeHeaderGrid(paint: c => captured = c.MousePosition, onClick: _ => { });

        grid.RouteMouseMoveForTest(20, grid.HeaderHeight / 2);
        PaintGrid(grid);

        Assert.NotNull(captured);
        Assert.InRange(captured!.Value.X, 0, grid.Width);
        Assert.InRange(captured.Value.Y, 0, grid.HeaderHeight);
    }
}
