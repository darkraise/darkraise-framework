namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Layout;

/// <summary>
/// Handed to a custom column-header's click handler on a left-click inside its header cell: the
/// column, the cell-local click point, the cell bounds, and a settable <see cref="Handled"/> flag
/// to suppress the grid's default sort toggle. Fires even for non-sortable columns / grids.
/// </summary>
public sealed class DataGridHeaderMouseContext
{
    public required DataGrid Grid { get; init; }
    public int ColumnIndex { get; init; }
    public string Header { get; init; } = "";

    /// <summary>Click X relative to <see cref="Bounds"/>.</summary>
    public int LocalX { get; init; }

    /// <summary>Click Y relative to <see cref="Bounds"/>.</summary>
    public int LocalY { get; init; }

    public Rectangle Bounds { get; init; }
    public MouseButton Button { get; init; }

    /// <summary>Set true to consume the click so the grid does not also toggle the column's sort.</summary>
    public bool Handled { get; set; }
}
