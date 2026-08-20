namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// <see cref="ComboBox.Searchable"/> — opt-in type-to-filter over a VIEW of
/// <see cref="ComboBox.Items"/>. The list is never mutated and <see cref="ComboBox.SelectedIndex"/>
/// never leaks a view-row index, because every consumer indexes its own parallel list by it.
/// Filters over the fixture below: "a" matches all four, "l" matches Alpha/Charlie/Delta,
/// "r" matches Bravo/Charlie, "ar" matches Charlie alone.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxSearchTests
{
    private const int VkBack = 0x08;
    private const int VkDown = 0x28;
    private const int VkReturn = 0x0D;

    public ComboBoxSearchTests() => ThemeManager.Initialize();

    private static ComboBox Make(bool searchable = true)
    {
        var cb = new ComboBox { Searchable = searchable };
        cb.Items.AddRange(["Alpha", "Bravo", "Charlie", "Delta"]);
        return cb;
    }

    private static ComboBox MakeOpen(bool searchable = true)
    {
        var cb = Make(searchable);
        cb.EnableHwndFreeDropdownForTest();
        cb.MarkOpenForTest();
        return cb;
    }

    // ── Opt-in ──

    [Fact]
    public void Searchable_DefaultsToOff()
    {
        Assert.False(new ComboBox().Searchable);
    }

    [Fact]
    public void NotSearchable_FilterIsIgnored()
    {
        var cb = Make(searchable: false);

        cb.ApplyFilterForTest("r");

        Assert.Equal(4, cb.VisibleCountForTest);
        Assert.Equal(2, cb.SourceIndexForTest(2)); // identity mapping, exactly as before
    }

    [Fact]
    public void TurningSearchOff_DropsAnActiveFilter()
    {
        var cb = Make();
        cb.ApplyFilterForTest("r");
        Assert.Equal(2, cb.VisibleCountForTest);

        cb.Searchable = false;

        Assert.Equal(4, cb.VisibleCountForTest);
    }

    // ── The view → source mapping ──

    [Fact]
    public void Filter_NarrowsTheViewWithoutTouchingItems()
    {
        var cb = Make();

        cb.ApplyFilterForTest("r"); // Bravo (1), Charlie (2)

        Assert.Equal(2, cb.VisibleCountForTest);
        Assert.Equal(["Alpha", "Bravo", "Charlie", "Delta"], cb.Items);
    }

    [Fact]
    public void Filter_MapsEveryVisibleRowToItsSourceIndex()
    {
        var cb = Make();

        cb.ApplyFilterForTest("a"); // every item matches — the map must still be exact

        Assert.Equal(4, cb.VisibleCountForTest);
        for (int row = 0; row < cb.VisibleCountForTest; row++)
        {
            Assert.Equal(row, cb.SourceIndexForTest(row));
            Assert.Equal(cb.Items[row], cb.VisibleItemForTest(row));
        }
    }

    [Fact]
    public void Filter_SkippedSourceRowsShiftTheMapping()
    {
        var cb = Make();

        cb.ApplyFilterForTest("l"); // Alpha (0), Charlie (2), Delta (3) — Bravo drops out

        Assert.Equal(3, cb.VisibleCountForTest);
        Assert.Equal(0, cb.SourceIndexForTest(0));
        Assert.Equal(2, cb.SourceIndexForTest(1)); // row 1 is NOT source 1
        Assert.Equal(3, cb.SourceIndexForTest(2));
        Assert.Equal(["Alpha", "Charlie", "Delta"], Enumerable.Range(0, 3).Select(cb.VisibleItemForTest));
    }

    [Fact]
    public void Filter_IsCaseInsensitiveSubstring()
    {
        var cb = Make();

        cb.ApplyFilterForTest("ARL"); // Charlie only — mid-word and in the wrong case

        Assert.Equal(1, cb.VisibleCountForTest);
        Assert.Equal(2, cb.SourceIndexForTest(0));
        Assert.Equal("Charlie", cb.VisibleItemForTest(0));
    }

    [Fact]
    public void OutOfRangeRow_MapsToNoSource()
    {
        var cb = Make();
        cb.ApplyFilterForTest("r");

        Assert.Equal(-1, cb.SourceIndexForTest(2)); // one past the filtered view
        Assert.Equal(-1, cb.SourceIndexForTest(-1));
        Assert.Null(cb.VisibleItemForTest(2));
    }

    [Fact]
    public void ClearingTheFilter_RestoresTheWholeList()
    {
        var cb = Make();
        cb.ApplyFilterForTest("r");

        cb.ApplyFilterForTest("");

        Assert.Equal(4, cb.VisibleCountForTest);
        Assert.Equal(3, cb.SourceIndexForTest(3));
    }

    [Fact]
    public void FilterMatchingNothing_LeavesAnEmptyView()
    {
        var cb = Make();

        cb.ApplyFilterForTest("zzz");

        Assert.Equal(0, cb.VisibleCountForTest);
        Assert.Equal(4, cb.Items.Count);
    }

    // ── Commit ──

    [Fact]
    public void FilteredCommit_ReturnsTheSourceIndex()
    {
        var cb = Make();
        cb.ApplyFilterForTest("r"); // Bravo (1), Charlie (2)

        cb.CommitVisibleForTest(0); // the first VISIBLE row is Bravo

        Assert.Equal(1, cb.SelectedIndex);
        Assert.Equal("Bravo", cb.SelectedItem);
        Assert.Equal(4, cb.Items.Count);
    }

    [Fact]
    public void FilteredCommit_LastRow_ReturnsTheSourceIndex()
    {
        var cb = Make();
        cb.ApplyFilterForTest("l"); // Alpha (0), Charlie (2), Delta (3)

        cb.CommitVisibleForTest(2);

        Assert.Equal(3, cb.SelectedIndex);
        Assert.Equal("Delta", cb.SelectedItem);
    }

    [Fact]
    public void FilteredCommit_RaisesSelectionChangedWithTheSourceIndex()
    {
        var cb = Make();
        int? raised = null;
        cb.SelectionChanged += i => raised = i;
        cb.ApplyFilterForTest("r");

        cb.CommitVisibleForTest(1); // Charlie

        Assert.Equal(2, raised);
    }

    [Fact]
    public void CommitOfARowOutsideTheView_IsIgnored()
    {
        var cb = Make();
        cb.ApplyFilterForTest("r");

        cb.CommitVisibleForTest(2);
        cb.CommitVisibleForTest(-1);

        Assert.Equal(-1, cb.SelectedIndex);
    }

    [Fact]
    public void ListClick_OnAFilteredRow_CommitsTheSourceIndex()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("l"); // Alpha (0), Charlie (2), Delta (3)

        list.HighlightedIndex = 1; // the row showing Charlie
        list.CommitHighlight();

        Assert.Equal(2, cb.SelectedIndex);
    }

    [Fact]
    public void ListKeyboard_MovesByRowAndCommitsTheSourceIndex()
    {
        var cb = MakeOpen();
        cb.ApplyFilterForTest("l"); // Alpha (0), Charlie (2), Delta (3)

        cb.OnKeyDown(VkDown); // row 0 -> row 1 (Charlie)
        cb.OnKeyDown(VkReturn);

        Assert.Equal(2, cb.SelectedIndex);
    }

    [Fact]
    public void HighlightCannotRunPastTheFilteredView()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("r"); // two rows

        for (int i = 0; i < 5; i++)
            list.MoveHighlight(1);

        Assert.Equal(1, list.HighlightedIndex);
        list.CommitHighlight();
        Assert.Equal(2, cb.SelectedIndex); // Charlie, not a row index
    }

    // ── The highlight follows the item across filter changes ──

    [Fact]
    public void FilterChange_KeepsTheHighlightOnTheSameItem()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        list.HighlightedIndex = 2; // Charlie, unfiltered

        cb.ApplyFilterForTest("l"); // Alpha (0), Charlie (2), Delta (3)

        Assert.Equal(1, list.HighlightedIndex); // the row Charlie moved to
        list.CommitHighlight();
        Assert.Equal(2, cb.SelectedIndex);
    }

    [Fact]
    public void FilterChange_FallsBackToTheFirstRowWhenTheItemDropsOut()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        list.HighlightedIndex = 0; // Alpha

        cb.ApplyFilterForTest("r"); // Bravo (1), Charlie (2) — Alpha is gone

        Assert.Equal(0, list.HighlightedIndex);
        list.CommitHighlight();
        Assert.Equal(1, cb.SelectedIndex); // Bravo
    }

    [Fact]
    public void ClearingTheFilter_RestoresTheHighlightToItsSourceRow()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("l");
        list.HighlightedIndex = 2; // Delta (source 3)

        cb.ApplyFilterForTest("");

        Assert.Equal(3, list.HighlightedIndex);
    }

    [Fact]
    public void EmptyView_LeavesNothingHighlightedAndCommitsNothing()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;

        cb.ApplyFilterForTest("zzz");
        list.CommitHighlight();

        Assert.Equal(-1, list.HighlightedIndex);
        Assert.Equal(-1, cb.SelectedIndex);
    }

    // ── Typing ──

    [Fact]
    public void TypingWhileOpen_BuildsTheFilter()
    {
        var cb = MakeOpen();

        cb.OnChar('r');
        Assert.Equal(2, cb.VisibleCountForTest); // Bravo, Charlie

        cb.OnChar('a');
        Assert.Equal(1, cb.VisibleCountForTest); // "ra" — Bravo alone
        Assert.Equal(1, cb.SourceIndexForTest(0));
    }

    [Fact]
    public void TypingWhileClosed_DoesNotFilter()
    {
        var cb = Make();

        cb.OnChar('r');

        Assert.Equal(4, cb.VisibleCountForTest);
    }

    [Fact]
    public void TypingWhenNotSearchable_DoesNotFilter()
    {
        var cb = MakeOpen(searchable: false);

        cb.OnChar('r');

        Assert.Equal(4, cb.VisibleCountForTest);
    }

    [Fact]
    public void ControlCharacters_NeverEnterTheFilter()
    {
        var cb = MakeOpen();

        cb.OnChar('\t');
        cb.OnChar('\r');
        cb.OnChar('\b');

        Assert.Equal(4, cb.VisibleCountForTest);
    }

    [Fact]
    public void Backspace_ShortensTheFilter()
    {
        var cb = MakeOpen();
        cb.OnChar('r');
        cb.OnChar('a'); // "ra" — Bravo alone

        Assert.True(cb.OnKeyDown(VkBack));

        Assert.Equal(2, cb.VisibleCountForTest); // back to "r"
    }

    [Fact]
    public void Backspace_WithNoFilter_IsNotConsumed()
    {
        var cb = MakeOpen();

        Assert.False(cb.OnKeyDown(VkBack));
    }

    [Fact]
    public void Escape_ClearsTheFilterAndKeepsThePopupOpen()
    {
        var cb = MakeOpen();
        var popover = cb.EnableHwndFreeDropdownForTest();
        cb.OnChar('r');
        Assert.Equal(2, cb.VisibleCountForTest);

        Assert.Null(popover.DismissForEscapeForTest());

        Assert.True(cb.IsOpen);
        Assert.Equal(4, cb.VisibleCountForTest);
    }

    [Fact]
    public void Escape_WithNoFilter_ClosesAsBefore()
    {
        var cb = MakeOpen();
        var popover = cb.EnableHwndFreeDropdownForTest();

        Assert.Same(cb, popover.DismissForEscapeForTest());

        Assert.False(cb.IsOpen);
    }

    [Fact]
    public void Escape_WhenNotSearchable_ClosesOnTheFirstPress()
    {
        var cb = MakeOpen(searchable: false);
        var popover = cb.EnableHwndFreeDropdownForTest();

        Assert.Same(cb, popover.DismissForEscapeForTest());

        Assert.False(cb.IsOpen);
    }

    [Fact]
    public void ClosingTheDropdown_DropsTheFilter()
    {
        var cb = MakeOpen();
        var popover = cb.EnableHwndFreeDropdownForTest();
        cb.OnChar('r');

        popover.IsOpen = false;

        Assert.Equal(4, cb.VisibleCountForTest);
    }

    [Fact]
    public void CommittingAFilteredRow_ClosesAndLeavesTheFullListBehind()
    {
        var cb = MakeOpen();
        cb.OnChar('r'); // Bravo (1), Charlie (2)

        cb.CommitVisibleForTest(1);

        Assert.Equal(2, cb.SelectedIndex);
        Assert.False(cb.IsOpen);
        Assert.Equal(4, cb.VisibleCountForTest);
    }

    // ── Rendering ──

    [Fact]
    public void FilteredList_PaintsOnlyTheMatchingRows()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("l"); // Alpha, Charlie, Delta

        var ctx = new RecordingDrawingContext();
        list.OnPaintContent(ctx, new Rectangle(0, 0, 200, ThemeManager.Current.ControlHeight * 3));

        Assert.Equal(["Alpha", "Charlie", "Delta"], ctx.Texts.Select(t => t.Text));
    }

    [Fact]
    public void FilteredList_ChecksTheSelectedItemInItsNewRow()
    {
        var t = ThemeManager.Current;
        var cb = MakeOpen();
        cb.SelectedIndex = 2; // Charlie
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("l"); // Charlie is row 1 now

        var ctx = new RecordingDrawingContext();
        list.OnPaintContent(ctx, new Rectangle(0, 0, 200, t.ControlHeight * 3));

        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && ColorEq(r.Color, t.SelectionFill));
        Assert.Equal(t.ControlHeight, (int)fill.Y); // row 1, not row 2
    }

    [Fact]
    public void EmptyView_PaintsAnEmptyStateAndStillMeasuresOneRow()
    {
        var t = ThemeManager.Current;
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.ApplyFilterForTest("zzz");

        var ctx = new RecordingDrawingContext();
        list.OnPaintContent(ctx, new Rectangle(0, 0, 200, t.ControlHeight));

        // Without this the popup would measure to zero height and read as a broken dropdown.
        Assert.Single(ctx.Texts);
        Assert.Equal(t.ControlHeight, list.MeasureOverride(new Size(400, 400)).Height);
    }

    [Fact]
    public void FilteredList_MeasuresTheViewNotTheSourceList()
    {
        var t = ThemeManager.Current;
        var cb = new ComboBox { Searchable = true };
        for (int i = 0; i < 20; i++)
            cb.Items.Add($"Item {i}");
        var list = cb.CreateDropdownListForTest();

        Assert.Equal(t.ControlHeight * 8, list.MeasureOverride(new Size(400, 400)).Height); // MaxVisibleItems cap

        cb.ApplyFilterForTest("item 1"); // Item 1 plus Item 10..19 — 11 rows, still capped
        Assert.Equal(t.ControlHeight * 8, list.MeasureOverride(new Size(400, 400)).Height);

        cb.ApplyFilterForTest("item 19"); // one row
        Assert.Equal(t.ControlHeight, list.MeasureOverride(new Size(400, 400)).Height);
    }

    [Fact]
    public void FilteredTrigger_ShowsTheQueryInsteadOfTheStaleValue()
    {
        var cb = MakeOpen();
        cb.SelectedIndex = 0; // Alpha
        cb.OnChar('r');

        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 200, 32));

        Assert.Contains(ctx.Texts, tx => tx.Text == "r");
        Assert.DoesNotContain(ctx.Texts, tx => tx.Text == "Alpha");
    }

    // -- Items mutated under a live filter --

    [Fact]
    public void ItemsShrinkingUnderALiveFilter_DoesNotThrowOnTheNextPaint()
    {
        var t = ThemeManager.Current;
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.OnChar('l'); // Alpha (0), Charlie (2), Delta (3)
        Assert.Equal(3, cb.VisibleCountForTest);

        cb.Items.RemoveRange(2, 2); // the map still points at rows 2 and 3, which are gone

        var ctx = new RecordingDrawingContext();
        Assert.Null(Record.Exception(() => list.OnPaintContent(ctx, new Rectangle(0, 0, 200, t.ControlHeight * 3))));
        Assert.Equal(["Alpha"], ctx.Texts.Select(x => x.Text));
    }

    [Fact]
    public void ItemsShrinkingUnderALiveFilter_ReDerivesTheMapping()
    {
        var cb = MakeOpen();
        cb.OnChar('l'); // Alpha (0), Charlie (2), Delta (3)

        cb.Items.RemoveRange(0, 2); // now Charlie (0), Delta (1)

        Assert.Equal(2, cb.VisibleCountForTest);
        Assert.Equal(0, cb.SourceIndexForTest(0));
        Assert.Equal(1, cb.SourceIndexForTest(1));
        Assert.Equal(["Charlie", "Delta"], Enumerable.Range(0, 2).Select(cb.VisibleItemForTest));
    }

    [Fact]
    public void ItemsRefilledUnderALiveFilter_MatchesTheNewContents()
    {
        var cb = MakeOpen();
        cb.OnChar('l'); // Alpha, Charlie, Delta

        cb.Items.Clear();
        cb.Items.AddRange(["Echo", "Lima", "Foxtrot"]); // the HangarTitleBar refresh shape

        Assert.Equal(1, cb.VisibleCountForTest);
        Assert.Equal("Lima", cb.VisibleItemForTest(0));
        Assert.Equal(1, cb.SourceIndexForTest(0));
    }

    [Fact]
    public void ItemsClearedUnderALiveFilter_PaintsTheEmptyStateWithoutThrowing()
    {
        var t = ThemeManager.Current;
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.OnChar('l');

        cb.Items.Clear();

        var ctx = new RecordingDrawingContext();
        Assert.Null(Record.Exception(() => list.OnPaintContent(ctx, new Rectangle(0, 0, 200, t.ControlHeight))));
        Assert.Equal(0, cb.VisibleCountForTest);
        Assert.Single(ctx.Texts);
    }

    [Fact]
    public void CommitAfterItemsShrank_StillReturnsASourceIndexThatExists()
    {
        var cb = MakeOpen();
        var list = cb.DropdownListForTest!;
        cb.OnChar('l'); // Alpha (0), Charlie (2), Delta (3)
        list.HighlightedIndex = 2; // Delta

        cb.Items.RemoveRange(2, 2); // only Alpha, Bravo remain — one matching row

        list.CommitHighlight();

        Assert.Equal(-1, cb.SelectedIndex); // the highlighted row no longer exists, so nothing commits
        Assert.Equal(1, cb.VisibleCountForTest);
    }

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;
}
