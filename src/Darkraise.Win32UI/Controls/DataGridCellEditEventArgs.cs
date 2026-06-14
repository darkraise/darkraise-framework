namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Describes a cell edit. Raised first as <c>CellEditCommitting</c> (set
/// <see cref="Cancel"/> to veto) and again, after the write, as <c>CellEdited</c>.
/// <see cref="RowIndex"/> is the index into the bound <c>ItemsSource</c> (the source
/// item), not the sorted display row.
/// </summary>
public sealed class DataGridCellEditEventArgs(
    int rowIndex,
    int columnIndex,
    DataGridColumn column,
    object item,
    object? oldValue,
    object? newValue
) : EventArgs
{
    public int RowIndex { get; } = rowIndex;
    public int ColumnIndex { get; } = columnIndex;
    public DataGridColumn Column { get; } = column;
    public object Item { get; } = item;
    public object? OldValue { get; } = oldValue;
    public object? NewValue { get; } = newValue;

    /// <summary>Set during <c>CellEditCommitting</c> to veto the write and keep the editor open.</summary>
    public bool Cancel { get; set; }
}
