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

    // ── DataGrid-3: a Combo cell opens on a single press, not a double-click ──
    //
    // Coordinates reuse MakeComboGrid's geometry, already established above by
    // Combo_SingleClickAnotherCell_DismissesDropdown: bw=1, HeaderHeight=RowHeight=36 (defaults),
    // ContentWidth = 320 - 2*1 = 318, two Flex=1 columns split it evenly into colWidths=[159,159]
    // (see the T-4.7 pin comment on Combo_TriggerFace_InsetsVerticallyBySpacingXs above for the same
    // derivation). Status is column 1, spanning x in [1+159, 1+159+159) = [160, 319) — x=200 lands
    // inside it. Row 0 midpoint y = 1 + 36 + 18 = 55; row 1 midpoint y = 1 + 36 + 36 + 18 = 91 (the
    // same y already used for row 1 above).

    [Fact]
    public void SingleClick_OnEditableComboCell_OpensDropdown()
    {
        var grid = MakeComboGrid(out _);
        grid.OnMouseDown(MouseButton.Left, 200, 55); // Status cell, row 0

        Assert.True(grid.IsComboOpenForTest); // opens on the single press, no double-click needed
        Assert.Equal((0, 1), grid.FocusedCellForTest); // selection/focus still updates on the same press
        Assert.Equal(0, grid.SelectedIndex);
    }

    [Fact]
    public void SingleClick_OnReadOnlyComboCell_DoesNotOpen()
    {
        var grid = MakeComboGrid(out _);
        grid.Columns[1].IsReadOnly = true; // locks the Status column only (CanEditColumn gate)
        grid.OnMouseDown(MouseButton.Left, 200, 55);

        Assert.False(grid.IsComboOpenForTest);
    }

    [Fact]
    public void SingleClick_OnAlreadyOpenComboCell_ClosesWithoutReopening()
    {
        var grid = MakeComboGrid(out _);
        grid.OnMouseDown(MouseButton.Left, 200, 55); // first press: opens
        Assert.True(grid.IsComboOpenForTest);

        // Second press on the SAME cell: CancelOverlayEditors() (which runs on every left press)
        // dismisses the open dropdown. The re-entry guard must stop it from reopening on this same
        // press — otherwise the click meant to close it would instead flicker or reopen it.
        grid.OnMouseDown(MouseButton.Left, 200, 55);

        Assert.False(grid.IsComboOpenForTest); // dismissed, not cancel-then-reopen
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

        // (a) the bordered trigger outline (only the op + border color are checked here — the
        // exact radius is out of scope for this test)
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == tokens.Border);
        // (b) the down-chevron, stroked via IconPainter
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
        // (c) the current option's label text — DisplayPaint replaces the default text render, so
        // the combo's own painter must still draw it or the cell would go blank.
        Assert.Contains(ctx.Texts, t => t.Text == rows[0].Status);
        Assert.Contains(ctx.Texts, t => t.Text == rows[1].Status);
    }

    // DataGrid-2: the trigger box used to fill the row edge to edge vertically. It now insets top
    // and bottom by SpacingXs so it reads as a floating control instead of a cramped full-height
    // block. All numbers below are derived by hand, not by calling the painter or ThemeManager:
    //
    //   MakeComboGrid(): DataGrid { Width = 320, Height = 200 }, RowHeight/HeaderHeight default 36,
    //   BorderWidth defaults to 1. PaintContentForTest(ctx, Rectangle(1, 1, 318, 198)) makes
    //   originX = originY = 1, so dataAreaTop = 1 + 36 = 37; row 0's rowY = 37, row 1's = 37 + 36 = 73.
    //   Two Flex=1 columns split contentArea.Width (318) evenly: 318 * 1/2 = 159 each, no remainder.
    //   Status (Combo) is column 1: faceX = originX(1) + colWidths[0](159) + CellPaddingH = 160 + 12 = 172
    //   (CellPaddingH defaults to Tokens.SpacingMd = 12 at Comfortable density);
    //   faceW = colWidths[1](159) - 2 * 12 = 135. Neither changes with this fix — only the vertical
    //   geometry does.
    //
    //   SpacingXs = 4 at Comfortable density. faceY = rowY + 4, faceH = RowHeight(36) - 2*4 = 28.
    //   Row 0: faceY = 37 + 4 = 41.  Row 1: faceY = 73 + 4 = 77.
    [Fact]
    public void Combo_TriggerFace_InsetsVerticallyBySpacingXs()
    {
        var grid = MakeComboGrid(out _);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 318, 198));

        var faces = ctx.Rects.Where(r => r.Op == "DrawRoundedRect").ToList();
        Assert.Equal(2, faces.Count); // one trigger box per row

        Assert.Equal((172f, 41f, 135f, 28f), (faces[0].X, faces[0].Y, faces[0].W, faces[0].H)); // row 0
        Assert.Equal((172f, 77f, 135f, 28f), (faces[1].X, faces[1].Y, faces[1].W, faces[1].H)); // row 1
    }

    // The chevron and label stay centred in the shorter box. Two different mechanisms are pinned here:
    //
    //   Text: DrawText receives the face's y/h DIRECTLY (vAlign centers WITHIN that box), so its
    //   recorded Y/H must equal row 0's new face geometry (41, 28) — this assertion goes red under
    //   the same "drop the inset" perturbation as the border pin above.
    //
    //   Chevron: iconY = faceY + (faceH - 16) / 2. A SYMMETRIC top/bottom inset never moves a box's
    //   vertical CENTER (old center = 37 + 36/2 = 55; new center = 41 + 28/2 = 55 — identical), so
    //   iconY is 41 + (28-16)/2 = 47 both before and after this fix — by construction, not by accident.
    //   ChevronDown's path "M6 9l 6 6 6-6" has viewBox bounds x:[6,18] y:[9,15]; scaled to a 16px icon
    //   (scale 16/24) that is x:[4,12] y:[6,10] relative to the icon's own origin, so the recorded
    //   StrokePath rect is (iconX+4, iconY+6, 8, 4) = (iconX+4, 53, 8, 4). This Y does NOT discriminate
    //   the inset — it is pinned to document the centering claim, not to catch a regression in it.
    [Fact]
    public void Combo_TriggerFace_ChevronAndLabelStayCenteredInTheInsetBox()
    {
        var grid = MakeComboGrid(out var rows);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 318, 198));

        var chevron = ctx.Rects.First(r => r.Op == "StrokePath"); // row 0's, painted first
        Assert.Equal(53f, chevron.Y);
        Assert.Equal(4f, chevron.H);

        var label = ctx.Texts.Single(t => t.Text == rows[0].Status);
        Assert.Equal(41f, label.Y);
        Assert.Equal(28f, label.H);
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
