namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridSortByTests
{
    public DataGridSortByTests() => ThemeManager.Initialize();

    private sealed record Row(string Name, string Started);

    private static List<object> Rows() =>
        [new Row("alpha", "01:30"), new Row("bravo", "02:00"), new Row("charlie", "00:45"), new Row("delta", "01:12")];

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Started",
                Flex = 1,
                ValueGetter = o => ((Row)o).Started,
            }
        );
        grid.ItemsSource = Rows();
        return grid;
    }

    [Fact]
    public void SortBy_Descending_ReordersDisplayRows()
    {
        var grid = MakeGrid();

        grid.SortBy(1, SortDirection.Descending);

        // Started desc: 02:00 (src 1), 01:30 (src 0), 01:12 (src 3), 00:45 (src 2)
        Assert.Equal(1, grid.SourceIndexForTest(0));
        Assert.Equal(0, grid.SourceIndexForTest(1));
        Assert.Equal(3, grid.SourceIndexForTest(2));
        Assert.Equal(2, grid.SourceIndexForTest(3));
    }

    [Fact]
    public void SetSortIndicator_ShowsTheArrow_WithoutReorderingOrFiringSortChanged()
    {
        var grid = MakeGrid();
        bool sortChanged = false;
        grid.SortChanged += (_, _) => sortChanged = true;

        // Started is UNSORTED (01:30, 02:00, 00:45, 01:12) — a real sort here would reorder, so the
        // no-reorder assertion below has teeth.
        grid.SetSortIndicator(1, SortDirection.Ascending);

        Assert.Equal(SortDirection.Ascending, grid.Columns[1].SortDirection);
        Assert.Equal(1, grid.SortColumnIndexForTest); // the Started column owns the icon
        Assert.True(grid.SortIconOpacityForTest > 0.9f); // shown at full opacity, no fade-in
        // No reorder — Started-asc would put 00:45 (src 2) first, but the indicator leaves rows as-is.
        Assert.Equal(0, grid.SourceIndexForTest(0));
        Assert.Equal(1, grid.SourceIndexForTest(1));
        // No SortChanged — firing it would loop a consumer that re-sorts on the event.
        Assert.False(sortChanged);
    }

    [Fact]
    public void SetSortIndicator_ByColumnReference_TargetsThatColumn_AndClearsOthers()
    {
        var grid = MakeGrid();

        grid.SetSortIndicator(grid.Columns[1], SortDirection.Descending);

        Assert.Equal(1, grid.SortColumnIndexForTest);
        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        Assert.Null(grid.Columns[0].SortDirection);
    }

    [Fact]
    public void SetSortIndicator_ByReference_ResolvesTheLiveIndex_UnderTheSelectionColumnShift()
    {
        var grid = MakeGrid();
        var startedCol = grid.Columns[1]; // "Started" — before the selection marker shifts indices
        grid.ShowSelectionColumn = true; // inserts a checkbox marker at Columns[0], shifting Started to 2

        grid.SetSortIndicator(startedCol, SortDirection.Ascending);

        // The reference overload resolves the SHIFTED live index — the icon owns the right column, the
        // same shift-survival the SortBy reference overload guards (the config the Data manager uses).
        Assert.Equal(grid.Columns.IndexOf(startedCol), grid.SortColumnIndexForTest);
        Assert.Equal(SortDirection.Ascending, startedCol.SortDirection);
    }

    [Fact]
    public void SortBy_SetsTheColumnDirectionAndIconOwner()
    {
        var grid = MakeGrid();

        grid.SortBy(1, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        Assert.Equal(1, grid.SortColumnIndexForTest);
    }

    [Fact]
    public void SortBy_ClearsAnyOtherColumnsDirection()
    {
        var grid = MakeGrid();
        grid.SortBy(0, SortDirection.Ascending);

        grid.SortBy(1, SortDirection.Descending);

        Assert.Null(grid.Columns[0].SortDirection);
    }

    [Fact]
    public void SortBy_Null_ClearsTheSortBackToSourceOrder()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Descending);

        grid.SortBy(1, direction: null);

        Assert.Null(grid.Columns[1].SortDirection);
        for (int i = 0; i < 4; i++)
            Assert.Equal(i, grid.SourceIndexForTest(i));
    }

    [Fact]
    public void SortBy_RaisesSortChanged()
    {
        var grid = MakeGrid();
        DataGridColumn? changedColumn = null;
        SortDirection? changedDirection = null;
        grid.SortChanged += (col, dir) =>
        {
            changedColumn = col;
            changedDirection = dir;
        };

        grid.SortBy(1, SortDirection.Descending);

        Assert.Same(grid.Columns[1], changedColumn);
        Assert.Equal(SortDirection.Descending, changedDirection);
    }

    [Fact]
    public void SortBy_AfterItemsSourceReassignment_ReappliesTheOrder()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Descending);

        // Reassignment drops the sorted order (documented reset) — the consumer re-applies.
        grid.ItemsSource = Rows();
        Assert.Equal(0, grid.SourceIndexForTest(0));

        grid.SortBy(1, SortDirection.Descending);
        Assert.Equal(1, grid.SourceIndexForTest(0));
    }

    [Fact]
    public void SortBy_OutOfRangeColumn_Throws()
    {
        var grid = MakeGrid();

        Assert.Throws<ArgumentOutOfRangeException>(() => grid.SortBy(-1, SortDirection.Ascending));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.SortBy(2, SortDirection.Ascending));
    }

    [Fact]
    public void SortBy_ColumnObject_SurvivesTheSelectionColumnIndexShift()
    {
        // ShowSelectionColumn inserts a grid-managed column at Columns[0], shifting every app
        // column by one — the column-object overload resolves the live index.
        var grid = MakeGrid();
        var started = grid.Columns[1];
        grid.ShowSelectionColumn = true;

        grid.SortBy(started, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, started.SortDirection);
        Assert.Equal(1, grid.SourceIndexForTest(0)); // 02:00 first
        Assert.Equal(grid.Columns.IndexOf(started), grid.SortColumnIndexForTest);
    }

    [Fact]
    public void SortBy_ColumnNotInTheGrid_Throws()
    {
        var grid = MakeGrid();

        Assert.Throws<ArgumentException>(() => grid.SortBy(new DataGridColumn { Header = "Elsewhere" }, SortDirection.Ascending));
    }

    private sealed record Measurement(int Size, DateTime Taken);

    private static DataGrid MakeTypedGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(DataGridColumn.Number<Measurement>("Size", m => m.Size, (_, _) => { }, decimals: 0));
        grid.Columns.Add(DataGridColumn.Date<Measurement>("Taken", m => m.Taken, (_, _) => { }));
        grid.ItemsSource = new List<object>
        {
            new Measurement(2, new DateTime(2026, 3, 1)),
            new Measurement(10, new DateTime(2026, 1, 2)),
            new Measurement(1, new DateTime(2026, 2, 3)),
        };
        return grid;
    }

    [Fact]
    public void SortBy_NumberColumn_OrdersNumerically_NotLexicographically()
    {
        var grid = MakeTypedGrid();

        grid.SortBy(0, SortDirection.Ascending);

        // Lexicographic ordering of the formatted text would give 1, 10, 2.
        Assert.Equal(2, grid.SourceIndexForTest(0)); // 1
        Assert.Equal(0, grid.SourceIndexForTest(1)); // 2
        Assert.Equal(1, grid.SourceIndexForTest(2)); // 10
    }

    [Fact]
    public void SortBy_DateColumn_OrdersChronologically()
    {
        var grid = MakeTypedGrid();

        grid.SortBy(1, SortDirection.Ascending);

        Assert.Equal(1, grid.SourceIndexForTest(0)); // 2026-01-02
        Assert.Equal(2, grid.SourceIndexForTest(1)); // 2026-02-03
        Assert.Equal(0, grid.SourceIndexForTest(2)); // 2026-03-01
    }

    [Fact]
    public void SortBy_WithSortsItemsOff_RaisesSortChanged_WithoutReordering()
    {
        var grid = MakeGrid();
        grid.SortsItems = false;
        SortDirection? raised = null;
        grid.SortChanged += (_, direction) => raised = direction;

        grid.SortBy(1, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, raised);
        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        for (var row = 0; row < 4; row++)
            Assert.Equal(row, grid.SourceIndexForTest(row));
    }

    [Fact]
    public void SortBy_ColumnWithoutSortKey_FallsBackToDisplayText()
    {
        var grid = MakeGrid();

        grid.SortBy(0, SortDirection.Ascending);

        Assert.Equal(0, grid.SourceIndexForTest(0)); // alpha
        Assert.Equal(3, grid.SourceIndexForTest(3)); // delta sorts last
    }
}
