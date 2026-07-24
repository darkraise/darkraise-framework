namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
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

    [Fact]
    public void Combo_BuildsListBox_WithOptionLabels_AndCurrentSelection()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(1, 1); // row 1 Status="Done"

        var list = grid.ComboListForTest;
        Assert.NotNull(list);
        Assert.Equal(new[] { "Open", "Active", "Done" }, list!.Items.ToArray());
        Assert.Equal(2, list.SelectedIndex); // "Done"
    }

    [Fact]
    public void Combo_ListItemActivated_CommitsThatOption()
    {
        var grid = MakeComboGrid(out var rows);
        grid.BeginEditForTest(0, 1); // "Open"

        var list = grid.ComboListForTest!;
        list.ItemActivatedForTest(1); // simulate activating "Active"

        Assert.Equal("Active", rows[0].Status);
        Assert.False(grid.IsComboOpenForTest);
    }

    [Fact]
    public void Combo_ArrowKeys_MoveHighlight_EnterCommits()
    {
        var grid = MakeComboGrid(out var rows);
        grid.BeginEditForTest(0, 1); // "Open" (index 0)

        grid.PressKeyForTest(0x28); // Down → "Active"
        Assert.Equal(1, grid.ComboListForTest!.SelectedIndex);
        grid.PressKeyForTest(0x28); // Down → "Done"
        Assert.Equal(2, grid.ComboListForTest!.SelectedIndex);
        grid.PressKeyForTest(0x26); // Up → "Active"
        Assert.Equal(1, grid.ComboListForTest!.SelectedIndex);

        grid.PressKeyForTest(0x0D); // Enter commits the highlighted option
        Assert.Equal("Active", rows[0].Status);
        Assert.False(grid.IsComboOpenForTest);
    }

    [Fact]
    public void Combo_ArrowKeys_DoNotNavigateGridBehindDropdown()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(0, 1); // combo open on row 0
        grid.PressKeyForTest(0x28); // Down — moves the dropdown highlight, NOT the grid focus
        Assert.True(grid.IsComboOpenForTest);
        Assert.Equal((0, 1), grid.FocusedCellForTest); // grid focus did not move to row 1
    }

    [Fact]
    public void Combo_SingleClickAnotherCell_DismissesDropdown()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(0, 1); // open the Status dropdown on row 0
        Assert.True(grid.IsComboOpenForTest);

        // Click the Title cell (column 0) of row 1: bw=1, header=36, row1 midpoint = 1+36+36+18 = 91
        grid.OnMouseDown(MouseButton.Left, 40, 91);

        Assert.False(grid.IsComboOpenForTest); // the dropdown was dismissed
    }

    [Fact]
    public void Combo_LostFocus_DismissesDropdown()
    {
        var grid = MakeComboGrid(out var rows);
        grid.BeginEditForTest(0, 1);
        Assert.True(grid.IsComboOpenForTest);

        grid.LostFocusForTest();

        Assert.False(grid.IsComboOpenForTest);
        Assert.Equal("Open", rows[0].Status); // dismiss is a cancel — no write
    }

    [Fact]
    public void Combo_BeginEditAnotherCell_DismissesPriorDropdown()
    {
        var grid = MakeComboGrid(out _);
        grid.BeginEditForTest(0, 1); // dropdown open on row 0
        grid.BeginEditForTest(1, 1); // begin editing the Status cell on row 1
        // The prior dropdown was dismissed; a fresh one opened for the new cell.
        Assert.True(grid.IsComboOpenForTest);
    }

    // ── Rest-face: a Combo column reads as a combo before it is ever opened ──

    [Fact]
    public void Combo_PaintsDefaultTriggerFace_AtRest()
    {
        var grid = MakeComboGrid(out var rows);
        var tokens = ThemeManager.Current;

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 318, 198));

        // (a) the bordered trigger outline (RecordingDrawingContext's DrawRoundedRect fake does not
        // capture the radius argument, so only the op + border color are checked here)
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Border);
        // (b) the down-chevron, stroked via IconPainter
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
        // (c) the current option's label text — DisplayPaint replaces the default text render, so
        // the combo's own painter must still draw it or the cell would go blank.
        Assert.Contains(ctx.Texts, t => t.Text == rows[0].Status);
        Assert.Contains(ctx.Texts, t => t.Text == rows[1].Status);
    }

    [Fact]
    public void Combo_WithDisplay_OverridesTheDefaultTriggerFace()
    {
        // WithDisplay is called AFTER Combo(...), so it must win outright — no trigger chrome at all.
        var grid = new DataGrid { Width = 320, Height = 200 };
        grid.Columns.Add(
            DataGridColumn
                .Combo<Task, string>("Status", t => t.Status, (t, v) => t.Status = v, Statuses)
                .WithDisplay(c => c.Context.FillEllipse(c.Bounds.X + 2, c.Bounds.Y + 2, 10, 10, c.Tokens.Primary.Base))
        );
        grid.ItemsSource = new List<Task> { new() { Status = "Open" } };

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 318, 198));

        Assert.Contains(ctx.Rects, r => r.Op == "FillEllipse");
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect");
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath");
    }
}
