using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Scenes;

internal static class GridSortScene
{
    internal static BuiltScene Build()
    {
        var grid = new DataGrid();
        grid.Columns.Add(DataGridColumn.Number<GridRow>("Id", row => row.Id, (_, _) => { }, decimals: 0));
        grid.Columns.Add(DataGridColumn.Text<GridRow>("Name", row => row.Name, (_, _) => { }));
        grid.Columns.Add(DataGridColumn.Text<GridRow>("City", row => row.City, (_, _) => { }));
        grid.Columns.Add(DataGridColumn.Number<GridRow>("Quantity", row => row.Quantity, (_, _) => { }, decimals: 0));
        grid.Columns.Add(DataGridColumn.Number<GridRow>("Price", row => row.Price, (_, _) => { }));
        grid.Columns.Add(DataGridColumn.Text<GridRow>("Status", row => row.Status, (_, _) => { }));
        grid.ItemsSource = SceneData.Rows();

        return new BuiltScene(
            grid,
            index => grid.SortBy(index % 6, index % 2 == 0 ? SortDirection.Ascending : SortDirection.Descending)
        );
    }
}
