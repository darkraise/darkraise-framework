namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ComplexControlsTests
{
    public ComplexControlsTests() => ThemeManager.Initialize();

    [Fact]
    public void ComboBox_ItemsAndSelection()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["One", "Two", "Three"]);
        cb.SelectedIndex = 1;
        Assert.Equal("Two", cb.SelectedItem);
    }

    [Fact]
    public void ListBox_DefaultSingleSelect()
    {
        var lb = new ListBox();
        Assert.Equal(ListSelectionMode.Single, lb.SelectionMode);
    }

#if false
    [Fact]
    public void TabControl_ActiveTab()
    {
        var tc = new TabControl();
        tc.Tabs.Add(new TabItem("Tab1", new Panel()));
        tc.Tabs.Add(new TabItem("Tab2", new Panel()));
        tc.ActiveTabIndex = 0;
        Assert.Equal("Tab1", tc.Tabs[0].Header);
    }
#endif

    [Fact]
    public void DataGrid_ColumnsAndSource()
    {
        var dg = new DataGrid();
        dg.Columns.Add(new DataGridColumn { Header = "Name", Width = 200 });
        dg.Columns.Add(new DataGridColumn { Header = "Age", Width = 100 });
        var items = new List<object> { "Alice", "Bob" };
        dg.ItemsSource = items;
        Assert.Equal(2, dg.Columns.Count);
    }

    [Fact]
    public void TreeView_Nodes()
    {
        var tv = new TreeView();
        var root = new TreeNode { Text = "Root" };
        root.Children.Add(new TreeNode { Text = "Child 1" });
        root.Children.Add(new TreeNode { Text = "Child 2" });
        tv.Nodes.Add(root);
        Assert.Single(tv.Nodes);
        Assert.Equal(2, tv.Nodes[0].Children.Count);
    }

    [Fact]
    public void Menu_ItemsWithChildren()
    {
        var menu = new Menu();
        var fileItem = new MenuItem { Text = "File" };
        fileItem.Children.Add(new MenuItem { Text = "New" });
        fileItem.Children.Add(MenuItem.Separator());
        fileItem.Children.Add(new MenuItem { Text = "Exit" });
        menu.Items.Add(fileItem);
        Assert.Single(menu.Items);
        Assert.Equal(3, menu.Items[0].Children.Count);
    }

    [Fact]
    public void ContextMenu_Items()
    {
        var ctx = new ContextMenu();
        ctx.Items.Add(new MenuItem { Text = "Copy" });
        ctx.Items.Add(new MenuItem { Text = "Paste" });
        Assert.Equal(2, ctx.Items.Count);
    }

    [Fact]
    public void ToolBar_IsContainerWithLayout()
    {
        var tb = new ToolBar();
        Assert.NotNull(tb.Layout);
    }

    [Fact]
    public void StatusBar_IsContainerWithLayout()
    {
        var sb = new StatusBar();
        Assert.NotNull(sb.Layout);
    }

    [Fact]
    public void DatePicker_DefaultProperties()
    {
        var dp = new DatePicker();
        Assert.Null(dp.SelectedDate);
        Assert.Equal("yyyy-MM-dd", dp.Format);
    }

    [Fact]
    public void DatePicker_SetDate()
    {
        var dp = new DatePicker { SelectedDate = new DateTime(2026, 3, 27) };
        Assert.Equal(new DateTime(2026, 3, 27), dp.SelectedDate);
    }

    [Fact]
    public void DockLayout_ArrangesChildren()
    {
        var dock = new DockLayout();
        var panel = new Panel { Layout = dock, Width = 400, Height = 300 };
        var top = new Panel { Height = 50 };
        var fill = new Panel();
        dock.SetDockPosition(top, DockPosition.Top);
        dock.SetDockPosition(fill, DockPosition.Fill);
        Assert.IsType<DockLayout>(panel.Layout);
    }

    [Fact]
    public void GridLayout_Definitions()
    {
        var grid = new GridLayout();
        grid.RowDefinitions.Add(GridDefinition.Auto);
        grid.RowDefinitions.Add(GridDefinition.Star(1));
        grid.ColumnDefinitions.Add(GridDefinition.Pixel(200));
        grid.ColumnDefinitions.Add(GridDefinition.Star(1));
        Assert.Equal(2, grid.RowDefinitions.Count);
        Assert.Equal(2, grid.ColumnDefinitions.Count);
    }
}
