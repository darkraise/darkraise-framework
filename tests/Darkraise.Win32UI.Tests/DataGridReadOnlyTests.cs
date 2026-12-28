namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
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

    private sealed class EveryKind
    {
        public string Name { get; set; } = "Ada";
        public double Amount { get; set; } = 1;
        public string Status { get; set; } = "Open";
        public DateTime Due { get; set; } = new(2026, 1, 15);
    }

    // One column per editor that stays open: text, number, dropdown, calendar.
    private static DataGrid MakeEveryKindGrid(out EveryKind row)
    {
        row = new EveryKind();
        var grid = new DataGrid { Width = 400, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<EveryKind>("Name", r => r.Name, (r, v) => r.Name = v));
        grid.Columns.Add(DataGridColumn.Number<EveryKind>("Amount", r => r.Amount, (r, v) => r.Amount = v));
        grid.Columns.Add(
            DataGridColumn.Combo<EveryKind, string>("Status", r => r.Status, (r, v) => r.Status = v, ["Open", "Done"])
        );
        grid.Columns.Add(DataGridColumn.Date<EveryKind>("Due", r => r.Due, (r, v) => r.Due = v));
        grid.ItemsSource = new List<EveryKind> { row };
        return grid;
    }

    private static bool HasOpenEditor(DataGrid grid) =>
        grid.IsEditingForTest || grid.IsComboOpenForTest || grid.IsDateOpenForTest;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SettingColumnReadOnly_WhileItsEditorIsOpen_ClosesThatEditorOnly(int edited)
    {
        var grid = MakeEveryKindGrid(out _);
        int before = (edited + 1) % grid.Columns.Count;
        grid.BeginEditForTest(0, before);
        grid.BeginEditForTest(0, edited);
        Assert.True(HasOpenEditor(grid));

        grid.Columns[before].IsReadOnly = true;
        Assert.True(HasOpenEditor(grid));

        grid.Columns[edited].IsReadOnly = true;
        Assert.False(HasOpenEditor(grid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SettingColumnReadOnly_WithNoEditorOpen_RepaintsTheGridThatShowsIt(bool readOnly)
    {
        var grid = MakeEveryKindGrid(out _);
        var combo = grid.Columns[2];
        combo.IsReadOnly = !readOnly;
        grid.PaintContentForTest(new RecordingDrawingContext(), new Rectangle(0, 0, 400, 200));
        int repaints = grid.InvalidateCountForTest;

        combo.IsReadOnly = readOnly;
        Assert.Equal(repaints + 1, grid.InvalidateCountForTest);

        combo.IsReadOnly = readOnly;
        Assert.Equal(repaints + 1, grid.InvalidateCountForTest);
    }

    [Fact]
    public void SettingColumnReadOnly_WhileItsEditIsCommitted_StillWritesTheValue()
    {
        var grid = MakeEveryKindGrid(out var row);
        int edited = 0;
        grid.CellEditCommitting += (_, e) => e.Column.IsReadOnly = true;
        grid.CellEdited += (_, _) => edited++;

        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("Eve");
        grid.CommitEditForTest();
        grid.BeginEditForTest(0, 1);
        grid.SetEditorNumberForTest(2);
        grid.CommitEditForTest();
        grid.BeginEditForTest(0, 2);
        grid.ActivateComboOptionForTest(1);
        grid.BeginEditForTest(0, 3);
        grid.PickDateForTest(new DateTime(2026, 2, 1));

        Assert.Equal(("Eve", 2d, "Done", new DateTime(2026, 2, 1)), (row.Name, row.Amount, row.Status, row.Due));
        Assert.Equal(4, edited);
        Assert.False(HasOpenEditor(grid));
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

    // ── T-4.4: read-only checkbox/combo faces use the D8 muted ladder, not DisabledOpacity ──

    private static RecordingDrawingContext Paint(DataGrid grid)
    {
        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));
        return ctx;
    }

    [Fact]
    public void ReadOnlyCheckbox_Unchecked_UsesMutedBorder_NotAccentOrHover()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid(out _, gridReadOnly: true); // Grace (row 1) is unchecked
        var ctx = Paint(grid);

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.Color, t.Surface1) && ColorEq(r.BorderColor, t.BorderSubtle)
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.BorderColor, t.Border));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.BorderColor, t.BorderHover));
    }

    [Fact]
    public void ReadOnlyCheckbox_Checked_UsesMutedInk_NotAccentFill()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid(out _, gridReadOnly: true); // Ada (row 0) is checked
        var ctx = Paint(grid);

        // No solid-accent box fill for the checked state (that reads as "this is interactive").
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && ColorEq(r.Color, t.Primary.Base));
        // The check mark itself draws in ForegroundMuted rather than the accent's on-color foreground.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && ColorEq(r.Color, t.ForegroundMuted));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && ColorEq(r.Color, t.Primary.Foreground));
    }

    [Fact]
    public void ReadOnlyCheckbox_NeverPushesOpacity()
    {
        // D8: a per-cell glyph cannot ride the renderer's per-control DisabledOpacity layer — it must
        // substitute muted tokens directly rather than dimming through PushOpacity.
        var grid = MakeGrid(out _, gridReadOnly: true);
        var ctx = Paint(grid);
        Assert.Empty(ctx.OpacityPushes);
    }

    [Fact]
    public void EditableCheckbox_StaysFullInk_WhenGridIsReadOnlyFalse()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid(out _); // editable (gridReadOnly: false)
        var ctx = Paint(grid);

        // The editable (checked, row 0) box still fills the full accent — DataGridCheckboxHoverContrastTests
        // pins the unchecked-face hover contrast; this pins the checked face stays untouched here too.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && ColorEq(r.Color, t.Primary.Base));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && ColorEq(r.Color, t.Primary.Foreground));
    }

    [Fact]
    public void ColumnReadOnly_CheckboxColumnAlone_PaintsMutedFace()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid(out _); // grid-level editable
        grid.Columns[1].IsReadOnly = true; // lock only the checkbox column
        var ctx = Paint(grid);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder" && ColorEq(r.BorderColor, t.BorderSubtle));
    }

    private sealed class ComboRow
    {
        public string Status { get; set; } = "Open";
    }

    private static DataGrid MakeComboGrid(out DataGridColumn column, bool columnReadOnly, bool gridReadOnly = false)
    {
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            IsReadOnly = gridReadOnly,
        };
        var col = DataGridColumn.Combo<ComboRow, string>(
            "Status",
            r => r.Status,
            (r, v) => r.Status = v,
            new[] { "Open", "Done" }
        );
        col.IsReadOnly = columnReadOnly;
        grid.Columns.Add(col);
        grid.ItemsSource = new List<ComboRow> { new() };
        column = col;
        return grid;
    }

    [Fact]
    public void ReadOnlyCombo_DimsBorderAndChevron_KeepsLabelLegible()
    {
        var t = ThemeManager.Current;
        var grid = MakeComboGrid(out _, columnReadOnly: true);
        var ctx = Paint(grid);

        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.BorderSubtle));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.Border));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && ColorEq(r.Color, t.ForegroundSubtle));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && ColorEq(r.Color, t.ForegroundMuted));
        // The label text stays fully legible — only the chrome dims, per D8.
        Assert.Contains(ctx.Texts, x => x.Text == "Open" && ColorEq(x.Color, t.Foreground));
    }

    [Fact]
    public void EditableCombo_KeepsFullBorderAndChevronInk()
    {
        var t = ThemeManager.Current;
        var grid = MakeComboGrid(out _, columnReadOnly: false);
        var ctx = Paint(grid);

        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.Border));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && ColorEq(r.Color, t.ForegroundMuted));
    }

    [Fact]
    public void GridReadOnly_MutesComboFace_EvenWhenColumnItselfIsEditable()
    {
        // The combo column opts in (IsReadOnly = false, the Combo factory default) but the GRID locks
        // everything — the trigger face must mute the same way the checkbox does (DataGrid.CanEditColumn),
        // not just when the column itself is marked read-only.
        var t = ThemeManager.Current;
        var grid = MakeComboGrid(out _, columnReadOnly: false, gridReadOnly: true);
        var ctx = Paint(grid);

        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.BorderSubtle));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.Border));
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && ColorEq(r.Color, t.ForegroundSubtle));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && ColorEq(r.Color, t.ForegroundMuted));
    }

    private static bool ColorEq(Darkraise.Win32UI.Graphics.Color a, Darkraise.Win32UI.Graphics.Color b) =>
        a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;
}
