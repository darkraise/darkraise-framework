namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridReadOnlyTests
{
    public DataGridReadOnlyTests() => ThemeManager.Initialize();

    private sealed class Person
    {
        public string Name { get; set; } = "";
        public bool Active { get; set; }
    }

    private static DataGrid MakeGrid(out List<Person> people, bool gridReadOnly = false)
    {
        people = new List<Person>
        {
            new() { Name = "Ada", Active = true },
            new() { Name = "Grace", Active = false },
        };
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            IsReadOnly = gridReadOnly,
        };
        grid.Columns.Add(DataGridColumn.Text<Person>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.Columns.Add(DataGridColumn.Checkbox<Person>("Active", p => p.Active, (p, v) => p.Active = v));
        grid.ItemsSource = people;
        return grid;
    }

    [Fact]
    public void GridReadOnly_DefaultsFalse()
    {
        Assert.False(new DataGrid().IsReadOnly);
    }

    [Fact]
    public void GridReadOnly_BlocksDoubleClickEdit()
    {
        var grid = MakeGrid(out _, gridReadOnly: true);
        grid.DoubleClickForTest(0, 0); // Name is an editable column, but the grid is locked
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void GridReadOnly_BlocksF2AndEnter()
    {
        var grid = MakeGrid(out _, gridReadOnly: true);
        grid.SetFocusedCellForTest(0, 0);

        grid.PressKeyForTest(0x71); // VK_F2
        Assert.False(grid.IsEditingForTest);

        grid.PressKeyForTest(0x0D); // VK_RETURN
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void GridReadOnly_BlocksBeginEdit()
    {
        var grid = MakeGrid(out _, gridReadOnly: true);
        grid.BeginEditForTest(0, 0);
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void GridReadOnly_BlocksCheckboxToggleViaSpace()
    {
        var grid = MakeGrid(out var people, gridReadOnly: true);
        grid.SetFocusedCellForTest(0, 1); // the checkbox column
        grid.PressKeyForTest(0x20); // VK_SPACE
        Assert.True(people[0].Active); // unchanged
    }

    [Fact]
    public void GridReadOnly_StillAllowsSelection()
    {
        var grid = MakeGrid(out _, gridReadOnly: true);
        grid.OnMouseDown(MouseButton.Left, 50, 1 + grid.HeaderHeight + 5); // first data row
        Assert.Equal(0, grid.SelectedIndex); // selection is unaffected by read-only
    }

    [Fact]
    public void GridReadOnly_StillAllowsSorting()
    {
        var grid = MakeGrid(out _, gridReadOnly: true);
        grid.SortColumnForTest(0, SortDirection.Descending); // display order: Grace, Ada
        grid.ApplySelectionForTest(0, 0);
        Assert.Equal("Grace", grid.SelectedItem is Person p ? p.Name : null);
    }

    [Fact]
    public void SettingGridReadOnly_WhileEditing_ClosesEditor()
    {
        var grid = MakeGrid(out _);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsEditingForTest);

        grid.IsReadOnly = true;
        Assert.False(grid.IsEditingForTest); // locking the grid discards the open editor
    }

    [Fact]
    public void ColumnReadOnly_LocksThatColumn_OthersStayEditable()
    {
        var grid = MakeGrid(out var people);
        grid.Columns[0].IsReadOnly = true; // lock the Name column only

        grid.BeginEditForTest(0, 0);
        Assert.False(grid.IsEditingForTest); // Name is now read-only

        grid.BeginEditForTest(0, 1); // the checkbox column is still editable
        Assert.False(people[0].Active); // toggled true → false
    }

    [Fact]
    public void ColumnReadOnly_SkippedByTabNavigation()
    {
        var grid = MakeGrid(out _);
        grid.Columns[0].IsReadOnly = true; // Name locked; only the checkbox remains editable

        grid.SetFocusedCellForTest(0, 0);
        grid.PressKeyForTest(0x09); // VK_TAB — advances to the next editable cell

        // Name (col 0) is skipped, so Tab lands on the checkbox (col 1) of the same row.
        Assert.Equal((0, 1), grid.FocusedCellForTest);
    }

    [Fact]
    public void Builder_ReadOnly_SetsProperty()
    {
        Assert.True(new DataGridBuilder().ReadOnly().Build().IsReadOnly);
        Assert.False(new DataGridBuilder().ReadOnly(false).Build().IsReadOnly);
    }
}
