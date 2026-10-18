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
    public void MultiSelectionAllowsSeveral()
    {
        var group = new FilterChipGroup();
        var a = new FilterChip { Text = "Mine" };
        var b = new FilterChip { Text = "Starred" };
        group.AddChip(a);
        group.AddChip(b);

        a.ActivateForTest();
        b.ActivateForTest();

        Assert.True(a.IsSelected);
        Assert.True(b.IsSelected);
        Assert.True(a.Focusable);
        Assert.True(b.Focusable);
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
