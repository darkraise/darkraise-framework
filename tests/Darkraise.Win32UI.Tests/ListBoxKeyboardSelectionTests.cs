namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The two keyboard paths selection.md promises a list and the control never had: Ctrl+A in a
/// multi-select list, and type-ahead by prefix. Ctrl is passed as an argument, like
/// <see cref="ListBox.SelectFromClickForTest"/>, so no test reads the live key-state table.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxKeyboardSelectionTests
{
    private const int VkA = 0x41;

    public ListBoxKeyboardSelectionTests() => ThemeManager.Initialize();

    private static ListBox MakeList(ListSelectionMode mode, params string[] items)
    {
        var lb = new ListBox
        {
            Width = 120,
            Height = 200,
            ItemHeight = 20,
            SelectionMode = mode,
        };
        lb.Items.AddRange(items);
        return lb;
    }

    [Fact]
    public void CtrlA_InAMultiSelectList_SelectsEveryRow()
    {
        var lb = MakeList(ListSelectionMode.Multiple, "A", "B", "C");
        int raised = 0;
        lb.SelectionChanged += _ => raised++;

        bool consumed = lb.OnKeyDown(VkA, ctrl: true);

        Assert.True(consumed);
        Assert.Equal(new HashSet<int> { 0, 1, 2 }, lb.SelectedIndices);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void CtrlA_InASingleSelectList_IsNotConsumed()
    {
        var lb = MakeList(ListSelectionMode.One, "A", "B", "C");
        lb.SelectedIndex = 1;

        bool consumed = lb.OnKeyDown(VkA, ctrl: true);

        Assert.False(consumed);
        Assert.Equal(new HashSet<int> { 1 }, lb.SelectedIndices);
    }

    [Fact]
    public void PlainA_IsNotSelectAll()
    {
        var lb = MakeList(ListSelectionMode.Multiple, "A", "B", "C");

        bool consumed = lb.OnKeyDown(VkA, ctrl: false);

        Assert.False(consumed);
        Assert.Empty(lb.SelectedIndices);
    }

    [Fact]
    public void TypeAhead_IsOffByDefault()
    {
        var lb = MakeList(ListSelectionMode.One, "alpha", "beta", "gamma");

        lb.OnChar('b');

        Assert.Equal(-1, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_JumpsToTheFirstRowWithThePrefix_IgnoringCase()
    {
        var lb = MakeList(ListSelectionMode.One, "alpha", "Beta", "bravo", "gamma");
        lb.TypeAhead = true;

        lb.OnChar('b');
        lb.OnChar('r');

        Assert.Equal(2, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_ARepeatedLetter_CyclesThroughItsRows()
    {
        var lb = MakeList(ListSelectionMode.One, "alpha", "beta", "bravo", "gamma");
        lb.TypeAhead = true;

        lb.OnChar('b');
        lb.OnChar('b');
        Assert.Equal(2, lb.SelectedIndex);

        lb.OnChar('b');
        Assert.Equal(1, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_InAMultiSelectList_ReplacesTheSelection()
    {
        var lb = MakeList(ListSelectionMode.Multiple, "alpha", "beta", "gamma");
        lb.TypeAhead = true;
        lb.SelectFromClickForTest(0, ctrl: false, shift: false);
        lb.SelectFromClickForTest(1, ctrl: true, shift: false);

        lb.OnChar('g');

        Assert.Equal(new HashSet<int> { 2 }, lb.SelectedIndices);
        Assert.Equal(2, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_WithNoMatch_LeavesTheSelectionAlone()
    {
        var lb = MakeList(ListSelectionMode.One, "alpha", "beta");
        lb.TypeAhead = true;
        lb.SelectedIndex = 1;

        lb.OnChar('z');

        Assert.Equal(1, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_IgnoresControlCharacters_AndSpaceInAMultiSelectList()
    {
        var lb = MakeList(ListSelectionMode.Multiple, " leading", "beta");
        lb.TypeAhead = true;

        lb.OnChar('\u0001'); // what Ctrl+A delivers as WM_CHAR
        lb.OnChar(' '); // Space toggles the current row in a multi-select list

        Assert.Equal(-1, lb.SelectedIndex);
    }

    [Fact]
    public void TypeAhead_IsIgnoredWhileBusy()
    {
        var lb = MakeList(ListSelectionMode.One, "alpha", "beta");
        lb.TypeAhead = true;
        lb.IsBusy = true;

        lb.OnChar('b');

        Assert.Equal(-1, lb.SelectedIndex);
    }
}
