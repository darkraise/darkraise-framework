namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FilterChipGroupTests
{
    public FilterChipGroupTests() => ThemeManager.Initialize();

    private static (FilterChipGroup Group, FilterChip A, FilterChip B, FilterChip C) Choice()
    {
        var group = new FilterChipGroup { SingleSelection = true };
        var a = new FilterChip
        {
            Text = "All",
            Mode = FilterChipMode.Choice,
            IsSelected = true,
        };
        var b = new FilterChip { Text = "Images", Mode = FilterChipMode.Choice };
        var c = new FilterChip { Text = "Audio", Mode = FilterChipMode.Choice };
        group.AddChip(a);
        group.AddChip(b);
        group.AddChip(c);
        return (group, a, b, c);
    }

    private static InputRouter Host(Control control)
    {
        var window = new Window();
        window.Add(control);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    [Fact]
    public void SingleSelectionKeepsExactlyOneSelected()
    {
        int changed = 0;
        var (group, a, b, _) = Choice();
        group.SelectionChanged += () => changed++;

        b.ActivateForTest();

        Assert.False(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.Same(b, group.SelectedChip);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void OnlyTheSelectedChipIsATabStop()
    {
        var (_, a, b, c) = Choice();

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }

    [Fact]
    public void DisablingTheTabStopChip_MovesTheStopToTheFirstEnabledChip_AndEnablingItMovesItBack()
    {
        var (_, a, b, c) = Choice();

        a.Enabled = false;

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
        Assert.False(c.Focusable);
        Assert.True(a.IsSelected); // disabling moves the tab stop, not the selection

        a.Enabled = true;

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }

    [Fact]
    public void WithEveryChipDisabled_NoChipIsATabStop()
    {
        var (_, a, b, c) = Choice();

        a.Enabled = false;
        b.Enabled = false;
        c.Enabled = false;

        Assert.False(a.Focusable);
        Assert.False(b.Focusable);
        Assert.False(c.Focusable);
    }

    [Fact]
    public void ASelectedChipThatIsNotFirst_IsTheTabStop_AndDisablingItMovesTheStopToTheFirstEnabledChip()
    {
        var (_, a, b, c) = Choice();
        b.ActivateForTest();
        Assert.True(b.IsSelected); // precondition: the selection moved off the first chip

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
        Assert.False(c.Focusable);

        b.Enabled = false;

        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
        Assert.True(b.IsSelected); // disabling moves the tab stop, not the selection

        b.Enabled = true;

        Assert.False(a.Focusable);
        Assert.True(b.Focusable);
    }

    [Fact]
    public void ARemovedChipsEnabledChange_NoLongerRecomputesTheTabStops()
    {
        var (group, a, b, _) = Choice();
        group.RemoveChip(b); // no window, so it leaves at once

        // Cleared by hand: a recompute would make the selected chip the stop again, which is what would show.
        a.Focusable = false;
        b.Enabled = false;

        Assert.False(a.Focusable);
    }

    [Fact]
    public void ArrowsMoveSelectionAndFocusTogether()
    {
        var (group, a, b, _) = Choice();
        var router = Host(group);
        router.SetFocus(a);

        Assert.True(group.OnKeyDown(VirtualKeys.Right));

        Assert.True(b.IsSelected);
        Assert.Same(b, router.FocusedControl);
        Assert.True(b.Focusable);
        Assert.False(a.Focusable);
    }

    [Fact]
    public void ArrowsSkipADisabledChip()
    {
        var (group, a, b, c) = Choice();
        b.Enabled = false;
        var router = Host(group);
        router.SetFocus(a);

        Assert.True(group.OnKeyDown(VirtualKeys.Right));

        Assert.False(b.IsSelected);
        Assert.True(c.IsSelected);
        Assert.False(a.IsSelected);
        Assert.Same(c, router.FocusedControl);
    }

    [Fact]
    public void MultiSelectionAllowsSeveral()
    {
        int changed = 0;
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Mine" };
        var b = new FilterChip { Text = "Starred" };
        group.AddChip(a);
        group.AddChip(b);
        group.SelectionChanged += () => changed++;

        a.ActivateForTest();
        b.ActivateForTest();

        Assert.True(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.True(a.Focusable);
        Assert.True(b.Focusable);
        Assert.Equal(2, changed);
    }

    [Fact]
    public void RemoveChipWithoutAWindowRemovesAtOnce()
    {
        bool removed = false;
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        group.AddChip(a);

        group.RemoveChip(a, () => removed = true);

        Assert.True(removed);
        Assert.Empty(group.Chips);
    }

    private static (FilterChipGroup Group, FilterChip A, FilterChip B, FilterChip C, InputRouter Router) Fading()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "A", Mode = FilterChipMode.Removable };
        var b = new FilterChip { Text = "B", Mode = FilterChipMode.Removable };
        var c = new FilterChip { Text = "C", Mode = FilterChipMode.Removable };
        group.AddChip(a);
        group.AddChip(b);
        group.AddChip(c);
        var window = new Window { IsVisualNode = true };
        window.Add(group);
        window.EnsureFrameScheduler();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        Assert.NotNull(b.OwnerWindow);
        return (group, a, b, c, router);
    }

    [Fact]
    public void RemovingAFadingChipAgainRunsEachCallbackOnceWhenItSettles()
    {
        var (group, _, b, _, _) = Fading();
        int first = 0;
        int second = 0;

        group.RemoveChip(b, () => first++);
        group.RemoveChip(b, () => second++);
        Assert.Equal(0, first);

        ((Graphics.IFrameTickable)b).OnFrameTick(10_000f);

        Assert.Equal(1, first);
        Assert.Equal(1, second);
        Assert.DoesNotContain(b, group.Chips);
        Assert.Null(b.Parent);
    }

    [Fact]
    public void AFadingChipLeavesTheChipsAndTheArrowOrderAtOnce()
    {
        var (group, a, b, c, router) = Fading();
        router.SetFocus(b);

        group.RemoveChip(b);

        Assert.Equal([a, c], group.Chips);
        Assert.Same(c, router.FocusedControl);
        group.OnKeyDown(VirtualKeys.Left);
        Assert.Same(a, router.FocusedControl);
    }

    [Fact]
    public void RemovingTheFocusedSelectedChoiceFocusesTheTabStop()
    {
        var group = new FilterChipGroup { SingleSelection = true };
        var a = new FilterChip { Text = "A", Mode = FilterChipMode.Choice };
        var b = new FilterChip
        {
            Text = "B",
            Mode = FilterChipMode.Choice,
            IsSelected = true,
        };
        var c = new FilterChip { Text = "C", Mode = FilterChipMode.Choice };
        group.AddChip(a);
        group.AddChip(b);
        group.AddChip(c);
        var router = Host(group);
        router.SetFocus(b);

        group.RemoveChip(b);

        Assert.True(a.Focusable);
        Assert.Same(a, router.FocusedControl);
    }

    [Fact]
    public void RemovedChipNoLongerDrivesTheGroup()
    {
        int changed = 0;
        var (group, a, b, _) = Choice();
        group.RemoveChip(b);
        group.SelectionChanged += () => changed++;

        b.IsSelected = true;

        Assert.True(a.IsSelected);
        Assert.Equal(0, changed);
    }

    [Fact]
    public void SingleSelectionFilterChipDeselectingRaisesSelectionChanged()
    {
        int changed = 0;
        var group = new FilterChipGroup { SingleSelection = true };
        var a = new FilterChip { Text = "A", IsSelected = true };
        var b = new FilterChip { Text = "B" };
        group.AddChip(a);
        group.AddChip(b);
        group.SelectionChanged += () => changed++;

        a.ActivateForTest();

        Assert.Null(group.SelectedChip);
        Assert.Equal(1, changed);
        Assert.True(a.Focusable);
    }

    [Fact]
    public void AddingASelectedChipKeepsOnlyIt()
    {
        int changed = 0;
        var (group, a, _, _) = Choice();
        group.SelectionChanged += () => changed++;
        var d = new FilterChip
        {
            Text = "Video",
            Mode = FilterChipMode.Choice,
            IsSelected = true,
        };

        group.AddChip(d);

        Assert.False(a.IsSelected);
        Assert.Same(d, group.SelectedChip);
        Assert.True(d.Focusable);
        Assert.Equal(0, changed);
    }

    [Fact]
    public void TurningOnSingleSelectionKeepsTheFirstSelected()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "A", IsSelected = true };
        var b = new FilterChip { Text = "B", IsSelected = true };
        group.AddChip(a);
        group.AddChip(b);

        group.SingleSelection = true;

        Assert.True(a.IsSelected);
        Assert.False(b.IsSelected);
        Assert.True(a.Focusable);
        Assert.False(b.Focusable);
    }

    [Fact]
    public void AddingTheSameChipTwiceIsIgnored()
    {
        int changed = 0;
        var group = new FilterChipGroup { SingleSelection = true };
        var a = new FilterChip { Text = "A", Mode = FilterChipMode.Choice };
        var b = new FilterChip { Text = "B", Mode = FilterChipMode.Choice };
        group.AddChip(a);
        group.AddChip(a);
        group.AddChip(b);
        group.SelectionChanged += () => changed++;

        b.ActivateForTest();

        Assert.Equal(2, group.Chips.Count);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void RemovingTheFocusedChipFocusesItsNeighbour()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "A", Mode = FilterChipMode.Removable };
        var b = new FilterChip { Text = "B", Mode = FilterChipMode.Removable };
        group.AddChip(a);
        group.AddChip(b);
        var router = Host(group);
        router.SetFocus(b);

        group.RemoveChip(b);

        Assert.Same(a, router.FocusedControl);
    }
}
