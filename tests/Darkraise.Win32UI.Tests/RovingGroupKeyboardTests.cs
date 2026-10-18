namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.5a (S-6 keyboard half, S-8, A-17 keyboard half): arrow-key navigation for the three
/// linear-group controls — RadioGroup's roving tab stop, SegmentedControl's arrow-moves-selection,
/// and ButtonGroup's Left/Right focus convenience. Structural extras (RadioGroup label/validation
/// slots, layouts, ButtonGroup's fused-segment rebuild) are explicitly out of scope — Phase 7/7.1.
/// </summary>
[Collection("ThemeManager")]
public class RovingGroupKeyboardTests
{
    public RovingGroupKeyboardTests() => ThemeManager.Initialize();

    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;
    private const int VkHome = 0x24;
    private const int VkEnd = 0x23;
    private const int VkSpace = 0x20;

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    // ── RadioGroup ──

    private static RadioGroup ThreeOptionGroup(Window window)
    {
        var group = new RadioGroup { IsVisualNode = true };
        group.OwnerWindow = window;
        group.AddOption("Comfortable", "comfortable");
        group.AddOption("Compact", "compact");
        group.AddOption("Default", "default");
        return group;
    }

    [Fact]
    public void RadioGroup_IsOneTabStop_ChildRadioButtonsAreNotFocusable()
    {
        var (window, _) = WireWindow();
        var group = ThreeOptionGroup(window);

        Assert.True(group.Focusable);
        Assert.All(group.Children, c => Assert.False(c.Focusable));
    }

    [Fact]
    public void RadioGroup_TabKey_EntersOnTheGroup_NotAChildOption()
    {
        // Behavioral companion to RadioGroup_IsOneTabStop_ChildRadioButtonsAreNotFocusable — drives
        // the actual FocusManager/InputRouter Tab traversal end to end (real Parent-chain, not just
        // the Focusable flags) to confirm Tab lands on the group as a single stop.
        var (window, router) = WireWindow();
        // FocusManager.GetNextFocusable only collects IsVisualNode controls — a plain
        // Window.Add() doesn't propagate that flag unless the window itself is a visual node
        // (see ContainerControl.Add), so both direct children opt in explicitly.
        var before = new Button { IsVisualNode = true };
        window.Add(before);
        var group = new RadioGroup { IsVisualNode = true };
        window.Add(group);
        group.AddOption("Comfortable", "comfortable");
        group.AddOption("Compact", "compact");

        router.SetFocus(before, focusVisible: true);
        Assert.True(router.HandleTabKey(ctrl: false, shift: false));

        Assert.Same(group, router.FocusedControl);
    }

    [Fact]
    public void RadioGroup_Select_MovesTheFocusRingWithTheSelection()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);
        Assert.True(group.Children[0].IsFocusVisible);

        group.Select("default");

        Assert.False(group.Children[0].IsFocusVisible);
        Assert.True(group.Children[2].IsFocusVisible);
    }

    [Fact]
    public void RadioGroup_DownArrow_MovesToNextOption_AndSelectsIt()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkDown));

        Assert.Equal("compact", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_DownArrow_WrapsFromLastToFirst()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        router.HandleKeyDown(VkDown); // -> compact
        router.HandleKeyDown(VkDown); // -> default
        Assert.Equal("default", group.SelectedValue);

        Assert.True(router.HandleKeyDown(VkDown)); // wraps -> comfortable
        Assert.Equal("comfortable", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_UpArrow_WrapsFromFirstToLast()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkUp)); // wraps -> default (last)
        Assert.Equal("default", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_RightArrow_BehavesLikeDown_LeftArrow_BehavesLikeUp()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        router.HandleKeyDown(VkRight);
        Assert.Equal("compact", group.SelectedValue);

        router.HandleKeyDown(VkLeft);
        Assert.Equal("comfortable", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_HomeEnd_JumpToFirstAndLast()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkEnd));
        Assert.Equal("default", group.SelectedValue);

        Assert.True(router.HandleKeyDown(VkHome));
        Assert.Equal("comfortable", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_DisabledOption_IsSkippedByArrowNavigation()
    {
        var (window, router) = WireWindow();
        var group = new RadioGroup { IsVisualNode = true };
        group.OwnerWindow = window;
        group.AddOption("A", "a");
        group.AddOption("B (disabled)", "b");
        group.AddOption("C", "c");
        ((RadioButton)group.Children[1]).Enabled = false;

        router.SetFocus(group, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkDown)); // A -> should skip disabled B -> C
        Assert.Equal("c", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_Space_SelectsFocusedOption()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);
        router.SetFocus(group, focusVisible: true);

        router.HandleKeyDown(VkDown); // focus + select "compact"
        Assert.Equal("compact", group.SelectedValue);

        Assert.True(router.HandleKeyDown(VkSpace));
        Assert.Equal("compact", group.SelectedValue); // idempotent re-select
    }

    [Fact]
    public void RadioGroup_MouseClick_SelectsOption_AndSyncsFocusIndexForSubsequentArrow()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);

        // Simulate a mouse click landing on the middle option directly (mirrors how
        // InputRouter.HandleMouseUp invokes OnClick on the hit-tested control).
        var middle = (RadioButton)group.Children[1];
        middle.OnClick();

        Assert.Equal("compact", group.SelectedValue);

        // Now drive keyboard through the router — if the mouse click hadn't synced the
        // group's internal focus index to the clicked option, Down would move from the
        // stale default (index 0) to "compact" again instead of advancing to "default".
        router.SetFocus(group, focusVisible: true);
        Assert.True(router.HandleKeyDown(VkDown));
        Assert.Equal("default", group.SelectedValue);
    }

    [Fact]
    public void RadioGroup_TabFocus_ShowsFocusRing_OnlyOnFocusIndexOption()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);

        router.SetFocus(group, focusVisible: true);
        router.HandleKeyDown(VkDown); // focus index -> 1 ("compact")

        Assert.False(((RadioButton)group.Children[0]).IsFocusVisible);
        Assert.True(((RadioButton)group.Children[1]).IsFocusVisible);
        Assert.False(((RadioButton)group.Children[2]).IsFocusVisible);
    }

    [Fact]
    public void RadioGroup_LosingFocus_ClearsFocusRingFromAllOptions()
    {
        var (window, router) = WireWindow();
        var group = ThreeOptionGroup(window);

        router.SetFocus(group, focusVisible: true);
        router.HandleKeyDown(VkDown);
        Assert.True(((RadioButton)group.Children[1]).IsFocusVisible);

        router.SetFocus(null);
        Assert.False(((RadioButton)group.Children[1]).IsFocusVisible);
    }

    [Fact]
    public void StandaloneRadioButton_OutsideRadioGroup_StaysIndividuallyFocusable()
    {
        // Compatibility guard (brief-mandated check): RadioGroup's restructure sets Focusable=false
        // only on buttons IT constructs via AddOption. A RadioButton created directly (the demo's
        // GroupName-based grouping pattern in SelectionDemos.cs) must be unaffected.
        var standalone = new RadioButton { Text = "Express shipping", GroupName = "shipping" };
        Assert.True(standalone.Focusable);
    }

    // ── SegmentedControl ──

    private static SegmentedControl ThreeItemSegmented(Window window, Orientation orientation = Orientation.Horizontal)
    {
        var seg = new SegmentedControl { IsVisualNode = true, Orientation = orientation };
        seg.OwnerWindow = window;
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.AddItem("Month");
        seg.SelectedIndex = 0;
        return seg;
    }

    [Fact]
    public void SegmentedControl_RightArrow_MovesSelection_WithWrap()
    {
        var (window, router) = WireWindow();
        var seg = ThreeItemSegmented(window);
        router.SetFocus(seg, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkRight));
        Assert.Equal(1, seg.SelectedIndex);

        router.HandleKeyDown(VkRight);
        Assert.Equal(2, seg.SelectedIndex);

        Assert.True(router.HandleKeyDown(VkRight)); // wraps
        Assert.Equal(0, seg.SelectedIndex);
    }

    [Fact]
    public void SegmentedControl_LeftArrow_MovesSelection_WithWrap()
    {
        var (window, router) = WireWindow();
        var seg = ThreeItemSegmented(window);
        router.SetFocus(seg, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkLeft)); // wraps backward from 0
        Assert.Equal(2, seg.SelectedIndex);
    }

    [Fact]
    public void SegmentedControl_HomeEnd_JumpToFirstAndLast()
    {
        var (window, router) = WireWindow();
        var seg = ThreeItemSegmented(window);
        router.SetFocus(seg, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkEnd));
        Assert.Equal(2, seg.SelectedIndex);

        Assert.True(router.HandleKeyDown(VkHome));
        Assert.Equal(0, seg.SelectedIndex);
    }

    [Fact]
    public void SegmentedControl_Vertical_UsesUpDown_NotLeftRight()
    {
        var (window, router) = WireWindow();
        var seg = ThreeItemSegmented(window, Orientation.Vertical);
        router.SetFocus(seg, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkDown));
        Assert.Equal(1, seg.SelectedIndex);

        // Left/Right are the wrong axis while vertical — must not move selection.
        Assert.False(seg.OnKeyDown(VkRight));
        Assert.Equal(1, seg.SelectedIndex);
    }

    [Fact]
    public void SegmentedControl_Horizontal_UpDown_DoNotMoveSelection()
    {
        var seg = new SegmentedControl { Orientation = Orientation.Horizontal };
        seg.AddItem("Day");
        seg.AddItem("Week");
        seg.SelectedIndex = 0;

        Assert.False(seg.OnKeyDown(VkDown));
        Assert.Equal(0, seg.SelectedIndex);
    }

    // ── ButtonGroup ──

    private static (ButtonGroup Group, Button First, Button Second, Button Third) ThreeButtonGroup(Window window)
    {
        var group = new ButtonGroup { IsVisualNode = true };
        group.OwnerWindow = window;
        var b1 = new Button { Text = "Copy" };
        var b2 = new Button { Text = "Cut" };
        var b3 = new Button { Text = "Paste" };
        group.Add(b1);
        group.Add(b2);
        group.Add(b3);
        return (group, b1, b2, b3);
    }

    [Fact]
    public void ButtonGroup_RightArrow_MovesFocusToNextSiblingButton()
    {
        var (window, router) = WireWindow();
        var (_, b1, b2, _) = ThreeButtonGroup(window);
        router.SetFocus(b1, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkRight));
        Assert.Same(b2, router.FocusedControl);
    }

    [Fact]
    public void ButtonGroup_LeftArrow_MovesFocusToPreviousSiblingButton()
    {
        var (window, router) = WireWindow();
        var (_, _, b2, b3) = ThreeButtonGroup(window);
        router.SetFocus(b3, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkLeft));
        Assert.Same(b2, router.FocusedControl);
    }

    [Fact]
    public void ButtonGroup_RightArrow_AtLastSegment_DoesNotWrap()
    {
        var (window, router) = WireWindow();
        var (_, _, _, b3) = ThreeButtonGroup(window);
        router.SetFocus(b3, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkRight)); // claimed, but no movement past the end
        Assert.Same(b3, router.FocusedControl);
    }

    [Fact]
    public void ButtonGroup_LeftArrow_AtFirstSegment_DoesNotWrap()
    {
        var (window, router) = WireWindow();
        var (_, b1, _, _) = ThreeButtonGroup(window);
        router.SetFocus(b1, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkLeft));
        Assert.Same(b1, router.FocusedControl);
    }

    [Fact]
    public void ButtonGroup_ArrowMovement_NeverFiresClick()
    {
        var (window, router) = WireWindow();
        var (_, b1, b2, _) = ThreeButtonGroup(window);
        int clicks = 0;
        b1.Click += () => clicks++;
        b2.Click += () => clicks++;
        router.SetFocus(b1, focusVisible: true);

        router.HandleKeyDown(VkRight);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void ButtonGroup_DisabledSibling_IsSkippedByArrowFocus()
    {
        var (window, router) = WireWindow();
        var (_, b1, b2, b3) = ThreeButtonGroup(window);
        b2.Enabled = false;
        router.SetFocus(b1, focusVisible: true);

        Assert.True(router.HandleKeyDown(VkRight));
        Assert.Same(b3, router.FocusedControl);
    }
}
