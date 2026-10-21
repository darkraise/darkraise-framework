namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// T-6.20: ListBox never had Ctrl/Shift-gated selection — Multiple mode toggled membership on every
/// plain click, with no modifier discrimination at all. These pin the ported TreeView.Selection
/// pattern (plain click replaces, Ctrl toggles, Shift ranges from the last anchor) via
/// <see cref="ListBox.SelectFromClickForTest"/>, which exercises the exact same decision the real
/// mouse handler makes without needing to fake live GetKeyState.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxSelectionTests
{
    public ListBoxSelectionTests() => ThemeManager.Initialize();

    private static ListBox MakeMultiList()
    {
        var lb = new ListBox
        {
            Width = 120,
            Height = 200,
            ItemHeight = 20,
            SelectionMode = ListSelectionMode.Multiple,
        };
        lb.Items.AddRange(["A", "B", "C", "D", "E"]);
        return lb;
    }

    [Fact]
    public void PlainClick_ReplacesSelection_RatherThanTogglingItIn()
    {
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(0, ctrl: false, shift: false);

        lb.SelectFromClickForTest(2, ctrl: false, shift: false);

        Assert.Equal(new HashSet<int> { 2 }, lb.SelectedIndices);
        Assert.Equal(2, lb.SelectedIndex);
    }

    /// <summary>
    /// The click path takes its modifiers from its ARGUMENTS, not from the process-wide Win32 key-state
    /// table — the same seam <c>TreeView.PressNode</c> carries, for the same reason.
    ///
    /// <para>
    /// <b>What the tests above cannot prove.</b> <see cref="ListBox.SelectFromClickForTest"/> enters
    /// BELOW the key-state read, which this file's own summary describes as a virtue ("without needing
    /// to fake live GetKeyState"). It is one for the selection ARITHMETIC and useless for the question
    /// here, because it passes identically whether or not the real handler consults the keyboard.
    /// <c>ListBoxActivateTests</c> does drive the real path, through <c>OnMouseMove</c> then
    /// <c>OnClick</c> — and was therefore exposed to whatever Ctrl the machine had latched.
    /// </para>
    /// </summary>
    [Fact]
    public void Click_TakesItsModifiersFromTheCaller_NotTheKeyboard()
    {
        var lb = MakeMultiList();

        // ItemStride = 22: item i spans y in [3 + i*22, 3 + (i+1)*22).
        lb.OnMouseMove(10, 13); // item 0
        lb.ClickRow(ctrl: false, shift: false);
        lb.OnMouseMove(10, 57); // item 2
        lb.ClickRow(ctrl: true, shift: false);

        Assert.Equal(new HashSet<int> { 0, 2 }, lb.SelectedIndices);

        // The arm that went red under a latched Ctrl: a plain click must REPLACE.
        lb.OnMouseMove(10, 79); // item 3
        lb.ClickRow(ctrl: false, shift: false);

        Assert.Equal(new HashSet<int> { 3 }, lb.SelectedIndices);
    }

    [Fact]
    public void CtrlClick_TogglesMembership_KeepingThePriorSelection()
    {
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(0, ctrl: false, shift: false);

        lb.SelectFromClickForTest(2, ctrl: true, shift: false);
        Assert.Equal(new HashSet<int> { 0, 2 }, lb.SelectedIndices);

        lb.SelectFromClickForTest(0, ctrl: true, shift: false); // Ctrl-click an already-selected row again
        Assert.Equal(new HashSet<int> { 2 }, lb.SelectedIndices);
    }

    [Fact]
    public void ShiftClick_SelectsInclusiveRangeFromTheAnchor()
    {
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(1, ctrl: false, shift: false); // anchor = 1

        lb.SelectFromClickForTest(4, ctrl: false, shift: true);

        Assert.Equal(new HashSet<int> { 1, 2, 3, 4 }, lb.SelectedIndices);
        Assert.Equal(4, lb.SelectedIndex);
    }

    [Fact]
    public void ShiftClick_RangeIsOrderIndependent_WhenTargetIsAboveTheAnchor()
    {
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(4, ctrl: false, shift: false); // anchor = 4

        lb.SelectFromClickForTest(1, ctrl: false, shift: true);

        Assert.Equal(new HashSet<int> { 1, 2, 3, 4 }, lb.SelectedIndices);
    }

    [Fact]
    public void ShiftClick_WithNoPriorAnchor_FallsBackToAPlainReplace()
    {
        var lb = MakeMultiList();

        lb.SelectFromClickForTest(3, ctrl: false, shift: true); // no click yet — nothing to range from

        Assert.Equal(new HashSet<int> { 3 }, lb.SelectedIndices);
    }

    [Fact]
    public void SingleMode_IgnoresModifiers_ProgrammaticSelectedIndexAlwaysReplaces()
    {
        var lb = new ListBox
        {
            Width = 120,
            Height = 200,
            ItemHeight = 20,
        }; // default SelectionMode.Single
        lb.Items.AddRange(["A", "B", "C"]);

        lb.SelectedIndex = 0;
        lb.SelectedIndex = 2;

        Assert.Equal(new HashSet<int> { 2 }, lb.SelectedIndices);
        Assert.Equal(2, lb.SelectedIndex);
    }

    [Fact]
    public void SelectedIndexSetter_ResetsTheShiftAnchor_EvenOnASameValueReassignment()
    {
        // Mirrors FileBrowserView.Refresh(), which can assign SelectedIndex = -1 when it is already -1
        // (e.g. after CancelNewFolder already cleared it) — the setter's early-return-on-no-change must
        // not leave the OLD anchor in place for the next Shift-click to range from.
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(2, ctrl: false, shift: false); // anchor = 2

        lb.SelectedIndex = -1; // first reassignment: actually changes _selectedIndex
        lb.SelectedIndex = -1; // second reassignment: same value — the setter's early-return path

        lb.SelectFromClickForTest(4, ctrl: false, shift: true); // shift-click with a (supposedly) cleared anchor

        Assert.Equal(new HashSet<int> { 4 }, lb.SelectedIndices); // plain replace, NOT a {2,3,4} range from the stale anchor
    }

    [Fact]
    public void ShiftClick_AfterItemsShrinkPastTheAnchor_FallsBackToAPlainReplace()
    {
        // Regression: SelectRange never clamped anchor/target to Items.Count. Items is a public,
        // mutable List<string> with no change notification, so a consumer that shrinks it without
        // reassigning SelectedIndex (ListBox itself never does; a shared control must still be safe)
        // leaves a stale anchor. The next Shift-click then wrote out-of-range indices straight into
        // SelectedIndices, matching TreeView.Selection's SelectRange fallback (SelectOnly) when the
        // anchor node has fallen out of the flat list.
        var lb = MakeMultiList(); // A,B,C,D,E — 5 items
        lb.SelectFromClickForTest(4, ctrl: false, shift: false); // anchor = 4 ("E")

        lb.Items.RemoveRange(3, 2); // shrink to A,B,C — the anchor row no longer exists

        lb.SelectFromClickForTest(1, ctrl: false, shift: true); // Shift-click within the new bounds

        Assert.Equal(new HashSet<int> { 1 }, lb.SelectedIndices);
    }

    [Fact]
    public void ClearMultiSelection_DropsIndicesAndTheAnchor_WithoutRaisingSelectionChanged()
    {
        var lb = MakeMultiList();
        lb.SelectFromClickForTest(1, ctrl: false, shift: false);
        lb.SelectFromClickForTest(3, ctrl: true, shift: false);
        int changeCount = 0;
        lb.SelectionChanged += _ => changeCount++;

        lb.ClearMultiSelection();

        Assert.Empty(lb.SelectedIndices);
        Assert.Equal(0, changeCount); // a silent reset — the caller manages its own notification, if any

        // The anchor is gone too: a Shift-click right after falls back to a plain replace.
        lb.SelectFromClickForTest(0, ctrl: false, shift: true);
        Assert.Equal(new HashSet<int> { 0 }, lb.SelectedIndices);
    }
}
