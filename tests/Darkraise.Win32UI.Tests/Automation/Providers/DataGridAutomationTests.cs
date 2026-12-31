using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class DataGridAutomationTests : IDisposable
{
    const int CheckBoxControlType = 50002;
    const int DataGridControlType = 50028;
    const int DataItemControlType = 50029;
    const int HeaderItemControlType = 50035;
    const int ToggleStateOn = 1;

    readonly UiaTestClient _client = new();
    UiaTestWindow? _window;
    DataGrid _grid = null!;

    sealed record Book(string Title, string Author);

    public void Dispose()
    {
        _window?.Dispose();
        _client.Dispose();
    }

    UiaElement Open(bool selectionColumn = false)
    {
        var books = Enumerable.Range(0, 1000).Select(i => new Book($"Book {i}", $"Author {i % 7}")).ToList();
        _window = new UiaTestWindow(
            "Grid probe",
            window =>
            {
                window.Width = 640;
                window.Height = 640;
                _grid = new DataGrid
                {
                    AutomationId = "books",
                    Width = 480,
                    RowHeight = 20,
                    HeaderHeight = 36,
                    Height = 36 + 20 * 20 + 2,
                    ShowSelectionColumn = selectionColumn,
                };
                _grid.Columns.Add(Column("Title", b => b.Title));
                _grid.Columns.Add(Column("Author", b => b.Author));
                _grid.ItemsSource = books;
                window.Add(_grid);
            }
        );
        return _client.FindByAutomationId(_client.ElementFromHandle(_window.Handle), "books")!;
    }

    static DataGridColumn Column(string header, Func<Book, string> get) =>
        new() { Header = header, ValueGetter = item => get((Book)item) };

    // The window lays the grid out to its own height, so the rows a paint draws are read from the grid.
    int VisibleRows => _window!.Run(() => _grid.DataAreaHeightForTest / _grid.RowHeight);

    List<UiaElement> Rows(UiaElement grid) =>
        _client.Children(grid).Where(child => child.CurrentControlType == DataItemControlType).ToList();

    [Fact]
    public void RealisedRowsOnly()
    {
        var grid = Open();

        Assert.Equal(DataGridControlType, grid.CurrentControlType);
        Assert.Equal(1000, grid.GridRowCount);
        Assert.Equal(2, grid.GridColumnCount);
        Assert.Equal(["Title", "Author"], grid.ColumnHeaders.Select(header => header.CurrentName));
        Assert.All(grid.ColumnHeaders, header => Assert.Equal(HeaderItemControlType, header.CurrentControlType));
        var rows = Rows(grid);
        Assert.InRange(VisibleRows, 15, 40);
        Assert.InRange(rows.Count, VisibleRows, VisibleRows + 1);
        Assert.Equal("Book 0", rows[0].CurrentName);
        var cells = _client.Children(rows[1]);
        Assert.Equal(["Book 1", "Author 1"], cells.Select(cell => cell.CurrentName));
        Assert.Equal(1, cells[1].GridRow);
        Assert.Equal(1, cells[1].GridColumn);
        Assert.Equal("books", cells[1].ContainingGrid!.CurrentAutomationId);
        Assert.Equal(["Author"], cells[1].ColumnHeaderItems.Select(header => header.CurrentName));
    }

    [Fact]
    public void ScrollIntoView_RealisesRow()
    {
        var grid = Open();
        var bounds = grid.CurrentBoundingRectangle;

        var cell = grid.GetItem(500, 0);

        Assert.Equal("Book 500", cell.CurrentName);
        var row = _client.Parent(cell)!;
        Assert.Equal(DataItemControlType, row.CurrentControlType);
        Assert.Contains("Book 500", Rows(grid).Select(r => r.CurrentName));
        var rowBounds = row.CurrentBoundingRectangle;
        Assert.InRange(rowBounds.Top, bounds.Top, bounds.Bottom);
        Assert.InRange(rowBounds.Bottom, bounds.Top, bounds.Bottom);

        _window!.Run(() => _grid.VerticalOffset = 0);
        var first = Rows(grid)[0];
        Assert.Equal("Book 0", first.CurrentName);
        _window.Run(() => _grid.VerticalOffset = 300 * 20);
        Assert.DoesNotContain("Book 0", Rows(grid).Select(r => r.CurrentName));
    }

    [Fact]
    public void ScrollItem_And_ScrollPattern_MoveTheGrid()
    {
        var grid = Open();

        Assert.True(grid.IsVerticallyScrollable);
        grid.SetScrollPercent(-1, 100);

        Assert.Equal(100, grid.VerticalScrollPercent, 3);
        Assert.Contains("Book 999", Rows(grid).Select(r => r.CurrentName));

        _window!.Run(() => _grid.VerticalOffset = 10);
        var rows = Rows(grid);
        var visible = VisibleRows;
        // The bottom row's lower edge lands on the data area's lower edge.
        var bottomAligned = (visible + 1) * 20 - _window.Run(() => _grid.DataAreaHeightForTest);
        Assert.Equal($"Book {visible}", rows[^1].CurrentName);
        rows[^1].ScrollIntoView();
        Assert.Equal(bottomAligned, _window.Run(() => _grid.VerticalOffset));
        rows[0].ScrollIntoView();
        Assert.Equal(0, _window.Run(() => _grid.VerticalOffset));
    }

    [Fact]
    public void CheckColumn_Toggles()
    {
        var grid = Open(selectionColumn: true);
        var check = _client.Children(Rows(grid)[3])[0];

        Assert.Equal(CheckBoxControlType, check.CurrentControlType);
        Assert.True(check.Supports(UiaIds.TogglePattern));

        check.Toggle();

        Assert.True(_window!.Run(() => _grid.IsChecked(3)));
        Assert.Equal(ToggleStateOn, check.ToggleState);
        Assert.False(_window.Run(() => _grid.IsChecked(2)));
    }

    [Fact]
    public void SelectionItem_SelectsRow()
    {
        var grid = Open();
        var rows = Rows(grid);

        rows[2].Select();

        Assert.Equal(2, _window!.Run(() => _grid.SelectedIndex));
        Assert.True(rows[2].IsSelected);
        Assert.False(rows[1].IsSelected);
        Assert.Equal(["Book 2"], grid.Selection.Select(row => row.CurrentName));
        Assert.Equal("books", rows[2].SelectionContainer!.CurrentAutomationId);
    }
}
