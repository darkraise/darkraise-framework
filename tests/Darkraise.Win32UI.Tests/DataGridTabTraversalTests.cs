namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// data.md: "Tab focuses the grid as one stop", and Tab moves between cells only to reach the next editable one. A grid
/// whose cells cannot be edited passes Tab and Shift+Tab on to the neighbouring stops even with a focused row. The grid
/// reads Shift through <see cref="InputState.KeyDownOverrideForTest"/>, which is process-wide, hence the collection.
/// </summary>
[Collection("LiveInputState")]
public class DataGridTabTraversalTests
{
    public DataGridTabTraversalTests() => ThemeManager.Initialize();

    private sealed class Row(string name)
    {
        public string Name { get; set; } = name;
    }

    private sealed record Rig(InputRouter Router, DataGrid Grid, Button Before, Button After);

    private static Rig Wire(DataGrid grid)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var before = new Button { Text = "Before" };
        var after = new Button { Text = "After" };
        var panel = new Panel();
        panel.Add(before);
        panel.Add(grid);
        panel.Add(after);
        window.Add(panel);
        window.SimulateHandleCreatedForTest();
        return new Rig(router, grid, before, after);
    }

    private static DataGrid ReadOnlyColumnsGrid()
    {
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 5).Select(i => new Row($"Run {i}")).ToList();
        return grid;
    }

    private static DataGrid EditableGrid(bool gridReadOnly = false)
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            IsReadOnly = gridReadOnly,
        };
        grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (r, v) => r.Name = v));
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Label",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, 3).Select(i => new Row($"Run {i}")).ToList();
        return grid;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tab_FromAFocusedRowOfANonEditableGrid_MovesToTheNextStop(bool gridLocked)
    {
        var rig = Wire(gridLocked ? EditableGrid(gridReadOnly: true) : ReadOnlyColumnsGrid());
        rig.Router.SetFocus(rig.Grid, focusVisible: true);
        rig.Grid.FocusCell(0, 0);

        Assert.True(rig.Router.HandleTabKey(ctrl: false, shift: false));

        Assert.Same(rig.After, rig.Router.FocusedControl);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftTab_FromAFocusedRowOfANonEditableGrid_MovesToThePreviousStop(bool gridLocked)
    {
        var rig = Wire(gridLocked ? EditableGrid(gridReadOnly: true) : ReadOnlyColumnsGrid());
        rig.Router.SetFocus(rig.Grid, focusVisible: true);
        rig.Grid.FocusCell(0, 0);

        InputState.KeyDownOverrideForTest = key => key == 0x10; // VK_SHIFT
        try
        {
            Assert.True(rig.Router.HandleTabKey(ctrl: false, shift: true));
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }

        Assert.Same(rig.Before, rig.Router.FocusedControl);
    }

    [Fact]
    public void Tab_FromAFocusedCellOfAnEditableGrid_MovesToTheNextEditableCell()
    {
        var rig = Wire(EditableGrid());
        rig.Router.SetFocus(rig.Grid, focusVisible: true);
        rig.Grid.FocusCell(0, 0);
        InputState.KeyDownOverrideForTest = _ => false;

        Assert.True(rig.Router.HandleTabKey(ctrl: false, shift: false));

        // Label (col 1) is not editable, so Tab skips it to Name on the next row and opens its editor.
        Assert.Equal((1, 0), rig.Grid.EditingCellForTest);
        Assert.NotSame(rig.After, rig.Router.FocusedControl);
    }
}
