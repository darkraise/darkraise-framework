namespace Darkraise.Win32UI.Tests;

using System.Globalization;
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
            IsReadOnly = false,
            ValueGetter = o => ((Person)o!).Name,
        };
        Assert.False(noSetter.Editable);

        var fullyWired = new DataGridColumn
        {
            Header = "Name",
            Editor = EditorKind.Text,
            ValueGetter = o => ((Person)o!).Name,
            GetEditValue = o => ((Person)o!).Name,
            SetValue = (o, v) => ((Person)o!).Name = (string)v!,
        };
        Assert.False(fullyWired.Editable); // IsReadOnly defaults to true, so it must opt in

        fullyWired.IsReadOnly = false;
        Assert.True(fullyWired.Editable);

        fullyWired.CustomPaint = _ => { };
        Assert.False(fullyWired.Editable); // custom-painted columns are never editable
    }

    [Fact]
    public void Column_IsReadOnly_DefaultsTrue_FactoriesOptOut()
    {
        Assert.True(new DataGridColumn().IsReadOnly); // plain columns are read-only by default

        Assert.False(DataGridColumn.Text<Person>("Name", p => p.Name, (p, v) => p.Name = v).IsReadOnly);
        Assert.False(DataGridColumn.Number<Person>("Age", p => p.Age, (p, v) => p.Age = v).IsReadOnly);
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
                ValueGetter = o => ((Person)o!).Age.ToString("0", CultureInfo.InvariantCulture),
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
    public void SelectingCell_SelectsItsSourceRow()
    {
        var grid = MakeEditableGrid(out _);
        grid.SortColumnForTest(0, SortDirection.Descending); // display order now Linus, Grace, Ada
        grid.ApplySelectionForTest(0, 0); // select the top display row
        Assert.Equal("Linus", grid.SelectedItem is Person p ? p.Name : null);
    }

    [Fact]
    public void FocusOutline_PaintsInForeground()
    {
        var grid = MakeEditableGrid(out _);
        grid.SetFocusedCellForTest(1, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRectangle" && r.Thickness == 1f && r.Y > 1 + grid.HeaderHeight && r.Y < 1 + 198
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
    public void TextEdit_SetAndCommit_WritesValueAndFiresEdited()
    {
        var grid = MakeEditableGrid(out var people);
        DataGridCellEditEventArgs? edited = null;
        grid.CellEdited += (_, e) => edited = e;

        grid.BeginEditForTest(0, 0);
        Assert.Equal("Ada", grid.EditorTextForTest); // editor seeds from the bound value

        grid.SetEditorTextForTest("Ed");
        grid.CommitEditForTest();

        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Ed", people[0].Name);
        Assert.NotNull(edited);
        Assert.Equal("Ed", edited!.NewValue);
        Assert.Equal(0, edited.RowIndex); // source index
    }

    [Fact]
    public void BeginInlineEdit_QueuesCaretToEndSelection()
    {
        // Headless: the hosted TextBox never gets an OwnerWindow, so its native EDIT is never
        // created and Select's pending-apply state survives for the test to read.
        var grid = MakeEditableGrid(out var people);
        Assert.Equal(3, people[0].Name.Length); // "Ada" — the pin below is this length, twice over

        grid.BeginEditForTest(0, 0);

        Assert.Equal((3, 3), grid.InlineEditorForTest!.PendingSelectionForTest);
    }

    [Fact]
    public void TextEdit_Cancel_DoesNotWrite()
    {
        var grid = MakeEditableGrid(out var people);
        bool editedFired = false;
        grid.CellEdited += (_, _) => editedFired = true;

        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("Nope");
        grid.CancelEditForTest();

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
        grid.SetEditorTextForTest("bad");
        grid.CommitEditForTest();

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
        grid.CommitEditForTest();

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

        grid.SetEditorTextForTest("Linux");
        grid.CommitEditForTest();

        Assert.Equal("Linux", people[2].Name); // Linus was source index 2
    }

    [Fact]
    public void SingleClick_OnEditableTextCell_DoesNotBeginEdit()
    {
        // DataGrid-3 changed activation for Combo cells only; a Text cell must still require the
        // double-click gate in HandleCellMouseDown (regression pin).
        var grid = MakeEditableGrid(out _);
        int rowY = 1 + grid.HeaderHeight + grid.RowHeight / 2; // mid of display row 0
        grid.OnMouseDown(MouseButton.Left, 50, rowY); // Name cell (Text, editable)

        Assert.False(grid.IsEditingForTest); // a single click never opens a Text editor
        Assert.Equal((0, 0), grid.FocusedCellForTest); // selection/focus still updates on the press
    }

    [Fact]
    public void SingleClick_OtherCell_CommitsActiveEdit()
    {
        var grid = MakeEditableGrid(out var people);
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("Ed");

        // A single left-click on a different cell commits the open editor (Excel-like).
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
        grid.SetEditorTextForTest("Z"); // a change, so the commit actually runs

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

        // While editing, the hosted edit has OS focus; the grid swallows any keys it receives.
        foreach (int vk in new[] { 0x28, 0x26, 0x25, 0x27, 0x24, 0x23 }) // Down/Up/Left/Right/Home/End
            grid.PressKeyForTest(vk);

        Assert.True(grid.IsEditingForTest);
        Assert.Equal(before, grid.SelectedIndex); // selection frozen during edit
    }

    [Fact]
    public void Sort_CancelsActiveEdit()
    {
        var grid = MakeEditableGrid(out var people);
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("X");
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
    public void RightClickOutsideTheOpenEditor_RoutedThroughTheRouter_StillCommitsAndCloses()
    {
        // The editor's press forwarding is rect-scoped, not global: outside the open editor a
        // right-click still falls through to the grid's own cell path (selection + CellContextMenu),
        // and the router's post-dispatch click focus commits the session just as it did before that
        // branch existed. Replaces an assertion of the form `a == (b is not null)` where both sides
        // read the same _editing flag, so it held for every possible outcome.
        var (grid, router) = RoutedGrid(MakeSingleColumnGrid(36, out var people));
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("Z");

        var editor = grid.EditorHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Right, editor.X + editor.Width / 2, editor.Bottom + 10); // the row below

        Assert.False(grid.IsEditingForTest);
        Assert.Equal("Z", people[0].Name);
    }

    [Fact]
    public void ClickOutsideTextEditor_CommitsAndCloses()
    {
        var (grid, router) = RoutedGrid(MakeSingleColumnGrid(36, out var people));
        grid.BeginEditForTest(0, 0);
        grid.SetEditorTextForTest("X");

        var editor = grid.EditorHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, editor.X + editor.Width / 2, editor.Bottom + 10); // the row below

        Assert.False(grid.IsEditingForTest);
        Assert.Equal("X", people[0].Name); // Excel-style: click-away commits
    }

    [Fact]
    public void InlineEdit_RendersTheEditorsOwnBox_InForeground()
    {
        var grid = MakeSingleColumnGrid(36, out _);
        grid.BeginEditForTest(0, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        // Painted-path recipe: the hosted TextBox fills the cell rect verbatim and paints its own
        // RadiusMd themed box (SurfaceSunken fill inside a 1px border); the host adds no chrome of
        // its own, so the retired SurfaceRaised plate must not appear. Absolute geometry, never read
        // back off EditorRect: an expectation derived from the host moves with any regression that
        // shrank the editor, so it could never fail.
        var t = ThemeManager.Current;
        var fill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == t.SurfaceSunken);
        Assert.Equal((2, 38, 296, 34), ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H)); // (1,37,298,36) less the 1px border
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SurfaceRaised);
    }

    [Fact]
    public void InlineEdit_Closed_PaintsNoEditorBox()
    {
        var grid = MakeEditableGrid(out _);
        grid.BeginEditForTest(0, 0);
        grid.CancelEditForTest();

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SurfaceSunken);
    }

    /// <summary>
    /// Wires a grid onto a real <see cref="Window"/> + <see cref="InputRouter"/> so presses can be
    /// driven the way the framework actually delivers them. Inline-editor tests must go through the
    /// router rather than calling <c>OnMouseDown</c> directly: the router applies its own click
    /// focus AFTER the dispatch, and that step is where the editor's focus bugs live — a direct
    /// call skips it and the test passes vacuously.
    /// </summary>
    private static (DataGrid Grid, InputRouter Router) RoutedGrid(DataGrid grid)
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(grid);
        grid.IsVisualNode = true;
        grid.ArrangeOverride(new Rectangle(0, 0, grid.Width, grid.Height));
        return (grid, router);
    }

    /// <summary>A one-column grid whose single column spans the full content width.</summary>
    private static DataGrid MakeSingleColumnGrid(int rowHeight, out List<Person> people)
    {
        people = new List<Person>
        {
            new() { Name = "Ada" },
            new() { Name = "Grace" },
        };
        var grid = new DataGrid
        {
            Width = 300,
            Height = 200,
            RowHeight = rowHeight,
        };
        grid.Columns.Add(DataGridColumn.Text<Person>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.ItemsSource = people;
        return grid;
    }

    [Fact]
    public void InlineEditor_TakesTheWholeCell_AtAnyRowHeight()
    {
        // The editor's height comes from the row, never from a dense text-input size token: a 48px
        // row gets a 48px editor filling the cell edge to edge, not a short field floating inside it.
        // Cell padding is deliberately ignored so the editor gets the whole height.
        var grid = MakeSingleColumnGrid(48, out _);
        grid.BeginEditForTest(1, 0);

        var rect = grid.EditorHostForTest!.EditorRect;
        Assert.Equal(new Rectangle(1, 1 + grid.HeaderHeight + 48, 298, 48), rect); // border + header + one row
        Assert.Equal(grid.EditorHostForTest.CellRect, rect); // the cell rect verbatim — no inset
    }

    [Fact]
    public void InlineEditor_PaintsItsOwnBoxAcrossTheWholeCell()
    {
        var grid = MakeSingleColumnGrid(48, out _);
        grid.BeginEditForTest(0, 0);

        var ctx = new RecordingDrawingContext();
        grid.PaintForegroundForTest(ctx, new Rectangle(1, 1, 298, 198));

        // The TextBox's own RadiusMd box, inset by its 1px border — proof the painted field spans
        // the full row height rather than a clamped dense-cell height. Deliberately absolute, not
        // derived from EditorRect: an expectation read back from the host would move with any
        // regression that shrank the editor, so it could never fail.
        var fill = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SurfaceSunken);
        Assert.Equal((2, 38, 296, 46), ((int)fill.X, (int)fill.Y, (int)fill.W, (int)fill.H)); // (1,37,298,48) less the 1px border
    }

    [Fact]
    public void ClickInsideTheOpenEditor_RoutedThroughTheRouter_KeepsTheSessionAndTheEditorsFocus()
    {
        // The hosted editor is not in the grid's child tree, so the router's hit resolves to the
        // grid — only the grid's forwarding branch can keep focus on the field.
        var (grid, router) = RoutedGrid(MakeSingleColumnGrid(36, out _));

        grid.BeginEditForTest(0, 0);
        var editor = grid.EditorHostForTest!.Editor;
        Assert.NotNull(editor);
        Assert.Same(editor, router.FocusedControl);

        var rect = grid.EditorHostForTest.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.True(grid.IsEditingForTest); // the press placed a caret; it did not commit-and-close
        Assert.Same(editor, router.FocusedControl); // and the router did not steal focus back to the grid
    }

    [Fact]
    public void RightClickInsideTheOpenEditor_RoutedThroughTheRouter_ReachesTheFieldAndKeepsTheSession()
    {
        // The field's own clipboard menu (TextBox.ShowEditContextMenu) is the whole point of a
        // right-click in a text editor; without forwarding, the press falls through to the grid's
        // row context menu and the router's click focus then blurs the field and commits.
        var (grid, router) = RoutedGrid(MakeSingleColumnGrid(36, out _));

        grid.BeginEditForTest(0, 0);
        var editor = grid.EditorHostForTest!.Editor;
        var rect = grid.EditorHostForTest.EditorRect;
        router.HandleMouseDown(MouseButton.Right, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.True(grid.IsEditingForTest); // the field owns the gesture — no row context menu, no commit
        Assert.Same(editor, router.FocusedControl);
    }

    [Fact]
    public void ClickInsideTheOpenNumberEditor_RoutedThroughTheRouter_KeepsTheSession()
    {
        var numberGrid = new DataGrid { Width = 300, Height = 200 };
        numberGrid.Columns.Add(DataGridColumn.Number<Person>("Age", p => p.Age, (p, v) => p.Age = v));
        numberGrid.ItemsSource = new List<Person>
        {
            new() { Name = "Ada", Age = 36 },
        };
        var (grid, router) = RoutedGrid(numberGrid);

        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsEditingForTest);

        var rect = grid.EditorHostForTest!.EditorRect;
        router.HandleMouseDown(MouseButton.Left, rect.X + rect.Width / 2, rect.Y + rect.Height / 2);

        Assert.True(grid.IsEditingForTest);
        // The composite's inner field specifically — NotSame(grid, ...) would also pass if focus
        // had gone null, which is the failure mode the blur-commit is wired to.
        Assert.Same(grid.NumberEditorForTest!.InputBox, router.FocusedControl);
    }
}
