namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCellEditingTests
{
    public DataGridCellEditingTests() => ThemeManager.Initialize();

    private sealed class Person
    {
        public string Name { get; set; } = "";
        public double Age { get; set; }
    }

    [Fact]
    public void Column_IsEditable_OnlyWithKindAndSetter()
    {
        var readOnly = new DataGridColumn { Header = "Name", ValueGetter = o => ((Person)o!).Name };
        Assert.False(readOnly.Editable);

        var noSetter = new DataGridColumn
        {
            Header = "Name",
            Editor = EditorKind.Text,
            ValueGetter = o => ((Person)o!).Name,
        };
        Assert.False(noSetter.Editable);

        var editable = new DataGridColumn
        {
            Header = "Name",
            Editor = EditorKind.Text,
            ValueGetter = o => ((Person)o!).Name,
            GetEditValue = o => ((Person)o!).Name,
            SetValue = (o, v) => ((Person)o!).Name = (string)v!,
        };
        Assert.True(editable.Editable);

        editable.TemplateFactory = _ => new Label();
        Assert.False(editable.Editable); // template columns are never editable
    }

    [Fact]
    public void TextFactory_WiresGetterSetterAndKind()
    {
        var p = new Person { Name = "Ada" };
        var col = DataGridColumn.Text<Person>("Name", x => x.Name, (x, v) => x.Name = v);

        Assert.Equal("Name", col.Header);
        Assert.Equal(EditorKind.Text, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal("Ada", col.ValueGetter!(p));
        Assert.Equal("Ada", col.GetEditValue!(p));

        col.SetValue!(p, "Grace");
        Assert.Equal("Grace", p.Name);
    }

    [Fact]
    public void CellEditEventArgs_CarriesValuesAndVeto()
    {
        var p = new Person { Name = "Ada" };
        var args = new DataGridCellEditEventArgs(2, 0, new DataGridColumn { Header = "Name" }, p, "Ada", "Grace");

        Assert.Equal(2, args.RowIndex);
        Assert.Equal(0, args.ColumnIndex);
        Assert.Same(p, args.Item);
        Assert.Equal("Ada", args.OldValue);
        Assert.Equal("Grace", args.NewValue);
        Assert.False(args.Cancel);

        args.Cancel = true;
        Assert.True(args.Cancel);
    }

    private static DataGrid MakeEditableGrid(out List<Person> people)
    {
        people = new List<Person>
        {
            new() { Name = "Ada", Age = 36 },
            new() { Name = "Grace", Age = 45 },
            new() { Name = "Linus", Age = 54 },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Person>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Age",
                Flex = 1,
                ValueGetter = o => ((Person)o!).Age.ToString("0"),
            }
        ); // a non-editable column, to test skip-on-Tab
        grid.ItemsSource = people;
        return grid;
    }

    [Fact]
    public void Navigation_StartsAtFirstCell_AndClamps()
    {
        var grid = MakeEditableGrid(out _);
        Assert.Null(grid.FocusedCellForTest);

        grid.MoveFocusForTest(0, 0); // first nav lands on (0,0)
        Assert.Equal((0, 0), grid.FocusedCellForTest);

        grid.MoveFocusForTest(-1, -1); // cannot go above/left of the grid
        Assert.Equal((0, 0), grid.FocusedCellForTest);

        grid.MoveFocusForTest(0, 1); // right one column
        Assert.Equal((0, 1), grid.FocusedCellForTest);

        grid.MoveFocusForTest(0, 1); // cannot pass the last column
        Assert.Equal((0, 1), grid.FocusedCellForTest);

        grid.MoveFocusForTest(99, 0); // clamps to the last row
        Assert.Equal((2, 1), grid.FocusedCellForTest);
    }

    [Fact]
    public void FocusingCell_SelectsItsSourceRow()
    {
        var grid = MakeEditableGrid(out _);
        grid.SortColumnForTest(0, SortDirection.Descending); // display order now Linus, Grace, Ada
        grid.SetFocusedCellForTest(0, 0); // top display row
        Assert.Equal("Linus", grid.SelectedItem is Person p ? p.Name : null);
    }

    [Fact]
    public void FocusOutline_PaintsInForeground()
    {
        var grid = MakeEditableGrid(out _);
        grid.SetFocusedCellForTest(1, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        // The focus outline is a stroked rounded rect inside the data area. The recorder
        // emits "DrawRoundedRect" for ctx.DrawRoundedRect and stores its 1.5f thickness.
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Thickness == 1.5f && r.Y > 1 + grid.HeaderHeight && r.Y < 1 + 198
        );
    }

    [Fact]
    public void DoubleClick_OnEditableCell_BeginsEdit()
    {
        var grid = MakeEditableGrid(out _);
        grid.DoubleClickForTest(0, 0); // Name column is editable
        Assert.True(grid.IsEditingForTest);
        Assert.Equal((0, 0), grid.EditingCellForTest);
    }

    [Fact]
    public void DoubleClick_OnReadOnlyCell_DoesNotEdit()
    {
        var grid = MakeEditableGrid(out _);
        grid.DoubleClickForTest(0, 1); // Age column has no SetValue
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void F2_OnFocusedEditableCell_BeginsEdit()
    {
        var grid = MakeEditableGrid(out _);
        grid.SetFocusedCellForTest(1, 0);
        grid.PressKeyForTest(0x71); // VK_F2
        Assert.True(grid.IsEditingForTest);
        Assert.Equal((1, 0), grid.EditingCellForTest);
    }

    [Fact]
    public void Enter_OnReadOnlyCell_DoesNotEdit()
    {
        var grid = MakeEditableGrid(out _);
        grid.SetFocusedCellForTest(0, 1); // Age, read-only
        grid.PressKeyForTest(0x0D); // VK_RETURN
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void WantsTabKey_OnlyWhenFocusedOrEditing()
    {
        var grid = MakeEditableGrid(out _);
        Assert.False(grid.WantsTabKeyForTest);
        grid.SetFocusedCellForTest(0, 0);
        Assert.True(grid.WantsTabKeyForTest);
    }

    [Fact]
    public void TextEdit_TypeAndCommit_WritesValueAndFiresEdited()
    {
        var grid = MakeEditableGrid(out var people);
        DataGridCellEditEventArgs? edited = null;
        grid.CellEdited += (_, e) => edited = e;

        grid.BeginEditForTest(0, 0);
        Assert.Equal("Ada", grid.EditorTextForTest);

        // Replace "Ada" with "Ed": backspace x3, then type.
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('E');
        grid.TypeCharForTest('d');
        Assert.Equal("Ed", grid.EditorTextForTest);

        grid.PressKeyForTest(0x0D); // VK_RETURN commits
        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Ed", people[0].Name);
        Assert.NotNull(edited);
        Assert.Equal("Ed", edited!.NewValue);
        Assert.Equal(0, edited.RowIndex); // source index
    }

    [Fact]
    public void TextEdit_Escape_CancelsWithoutWriting()
    {
        var grid = MakeEditableGrid(out var people);
        bool editedFired = false;
        grid.CellEdited += (_, _) => editedFired = true;

        grid.BeginEditForTest(0, 0);
        grid.TypeCharForTest('X');
        grid.PressKeyForTest(0x1B); // VK_ESCAPE

        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Ada", people[0].Name); // unchanged
        Assert.False(editedFired);
    }

    [Fact]
    public void TextEdit_Committing_Veto_KeepsEditorOpen()
    {
        var grid = MakeEditableGrid(out var people);
        grid.CellEditCommitting += (_, e) =>
        {
            if ((string?)e.NewValue == "bad")
                e.Cancel = true;
        };

        grid.BeginEditForTest(0, 0);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('b');
        grid.TypeCharForTest('a');
        grid.TypeCharForTest('d');
        grid.PressKeyForTest(0x0D);

        Assert.True(grid.IsEditingForTest); // veto kept it open
        Assert.Equal("Ada", people[0].Name); // not written
    }

    [Fact]
    public void TextEdit_NoChange_ClosesWithoutFiringEdited()
    {
        var grid = MakeEditableGrid(out _);
        bool committingFired = false,
            editedFired = false;
        grid.CellEditCommitting += (_, _) => committingFired = true;
        grid.CellEdited += (_, _) => editedFired = true;

        grid.BeginEditForTest(0, 0); // seeded "Ada", unchanged
        grid.PressKeyForTest(0x0D);

        Assert.False(grid.IsEditingForTest);
        Assert.False(committingFired);
        Assert.False(editedFired);
    }

    [Fact]
    public void TextEdit_CommitsToSourceItem_WhenSorted()
    {
        var grid = MakeEditableGrid(out var people);
        grid.SortColumnForTest(0, SortDirection.Descending); // display: Linus, Grace, Ada
        grid.BeginEditForTest(0, 0); // top display row == source "Linus"
        Assert.Equal("Linus", grid.EditorTextForTest);

        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('x');
        grid.PressKeyForTest(0x0D);

        Assert.Equal("Linux", people[2].Name); // Linus was source index 2
    }

    [Fact]
    public void EditorBox_PaintsWhileEditing()
    {
        var grid = MakeEditableGrid(out _);
        grid.BeginEditForTest(1, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        // The editor draws a filled background box plus a caret bar (a thin filled rect).
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Y > 1 + grid.HeaderHeight);
        Assert.True(grid.EditorCaretVisibleForTest);
    }

    [Fact]
    public void SingleClick_OtherCell_CommitsActiveEdit()
    {
        var grid = MakeEditableGrid(out var people);
        grid.BeginEditForTest(0, 0);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('E');
        grid.TypeCharForTest('d');

        // A single left-click on a different cell commits the open editor (Excel-like).
        // Row 1's vertical mid-point: border(1) + header + one row + a few px.
        grid.OnMouseDown(MouseButton.Left, 50, 1 + grid.HeaderHeight + grid.RowHeight + 5);

        Assert.False(grid.IsEditingForTest);
        Assert.Equal((1, 0), grid.FocusedCellForTest);
        Assert.Equal("Ed", people[0].Name);
    }

    [Fact]
    public void SingleClick_OtherCell_Veto_KeepsEditorAndFocus()
    {
        var grid = MakeEditableGrid(out _);
        grid.CellEditCommitting += (_, e) => e.Cancel = true;
        grid.BeginEditForTest(0, 0);
        grid.TypeCharForTest('Z'); // a change, so the commit actually runs (not a no-op close)

        grid.OnMouseDown(MouseButton.Left, 50, 1 + grid.HeaderHeight + grid.RowHeight + 5);

        Assert.True(grid.IsEditingForTest); // veto kept it open
        Assert.Equal((0, 0), grid.FocusedCellForTest); // focus did not move
    }

    [Fact]
    public void ArrowKeysDuringEdit_DoNotMoveSelectedIndex()
    {
        var grid = MakeEditableGrid(out _);
        grid.SetFocusedCellForTest(1, 0);
        grid.BeginEditForTest(1, 0);
        int before = grid.SelectedIndex;

        // While editing, OnKeyDown routes to the editor; navigation is frozen.
        foreach (int vk in new[] { 0x28, 0x26, 0x25, 0x27, 0x24, 0x23 }) // Down/Up/Left/Right/Home/End
            grid.PressKeyForTest(vk);

        Assert.True(grid.IsEditingForTest);
        Assert.Equal(before, grid.SelectedIndex); // AC-ICELL-02: selection frozen during edit
    }

    [Fact]
    public void EditingCell_TextIsNotDoubleDrawn()
    {
        var grid = MakeEditableGrid(out _);
        Assert.True(grid.DrawsCellTextForTest(0, 0)); // normally the cell paints its own text
        grid.BeginEditForTest(0, 0);
        Assert.False(grid.DrawsCellTextForTest(0, 0)); // AC-TEXT-06: editing cell's text is suppressed
        Assert.True(grid.DrawsCellTextForTest(1, 0)); // other cells still paint
    }

    [Fact]
    public void Sort_CancelsActiveEdit()
    {
        var grid = MakeEditableGrid(out var people);
        grid.BeginEditForTest(0, 0);
        grid.TypeCharForTest('X');
        grid.SortColumnForTest(0, SortDirection.Ascending);
        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Ada", people[0].Name); // the in-flight change was discarded
    }

    [Fact]
    public void Scroll_CancelsActiveEdit()
    {
        var people = new List<Person>();
        for (int i = 0; i < 40; i++)
            people.Add(new Person { Name = $"P{i}", Age = i });
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<Person>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.ItemsSource = people;

        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsEditingForTest);
        ((IScrollable)grid).HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false);
        Assert.False(grid.IsEditingForTest);
    }

    [Fact]
    public void ReplacingItemsSource_CancelsActiveEdit()
    {
        var grid = MakeEditableGrid(out _);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsEditingForTest);
        grid.ItemsSource = new List<Person> { new() { Name = "New" } };
        Assert.False(grid.IsEditingForTest);
        Assert.Null(grid.FocusedCellForTest);
    }

    [Fact]
    public void LostFocus_CommitsActiveEdit()
    {
        var grid = MakeEditableGrid(out var people);
        grid.BeginEditForTest(0, 0);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.PressKeyForTest(0x08);
        grid.TypeCharForTest('E');
        grid.TypeCharForTest('d');
        grid.LostFocusForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Ed", people[0].Name); // committed, not cancelled
    }

    [Fact]
    public void RightClick_DuringEdit_DoesNotCorruptSession()
    {
        var grid = MakeEditableGrid(out _);
        grid.BeginEditForTest(0, 0);
        grid.OnMouseDown(MouseButton.Right, 150, 1 + grid.HeaderHeight + 5); // a data row
        // Either policy (commit or keep) is acceptable; what must hold is a consistent state.
        Assert.True(grid.IsEditingForTest == (grid.EditingCellForTest is not null));
    }
}
