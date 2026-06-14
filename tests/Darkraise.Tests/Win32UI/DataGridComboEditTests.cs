namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridComboEditTests
{
    public DataGridComboEditTests() => ThemeManager.Initialize();

    private sealed class Task
    {
        public string Title { get; set; } = "";
        public string Status { get; set; } = "Open";
    }

    private static readonly string[] Statuses = ["Open", "Active", "Done"];

    private static DataGrid MakeComboGrid(out List<Task> rows)
    {
        rows = new List<Task>
        {
            new() { Title = "A", Status = "Open" },
            new() { Title = "B", Status = "Done" },
        };
        var grid = new DataGrid { Width = 320, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Task>("Title", t => t.Title, (t, v) => t.Title = v));
        grid.Columns.Add(DataGridColumn.Combo<Task, string>("Status", t => t.Status, (t, v) => t.Status = v, Statuses));
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void ComboFactory_WiresOptionsLabelAndDisplay()
    {
        var t = new Task { Status = "Active" };
        var col = DataGridColumn.Combo<Task, string>("Status", x => x.Status, (x, v) => x.Status = v, Statuses);

        Assert.Equal(EditorKind.Combo, col.Editor);
        Assert.True(col.Editable);
        Assert.NotNull(col.ComboOptions);
        Assert.Equal(3, col.ComboOptions!.Count);
        Assert.Equal("Active", col.ValueGetter!(t));
        Assert.Equal("Active", col.GetEditValue!(t));
        col.SetValue!(t, "Done");
        Assert.Equal("Done", t.Status);
    }

    [Fact]
    public void Combo_CurrentIndex_MatchesBoundValue()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsComboOpenForTest);
        Assert.Equal(new[] { "Open", "Active", "Done" }, grid.ComboOptionLabelsForTest);
        Assert.Equal(0, grid.ComboSelectedIndexForTest);
    }

    [Fact]
    public void Combo_SelectOption_CommitsValue_AndCloses()
    {
        var grid = MakeComboGrid(out var rows);
        object? edited = null;
        grid.CellEdited += (_, e) => edited = e.NewValue;

        grid.BeginEditForTest(0, 1);
        grid.ActivateComboOptionForTest(2); // "Done"

        Assert.Equal("Done", rows[0].Status);
        Assert.Equal("Done", edited);
        Assert.False(grid.IsComboOpenForTest);
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void Combo_SelectSameOption_NoWrite_NoEvent()
    {
        var grid = MakeComboGrid(out var rows);
        bool edited = false;
        grid.CellEdited += (_, _) => edited = true;

        grid.BeginEditForTest(1, 1); // Status="Done" (index 2)
        grid.ActivateComboOptionForTest(2);

        Assert.False(edited);
        Assert.Equal("Done", rows[1].Status);
        Assert.False(grid.IsComboOpenForTest);
    }

    [Fact]
    public void Combo_Veto_KeepsValue_AndStaysOpen()
    {
        var grid = MakeComboGrid(out var rows);
        grid.CellEditCommitting += (_, e) => e.Cancel = true;

        grid.BeginEditForTest(0, 1);
        grid.ActivateComboOptionForTest(2);

        Assert.Equal("Open", rows[0].Status);
        Assert.True(grid.IsComboOpenForTest);
    }

    [Fact]
    public void Combo_Escape_Cancels_NoWrite()
    {
        var grid = MakeComboGrid(out var rows);
        grid.BeginEditForTest(0, 1);
        grid.PressKeyForTest(0x1B);
        Assert.False(grid.IsComboOpenForTest);
        Assert.Equal("Open", rows[0].Status);
    }

    [Fact]
    public void Combo_CancelsOnSort()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsComboOpenForTest);
        grid.SortColumnForTest(0, SortDirection.Ascending);
        Assert.False(grid.IsComboOpenForTest);
    }
}
