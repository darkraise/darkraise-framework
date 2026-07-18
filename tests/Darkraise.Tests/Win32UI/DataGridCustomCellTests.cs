namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCustomCellTests
{
    public DataGridCustomCellTests() => ThemeManager.Initialize();

    [Fact]
    public void PaintContext_CarriesItsValues()
    {
        var ctx = new RecordingDrawingContext();
        var pc = new DataGridCellPaintContext
        {
            Context = ctx,
            Bounds = new Rectangle(1, 2, 3, 4),
            Padding = 8,
            RowItem = "x",
            RowIndex = 5,
            ColumnIndex = 6,
            IsSelected = true,
            IsRowHovered = false,
            Enabled = true,
            Tokens = ThemeManager.Current,
            Renderer = ThemeRenderer.Instance,
            MousePosition = (7, 8),
        };

        Assert.Equal(5, pc.RowIndex);
        Assert.Equal(8, pc.Padding);
        Assert.Equal((7, 8), pc.MousePosition);
        Assert.True(pc.IsSelected);
    }

    [Fact]
    public void MouseContext_HandledIsSettable()
    {
        var mc = new DataGridCellMouseContext
        {
            Grid = new DataGrid(),
            RowItem = "r",
            RowIndex = 2,
            ColumnIndex = 3,
            LocalX = 4,
            LocalY = 5,
            Bounds = new Rectangle(0, 0, 10, 10),
            Button = MouseButton.Left,
        };

        Assert.False(mc.Handled);
        mc.Handled = true;
        Assert.True(mc.Handled);
        Assert.Equal(4, mc.LocalX);
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string Status { get; set; } = "";
    }

    [Fact]
    public void CustomFactory_WiresPaintTextAndClick()
    {
        var column = DataGridColumn.Custom<Row>("Status", paint: _ => { }, text: r => r.Status, onClick: _ => { }, width: 120);

        Assert.NotNull(column.CustomPaint);
        Assert.NotNull(column.CustomClick);
        Assert.Equal(120, column.Width);
        var getter = column.ValueGetter;
        Assert.NotNull(getter);
        Assert.Equal("Up", getter(new Row { Status = "Up" }));
        Assert.True(column.Sortable);
    }

    [Fact]
    public void CustomFactory_NoText_IsNotSortable()
    {
        var column = DataGridColumn.Custom<Row>("Actions", paint: _ => { });

        Assert.False(column.Sortable);
        Assert.Null(column.ValueGetter);
    }

    [Fact]
    public void CustomColumn_IsNeverEditable()
    {
        var column = DataGridColumn.Custom<Row>("Status", paint: _ => { }, text: r => r.Status);
        column.IsReadOnly = false;
        column.Editor = EditorKind.Text;
        column.SetValue = (_, _) => { };

        Assert.False(column.Editable);
    }

    // Reused by the paint, click, and hover tests below.
    private static DataGrid MakeCustomGrid(
        Action<DataGridCellPaintContext>? paint = null,
        Action<DataGridCellMouseContext>? onClick = null,
        Func<Row, string>? text = null
    )
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Custom<Row>("Status", paint: paint ?? (_ => { }), text: text, onClick: onClick));
        grid.ItemsSource = new List<object>
        {
            new Row { Name = "a", Status = "SENTINEL" },
        };
        return grid;
    }

    [Fact]
    public void CustomPaint_IsInvoked_AndDrawsIntoTheCell()
    {
        var grid = MakeCustomGrid(paint: c =>
            c.Context.FillEllipse(c.Bounds.X + 2, c.Bounds.Y + 2, 10, 10, c.Tokens.Primary.Base)
        );

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse");
    }

    [Fact]
    public void CustomPaint_SuppressesTheTextBranch()
    {
        // The column has BOTH a custom painter and a text accessor returning "SENTINEL".
        var grid = MakeCustomGrid(paint: _ => { }, text: r => r.Status);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.DoesNotContain(ctx.Texts, t => t.Text == "SENTINEL");
    }

    [Fact]
    public void CustomPaint_IsClippedToTheCell()
    {
        var grid = MakeCustomGrid(paint: _ => { });

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        // The per-cell clip has height == RowHeight; the data-area clip is much taller.
        Assert.Contains(ctx.Clips, c => System.Math.Abs(c.H - grid.RowHeight) < 2f);
    }

    [Fact]
    public void CustomClick_FiresWithCellLocalCoordinates()
    {
        DataGridCellMouseContext? got = null;
        var grid = MakeCustomGrid(onClick: c => got = c);

        // A point inside row 0 of the single column (below the 36px header).
        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);

        Assert.NotNull(got);
        Assert.Equal(0, got!.RowIndex);
        Assert.Equal(0, got.ColumnIndex);
        Assert.InRange(got.LocalX, 0, got.Bounds.Width);
        Assert.InRange(got.LocalY, 0, grid.RowHeight);
    }

    [Fact]
    public void CustomClick_Handled_SuppressesSelection()
    {
        var grid = MakeCustomGrid(onClick: c => c.Handled = true);

        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);

        Assert.Empty(grid.SelectedRows);
    }

    [Fact]
    public void CustomClick_NotHandled_SelectsTheRow()
    {
        var grid = MakeCustomGrid(onClick: _ => { }); // leaves Handled = false

        grid.RouteLeftClickForTest(20, grid.HeaderHeight + grid.RowHeight / 2);

        Assert.Equal(new[] { 0 }, grid.SelectedRows);
    }

    [Fact]
    public void MousePosition_IsPopulated_ForTheHoveredInteractiveCell()
    {
        (int X, int Y)? captured = null;
        var grid = MakeCustomGrid(
            paint: c => captured = c.MousePosition,
            onClick: _ => { } // makes the column interactive (hover-tracked)
        );

        grid.RouteMouseMoveForTest(20, grid.HeaderHeight + grid.RowHeight / 2);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.NotNull(captured);
        Assert.InRange(captured!.Value.X, 0, grid.Width);
        Assert.InRange(captured.Value.Y, 0, grid.RowHeight);
    }

    [Fact]
    public void CustomColumn_SortsByItsTextAccessor()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Custom<Row>("Status", paint: _ => { }, text: r => r.Status));
        grid.ItemsSource = new List<object>
        {
            new Row { Name = "first", Status = "b" },
            new Row { Name = "second", Status = "a" },
            new Row { Name = "third", Status = "c" },
        };

        grid.SortColumnForTest(0, SortDirection.Ascending);

        // Ascending by Status (a,b,c) ⇒ display row 0 is the source row whose Status is "a" (index 1).
        Assert.Equal(1, grid.SourceIndexForTest(0));
        Assert.Equal(0, grid.SourceIndexForTest(1));
        Assert.Equal(2, grid.SourceIndexForTest(2));
    }

    // ── DisplayPaint: a custom cell face that survives inline editing ──

    private static DataGrid MakeEditableDisplayGrid(Action<DataGridCellPaintContext> display)
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Row>("Status", r => r.Status, (r, v) => r.Status = v).WithDisplay(display));
        grid.ItemsSource = new List<object>
        {
            new Row { Name = "a", Status = "SENTINEL" },
        };
        return grid;
    }

    [Fact]
    public void DisplayPaint_KeepsTheColumnEditable()
    {
        // The whole point: unlike CustomPaint, a display painter does NOT disable inline editing.
        var column = DataGridColumn.Text<Row>("Status", r => r.Status, (r, v) => r.Status = v).WithDisplay(_ => { });

        Assert.NotNull(column.DisplayPaint);
        Assert.True(column.Editable);
    }

    [Fact]
    public void DisplayPaint_IsInvoked_ForAnEditableColumn()
    {
        var grid = MakeEditableDisplayGrid(c =>
            c.Context.FillEllipse(c.Bounds.X + 2, c.Bounds.Y + 2, 10, 10, c.Tokens.Primary.Base)
        );

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse");
    }

    [Fact]
    public void DisplayPaint_SuppressesTheDefaultText()
    {
        // The Text column's value ("SENTINEL") must not paint when a display painter owns the cell.
        var grid = MakeEditableDisplayGrid(_ => { });

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.DoesNotContain(ctx.Texts, t => t.Text == "SENTINEL");
    }

    [Fact]
    public void Builder_Custom_WiresPaintAndText()
    {
        var column = global::Darkraise.Win32UI.Builder.Column.Custom(
            "Status",
            paint: _ => { },
            text: o => ((Row)o).Status,
            width: 90
        );

        Assert.NotNull(column.CustomPaint);
        Assert.Equal(90, column.Width);
        Assert.Equal("Up", column.ValueGetter!(new Row { Status = "Up" }));
        Assert.True(column.Sortable);
    }
}
