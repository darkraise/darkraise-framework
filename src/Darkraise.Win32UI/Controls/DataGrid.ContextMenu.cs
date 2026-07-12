namespace Darkraise.Win32UI.Controls;

using System.Linq;
using Darkraise.Win32UI.Core;

public partial class DataGrid
{
    /// <summary>
    /// Attach a context menu to cells. Invoked on right-click with the full
    /// <see cref="DataGridCellContext"/> (cell value, row item, column, and the entire grid data);
    /// return a <see cref="ContextMenu"/> to show at the cursor, or null for none.
    /// </summary>
    public Func<DataGridCellContext, ContextMenu?>? CellContextMenu { get; set; }

    /// <summary>Raised on right-click over a cell with the full context (for custom handling).</summary>
    public event Action<DataGridCellContext>? CellRightClicked;

    private DataGridCellContext BuildCellContext(int displayRow, int col, int screenX, int screenY)
    {
        int srcRow = displayRow >= 0 && displayRow < RowCount ? SourceIndex(displayRow) : -1;
        object? item = srcRow >= 0 && _itemsSource is not null && srcRow < _itemsSource.Count ? _itemsSource[srcRow] : null;
        var column = col >= 0 && col < Columns.Count ? Columns[col] : null;
        object? cellValue =
            item is null || column is null ? null : column.GetEditValue?.Invoke(item) ?? column.ValueGetter?.Invoke(item);

        return new DataGridCellContext
        {
            Grid = this,
            RowIndex = srcRow,
            ColumnIndex = column is null ? -1 : col,
            Column = column,
            RowItem = item,
            CellValue = cellValue,
            Items = _itemsSource is null ? [] : _itemsSource.Cast<object?>().ToList(),
            ScreenX = screenX,
            ScreenY = screenY,
        };
    }

    /// <summary>Builds the cell context, raises <see cref="CellRightClicked"/>, and shows the attached menu.</summary>
    private void ShowCellContextMenu(int displayRow, int col)
    {
        NativeMethods.GetCursorPos(out var pt);
        var context = BuildCellContext(displayRow, col, pt.X, pt.Y);
        CellRightClicked?.Invoke(context);

        var menu = CellContextMenu?.Invoke(context);
        if (menu is { Items.Count: > 0 } && (OwnerWindow ?? FindOwnerWindow())?.Handle is { } host && host != IntPtr.Zero)
            menu.Show(host, pt.X, pt.Y, this);
    }

    // ── Test seam ──
    internal DataGridCellContext BuildCellContextForTest(int displayRow, int col) => BuildCellContext(displayRow, col, 0, 0);
}
