namespace Darkraise.Win32UI.Builder;

using System.Collections;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="DataGrid"/>. Create columns via the <see cref="Column"/> factory.</summary>
public class DataGridBuilder : ViewBuilder<DataGrid, DataGridBuilder>
{
    public DataGridBuilder()
        : base(new DataGrid()) { }

    /// <summary>Adds the given column definitions.</summary>
    public DataGridBuilder Columns(params DataGridColumn[] cols)
    {
        Control.Columns.AddRange(cols);
        return this;
    }

    /// <summary>Sets the row data source.</summary>
    public DataGridBuilder Source(IList items)
    {
        Control.ItemsSource = items;
        return this;
    }

    /// <summary>Enables clicking column headers to sort.</summary>
    public DataGridBuilder Sortable(bool s = true)
    {
        Control.IsSortable = s;
        return this;
    }

    /// <summary>Disables inline cell editing.</summary>
    public DataGridBuilder ReadOnly(bool readOnly = true)
    {
        Control.IsReadOnly = readOnly;
        return this;
    }

    /// <summary>Toggles the selected-row highlight.</summary>
    public DataGridBuilder ShowSelectionHighlight(bool show = true)
    {
        Control.ShowSelectionHighlight = show;
        return this;
    }

    /// <summary>Adds the built-in checkbox selection column (per-row checkboxes + three-state select-all header).</summary>
    public DataGridBuilder SelectionColumn(bool enabled = true)
    {
        Control.ShowSelectionColumn = enabled;
        return this;
    }

    /// <summary>Shows or hides the selection column's three-state select-all header checkbox.</summary>
    public DataGridBuilder SelectAllHeader(bool enabled = true)
    {
        Control.ShowSelectAllHeader = enabled;
        return this;
    }

    /// <summary>Sets the row height in pixels.</summary>
    public DataGridBuilder RowHeight(int h)
    {
        Control.RowHeight = h;
        return this;
    }

    /// <summary>Sets the header row height in pixels.</summary>
    public DataGridBuilder HeaderHeight(int h)
    {
        Control.HeaderHeight = h;
        return this;
    }

    /// <summary>Overrides the horizontal cell inset. Pass <see langword="null"/> to track the theme density again.</summary>
    public DataGridBuilder CellPadding(int? padding)
    {
        Control.CellPadding = padding;
        return this;
    }

    /// <summary>Overrides the horizontal header inset. Pass <see langword="null"/> to fall back to <see cref="DataGrid.CellPadding"/>.</summary>
    public DataGridBuilder HeaderPadding(int? padding)
    {
        Control.HeaderPadding = padding;
        return this;
    }

    /// <summary>Sets the initially selected row index.</summary>
    public DataGridBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    /// <summary>Invokes the handler with the new row index when the selection changes.</summary>
    public DataGridBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    /// <summary>Invokes the handler when the sort column or direction changes.</summary>
    public DataGridBuilder OnSortChanged(Action<DataGridColumn, SortDirection?> handler)
    {
        Control.SortChanged += handler;
        return this;
    }

    /// <summary>Handles the pre-commit cell edit event; set <c>e.Cancel</c> to veto the edit.</summary>
    public DataGridBuilder OnCellEditCommitting(EventHandler<DataGridCellEditEventArgs> handler)
    {
        Control.CellEditCommitting += handler;
        return this;
    }

    /// <summary>Invokes the handler after a cell edit has been written to the item.</summary>
    public DataGridBuilder OnCellEdited(EventHandler<DataGridCellEditEventArgs> handler)
    {
        Control.CellEdited += handler;
        return this;
    }
}
