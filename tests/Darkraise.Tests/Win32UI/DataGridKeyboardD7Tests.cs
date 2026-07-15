namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// D-7 (data.md:81-85): PageUp/PageDown jump a viewport; Ctrl+A selects all (Multiple mode);
/// Ctrl+Up moves focus into the header row where Left/Right pick a column, Enter/Space cycle sort
/// ascending → descending → none, and Down returns to rows. Header focus paints the §6 ring on the
/// focused header cell and respects the Busy input gate.
/// </summary>
[Collection("ThemeManager")]
public class DataGridKeyboardD7Tests
{
    private const int VkPrior = 0x21;
    private const int VkNext = 0x22;
    private const int VkEnd = 0x23;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkEscape = 0x1B;
    private const int VkA = 0x41;

    public DataGridKeyboardD7Tests() => ThemeManager.Initialize();

    private sealed record Row(string Name, string Role);

    private static DataGrid MakeGrid(int rows = 30)
    {
        // Height 400 − HeaderHeight 36 − 2×1px border → DataAreaHeight 362; RowHeight 36 → page = 10.
        var grid = new DataGrid { Width = 300, Height = 400 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((Row)o!).Role,
            }
        );
        grid.ItemsSource = Enumerable.Range(0, rows).Select(i => new Row($"N{i:D2}", $"R{i % 3}")).ToList();
        return grid;
    }

    // ── PageUp / PageDown ──

    [Fact]
    public void PageDown_JumpsAViewportOfRows_PageUpJumpsBack()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);

        Assert.True(grid.RouteKeyDownForTest(VkNext));
        Assert.Equal(10, grid.FocusedCellForTest!.Value.Row);

        Assert.True(grid.RouteKeyDownForTest(VkPrior));
        Assert.Equal(0, grid.FocusedCellForTest!.Value.Row);
    }

    [Fact]
    public void PageDown_ClampsAtLastRow_PageUpAtFirst()
    {
        var grid = MakeGrid();
        grid.FocusCell(25, 0);
        grid.RouteKeyDownForTest(VkNext);
        Assert.Equal(29, grid.FocusedCellForTest!.Value.Row);

        grid.FocusCell(3, 0);
        grid.RouteKeyDownForTest(VkPrior);
        Assert.Equal(0, grid.FocusedCellForTest!.Value.Row);
    }

    [Fact]
    public void PageDown_SelectionFollowsFocus()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkNext);
        Assert.Equal(10, grid.SelectedIndex);
    }

    // ── Ctrl+A ──

    [Fact]
    public void CtrlA_MultipleMode_SelectsAllRows_AndRaisesSelectionChanged()
    {
        var grid = MakeGrid(rows: 12);
        grid.SelectionMode = DataGridSelectionMode.Multiple;
        grid.FocusCell(2, 0);
        int raised = 0;
        grid.SelectionChanged += _ => raised++;

        Assert.True(grid.RouteKeyDownForTest(VkA, ctrl: true));
        Assert.Equal(12, grid.SelectedRows.Count);
        Assert.Equal(2, grid.SelectedIndex); // the focused row stays primary — no scroll jump
        Assert.Equal(1, raised);
    }

    [Fact]
    public void CtrlA_SingleMode_IsUnhandled_AndSelectsNothing()
    {
        var grid = MakeGrid(rows: 12);
        grid.FocusCell(2, 0);
        int before = grid.SelectedRows.Count;

        Assert.False(grid.RouteKeyDownForTest(VkA, ctrl: true));
        Assert.Equal(before, grid.SelectedRows.Count);
    }

    [Fact]
    public void CtrlA_ColumnUnit_SelectsAllColumns()
    {
        var grid = MakeGrid(rows: 6);
        grid.SelectionMode = DataGridSelectionMode.Multiple;
        grid.SelectionUnit = DataGridSelectionUnit.Column;
        grid.FocusCell(0, 0);

        Assert.True(grid.RouteKeyDownForTest(VkA, ctrl: true));
        Assert.Equal(2, grid.SelectedColumns.Count);
    }

    [Fact]
    public void CtrlA_DoesNotTouchTheCheckedSet()
    {
        var grid = MakeGrid(rows: 6);
        grid.ShowSelectionColumn = true; // forces Multiple/Row
        Assert.True(grid.RouteKeyDownForTest(VkA, ctrl: true));

        Assert.Equal(6, grid.SelectedRows.Count);
        Assert.Empty(grid.CheckedItems); // G9: checked ≠ selected — Ctrl+A never checks boxes
    }

    // ── Ctrl+Up header-focus mode ──

    [Fact]
    public void CtrlUp_EntersHeaderFocus_AtTheCurrentColumn()
    {
        var grid = MakeGrid();
        grid.FocusCell(3, 1);

        Assert.True(grid.RouteKeyDownForTest(VkUp, ctrl: true));
        Assert.Equal(1, grid.HeaderFocusColForTest);
    }

    [Fact]
    public void HeaderFocus_LeftRight_PickAColumn_ClampedAtTheEdges()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 1);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        Assert.True(grid.RouteKeyDownForTest(VkLeft));
        Assert.Equal(0, grid.HeaderFocusColForTest);
        grid.RouteKeyDownForTest(VkLeft); // already at the first column
        Assert.Equal(0, grid.HeaderFocusColForTest);

        grid.RouteKeyDownForTest(VkRight);
        Assert.Equal(1, grid.HeaderFocusColForTest);
        grid.RouteKeyDownForTest(VkRight); // already at the last column
        Assert.Equal(1, grid.HeaderFocusColForTest);
    }

    [Fact]
    public void HeaderFocus_Enter_CyclesSort_AscendingDescendingNone_ThroughTheMousePath()
    {
        var grid = MakeGrid(rows: 3);
        var events = new List<SortDirection?>();
        grid.SortChanged += (_, d) => events.Add(d);
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        Assert.True(grid.RouteKeyDownForTest(VkReturn));
        Assert.Equal(SortDirection.Ascending, grid.Columns[0].SortDirection);
        Assert.Equal(0, grid.SortColumnIndexForTest); // drives the SAME indicator slot a mouse sort does

        grid.RouteKeyDownForTest(VkReturn);
        Assert.Equal(SortDirection.Descending, grid.Columns[0].SortDirection);

        grid.RouteKeyDownForTest(VkReturn);
        Assert.Null(grid.Columns[0].SortDirection);
        Assert.Equal(new List<SortDirection?> { SortDirection.Ascending, SortDirection.Descending, null }, events);
    }

    [Fact]
    public void HeaderFocus_SortReordersRows_SpaceCyclesToo()
    {
        var grid = MakeGrid(rows: 3); // N00, N01, N02 — already ascending by name
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        grid.RouteKeyDownForTest(VkSpace); // ascending
        grid.RouteKeyDownForTest(VkSpace); // descending
        Assert.Equal(2, grid.SourceIndexForTest(0)); // display row 0 now shows the last source row
    }

    [Fact]
    public void HeaderFocus_Enter_OnUnsortableColumn_IsNoOp()
    {
        var grid = MakeGrid();
        grid.Columns[1].Sortable = false;
        grid.FocusCell(0, 1);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        grid.RouteKeyDownForTest(VkReturn);
        Assert.Null(grid.Columns[1].SortDirection);
    }

    [Fact]
    public void HeaderFocus_Down_ReturnsToRows_InThePickedColumn()
    {
        var grid = MakeGrid();
        grid.FocusCell(4, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);
        grid.RouteKeyDownForTest(VkRight); // pick column 1

        Assert.True(grid.RouteKeyDownForTest(VkDown));
        Assert.Equal(-1, grid.HeaderFocusColForTest);
        Assert.Equal((4, 1), grid.FocusedCellForTest!.Value);
    }

    [Fact]
    public void HeaderFocus_Escape_ExitsTheMode_AndIsSwallowed()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        Assert.True(grid.RouteKeyDownForTest(VkEscape)); // swallowed — must not bubble to an ancestor overlay
        Assert.Equal(-1, grid.HeaderFocusColForTest);
    }

    [Fact]
    public void HeaderFocus_UnownedKey_DropsTheMode_ThenProcessesNormally()
    {
        var grid = MakeGrid();
        grid.FocusCell(2, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        Assert.True(grid.RouteKeyDownForTest(VkEnd)); // End is not a header-mode key
        Assert.Equal(-1, grid.HeaderFocusColForTest);
        Assert.Equal(1, grid.FocusedCellForTest!.Value.Col); // …and still did its row job (last column)
    }

    [Fact]
    public void HeaderFocus_MouseDown_ExitsTheMode()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        grid.RouteLeftClickForTest(150, 200); // any pointer press takes over from the keyboard mode
        Assert.Equal(-1, grid.HeaderFocusColForTest);
    }

    [Fact]
    public void HeaderFocus_RespectsTheBusyGate()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.IsBusy = true;

        Assert.False(grid.RouteKeyDownForTest(VkUp, ctrl: true));
        Assert.Equal(-1, grid.HeaderFocusColForTest);
    }

    [Fact]
    public void HeaderFocus_ItemsSourceSwap_ClearsTheMode()
    {
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        grid.ItemsSource = new List<Row> { new("X", "Y") };
        Assert.Equal(-1, grid.HeaderFocusColForTest);
    }

    // ── Header focus ring (§6, focus-visible only) ──

    [Fact]
    public void HeaderFocus_FocusVisible_PaintsTheRingOnTheFocusedHeaderCell()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid();
        grid.IsFocusVisible = true;
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(0, 0, 300, 400));

        // Inner 1px BorderFocus ring inset in the header band (y ≈ 2, height ≈ HeaderHeight−4).
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "DrawRoundedRect" && r.Color == t.BorderFocus && r.Y < grid.HeaderHeight && r.H < grid.HeaderHeight
        );
    }

    [Fact]
    public void HeaderFocus_NotFocusVisible_PaintsNoRing()
    {
        var t = ThemeManager.Current;
        var grid = MakeGrid();
        grid.FocusCell(0, 0);
        grid.RouteKeyDownForTest(VkUp, ctrl: true);

        var ctx = new RecordingDrawingContext();
        grid.PaintContentForTest(ctx, new Rectangle(0, 0, 300, 400));

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color == t.BorderFocus && r.Y < grid.HeaderHeight);
    }
}
