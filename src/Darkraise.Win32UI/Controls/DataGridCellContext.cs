namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The context handed to a DataGrid cell context-menu handler on right-click: the clicked cell
/// (its value and indices), the row item and column it belongs to, and the entire grid's data —
/// plus the grid itself for anything else (selection, columns, …).
/// </summary>
public sealed class DataGridCellContext
{
    /// <summary>The grid that raised the request — full access to columns, selection, ItemsSource, etc.</summary>
    public required DataGrid Grid { get; init; }

    /// <summary>Source row index of the clicked cell, or -1 if the click missed every row.</summary>
    public int RowIndex { get; init; } = -1;

    /// <summary>Column index of the clicked cell, or -1 if none.</summary>
    public int ColumnIndex { get; init; } = -1;

    /// <summary>The clicked column, or null.</summary>
    public DataGridColumn? Column { get; init; }

    /// <summary>The bound item for the clicked row, or null.</summary>
    public object? RowItem { get; init; }

    /// <summary>The clicked cell's value — the column's typed edit value if available, else its display value.</summary>
    public object? CellValue { get; init; }

    /// <summary>Every row currently bound to the grid (the entire data set).</summary>
    public IReadOnlyList<object?> Items { get; init; } = [];

    /// <summary>Screen X of the click, for positioning a menu.</summary>
    public int ScreenX { get; init; }

    /// <summary>Screen Y of the click, for positioning a menu.</summary>
    public int ScreenY { get; init; }
}
