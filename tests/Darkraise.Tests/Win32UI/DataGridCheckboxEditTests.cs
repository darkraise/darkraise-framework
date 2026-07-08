namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCheckboxEditTests
{
    public DataGridCheckboxEditTests() => ThemeManager.Initialize();

    private sealed class Todo
    {
        public string Title { get; set; } = "";
        public bool Done { get; set; }
    }

    private static DataGrid MakeCheckboxGrid(out List<Todo> rows)
    {
        rows = new List<Todo>
        {
            new() { Title = "A", Done = false },
            new() { Title = "B", Done = true },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Todo>("Title", t => t.Title, (t, v) => t.Title = v));
        grid.Columns.Add(DataGridColumn.Checkbox<Todo>("Done", t => t.Done, (t, v) => t.Done = v));
        grid.ItemsSource = rows;
        return grid;
    }

    [Fact]
    public void CheckboxFactory_WiresBoolGetterSetter_FixedWidth()
    {
        var t = new Todo { Done = false };
        var col = DataGridColumn.Checkbox<Todo>("Done", x => x.Done, (x, v) => x.Done = v);

        Assert.Equal("Done", col.Header);
        Assert.Equal(EditorKind.Checkbox, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal(0, col.Flex); // fixed-width, not flex
        Assert.True(col.Width > 0);
        Assert.Equal(false, col.GetEditValue!(t)); // boxed bool
        col.SetValue!(t, true);
        Assert.True(t.Done);
    }

    [Fact]
    public void BeginEdit_OnCheckbox_TogglesImmediately_NoEditorSession()
    {
        var grid = MakeCheckboxGrid(out var rows);
        object? edited = null;
        grid.CellEdited += (_, e) => edited = e.NewValue;

        grid.BeginEditForTest(0, 1); // row 0, Done column (false → true)

        Assert.False(grid.IsEditingForTest); // no modal editor opened
        Assert.True(rows[0].Done); // flipped
        Assert.Equal(true, edited); // CellEdited carries the new bool
        Assert.Equal((0, 1), grid.FocusedCellForTest); // cell is focused
    }

    [Fact]
    public void SpaceKey_TogglesFocusedCheckbox()
    {
        var grid = MakeCheckboxGrid(out var rows);
        grid.SetFocusedCellForTest(1, 1); // row 1, Done (true)
        grid.PressKeyForTest(0x20); // VK_SPACE
        Assert.False(rows[1].Done); // true → false
    }

    [Fact]
    public void EnterKey_TogglesFocusedCheckbox()
    {
        var grid = MakeCheckboxGrid(out var rows);
        grid.SetFocusedCellForTest(0, 1);
        grid.PressKeyForTest(0x0D); // VK_RETURN
        Assert.True(rows[0].Done);
    }

    [Fact]
    public void Checkbox_Veto_KeepsValue()
    {
        var grid = MakeCheckboxGrid(out var rows);
        grid.CellEditCommitting += (_, e) => e.Cancel = true;
        grid.BeginEditForTest(0, 1);
        Assert.False(rows[0].Done); // veto → unchanged
    }

    [Fact]
    public void SpaceKey_OnTextCell_DoesNotToggleOrEdit()
    {
        var grid = MakeCheckboxGrid(out var rows);
        grid.SetFocusedCellForTest(0, 0); // Title (Text)
        grid.PressKeyForTest(0x20); // Space on a Text cell
        Assert.False(grid.IsEditingForTest); // Space is not a Text begin-edit trigger
        Assert.Equal("A", rows[0].Title); // unchanged
    }

    [Fact]
    public void CheckboxGlyph_Paints_CheckedAndUnchecked()
    {
        var grid = MakeCheckboxGrid(out _); // row 0 Done=false, row 1 Done=true

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(1, 1, 298, 198));

        // Checked row (Done=true) fills the box with the primary accent.
        var accent = ThemeManager.Current.Primary.Base;
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRoundedRect" && r.Color.R == accent.R && r.Color.G == accent.G && r.Color.B == accent.B
        );
        // The checkmark strokes with the accent contrast foreground. Column/header separators are
        // also DrawLine but use Tokens.Border (gray), so filtering on the mark color is what proves
        // the checkmark actually drew (a bare r.Op == "DrawLine" check is a false positive — the
        // separators satisfy it).
        var mark = ThemeManager.Current.Primary.Foreground;
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color.R == mark.R && r.Color.G == mark.G && r.Color.B == mark.B);
        // Unchecked row draws the bordered empty box.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
    }

    [Fact]
    public void SingleClick_OnGlyph_Toggles()
    {
        var grid = MakeCheckboxGrid(out var rows);
        // Title is flex, Done is fixed Width=80; grid Width=300, BorderWidth=1 → ContentWidth=298,
        // colWidths=[218,80], so Done's left edge = 1 + 218 = 219; glyph at 219 + CellPaddingH(8), ~16px wide.
        int doneLeft = 1 + (300 - 2 - 80); // = 219
        int glyphX = doneLeft + 8 + 8; // CellPaddingH + half the 16px glyph = inside the glyph
        int rowY = 1 + grid.HeaderHeight + grid.RowHeight / 2; // mid of display row 0
        grid.OnMouseDown(MouseButton.Left, glyphX, rowY);

        Assert.True(rows[0].Done); // false → true
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void SingleClick_OffGlyph_OnlyFocuses_NoToggle()
    {
        var grid = MakeCheckboxGrid(out var rows);
        int rowY = 1 + grid.HeaderHeight + grid.RowHeight / 2;
        grid.OnMouseDown(MouseButton.Left, 40, rowY); // click the Title cell (column 0), far from the Done glyph

        Assert.False(rows[0].Done); // unchanged — Title click does not toggle Done
        Assert.Equal((0, 0), grid.FocusedCellForTest);
    }
}
