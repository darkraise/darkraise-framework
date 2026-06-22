namespace Darkraise.Win32UI.Builder;

using System.Collections;
using Darkraise.Win32UI.Controls;

public class DataGridBuilder : ViewBuilder<DataGrid, DataGridBuilder>
{
    public DataGridBuilder()
        : base(new DataGrid()) { }

    public DataGridBuilder Columns(params DataGridColumn[] cols)
    {
        Control.Columns.AddRange(cols);
        return this;
    }

    public DataGridBuilder Source(IList items)
    {
        Control.ItemsSource = items;
        return this;
    }

    public DataGridBuilder Sortable(bool s = true)
    {
        Control.IsSortable = s;
        return this;
    }

    public DataGridBuilder ReadOnly(bool readOnly = true)
    {
        Control.IsReadOnly = readOnly;
        return this;
    }

    public DataGridBuilder ShowSelectionHighlight(bool show = true)
    {
        Control.ShowSelectionHighlight = show;
        return this;
    }

    public DataGridBuilder RowHeight(int h)
    {
        Control.RowHeight = h;
        return this;
    }

    public DataGridBuilder HeaderHeight(int h)
    {
        Control.HeaderHeight = h;
        return this;
    }

    public DataGridBuilder SelectedIndex(int index)
    {
        Control.SelectedIndex = index;
        return this;
    }

    public DataGridBuilder OnSelectionChanged(Action<int> handler)
    {
        Control.SelectionChanged += handler;
        return this;
    }

    public DataGridBuilder OnSortChanged(Action<DataGridColumn, SortDirection?> handler)
    {
        Control.SortChanged += handler;
        return this;
    }

    public DataGridBuilder OnCellEditCommitting(EventHandler<DataGridCellEditEventArgs> handler)
    {
        Control.CellEditCommitting += handler;
        return this;
    }

    public DataGridBuilder OnCellEdited(EventHandler<DataGridCellEditEventArgs> handler)
    {
        Control.CellEdited += handler;
        return this;
    }
}
