namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Handed to a custom column's click handler on a left-click inside one of its cells: the
/// row and column, the cell-local click point, the cell bounds for the consumer's own
/// hit-testing, and a settable <see cref="Handled"/> flag to suppress the grid's selection.
/// </summary>
public sealed class DataGridCellMouseContext
{
    public required DataGrid Grid { get; init; }
    public object? RowItem { get; init; }
    public int RowIndex { get; init; }
    public int ColumnIndex { get; init; }

    /// <summary>Click X relative to <see cref="Bounds"/>.</summary>
    public int LocalX { get; init; }

    /// <summary>Click Y relative to <see cref="Bounds"/>.</summary>
    public int LocalY { get; init; }

    public Rectangle Bounds { get; init; }
    public MouseButton Button { get; init; }

    /// <summary>Set true to consume the click so the grid does not also change its selection.</summary>
    public bool Handled { get; set; }
}
