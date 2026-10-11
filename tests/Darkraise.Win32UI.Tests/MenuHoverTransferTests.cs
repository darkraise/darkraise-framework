namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LP = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// Hover transfer between open menubar dropdowns. The root <c>MenuPopup</c> owns mouse capture, so the
/// bar never receives WM_MOUSEMOVE while a dropdown is open and the transfer has to be driven from the
/// popup's own miss branch. Only the DECISION is pinnable headlessly — the end-to-end path needs a real
/// popup HWND holding real capture, a real cursor and a running message pump, so the transfer itself is
/// covered by manual demo verification. Every point below is derived from the same
/// <c>DropdownPointForTest</c> mapping that positions the dropdown, never from hand-computed pixels.
/// </summary>
[Collection("ThemeManager")]
public class MenuHoverTransferTests
{
    public MenuHoverTransferTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text) => new() { Text = text };

    private static MenuItem Parent(string text, bool enabled = true)
    {
        var item = new MenuItem { Text = text, IsEnabled = enabled };
        item.Children.Add(Leaf(text + " child"));
        return item;
    }

    private static MenuItem CommandOnly(string text, Action onExecute) =>
        new() { Text = text, Command = new Darkraise.Mvvm.RelayCommand(onExecute) };

    private static Menu NewBar(params MenuItem[] items)
    {
        var menu = new Menu { Width = 400, Height = 32 };
        menu.Items.AddRange(items);
        return menu;
    }

    /// <summary>A bar arranged below other content and at a non-zero origin on BOTH axes, so its screen
    /// mapping is a real offset rather than an identity that would hide a missing conversion.</summary>
    private static Menu NewPositionedBar(params MenuItem[] items)
    {
        var menu = NewBar(items);
        var stack = new LP.StackPanel { Gap = LP.StackGap.None };
        stack.Add(new Panel { Height = 120 });
        stack.Add(menu);
        var root = new Panel { Width = 400, Height = 400 };
        root.Add(stack);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        root.ArrangeOverride(new Rectangle(37, 11, 400, 400));
        return menu;
    }

    /// <summary>Control-local X inside top-level item <paramref name="index"/>.</summary>
    private static int LocalXInItem(Menu menu, int index)
    {
        int x = 0;
        for (int i = 0; i < index; i++)
            x += menu.GetItemWidthForTest(menu.Items[i].Text);
        return x + menu.GetItemWidthForTest(menu.Items[index].Text) / 2;
    }

    /// <summary>Screen X of item <paramref name="index"/>'s left edge — the same value the dropdown for
    /// that item is opened at.</summary>
    private static int ItemScreenLeft(Menu menu, int index) => menu.DropdownPointForTest(index).X;

    /// <summary>Screen Y of the bar's bottom edge — where the dropdown is anchored, and the exclusive
    /// lower bound of the strip.</summary>
    private static int StripScreenBottom(Menu menu) => menu.DropdownPointForTest(0).Y;

    private static POINT ScreenPointInItem(Menu menu, int index) =>
        new()
        {
            X = ItemScreenLeft(menu, index) + menu.GetItemWidthForTest(menu.Items[index].Text) / 2,
            Y = StripScreenBottom(menu) - menu.Height / 2,
        };

    // ── Hover must only ever OPEN a top-level item, never act on one ──

    [Fact]
    public void Hover_OverACommandOnlyTopLevelItem_DoesNotExecuteItsCommand()
    {
        int executions = 0;
        var menu = NewBar(Parent("File"), CommandOnly("Run", () => executions++));
        menu.OpenDropdownForTest(0);
        Assert.True(menu.IsDropdownOpenForTest); // precondition: a dropdown is open, so a transfer is possible
        Assert.Equal(0, menu.OpenIndexForTest);

        menu.OnMouseMove(LocalXInItem(menu, 1), menu.Height / 2);

        Assert.Equal(0, executions);
        Assert.Equal(0, menu.OpenIndexForTest); // File's dropdown is untouched
    }

    [Fact]
    public void Hover_OverADisabledTopLevelItem_DoesNotOpenIt()
    {
        var menu = NewBar(Parent("File"), Parent("Edit", enabled: false));
        menu.OpenDropdownForTest(0);
        Assert.Equal(0, menu.OpenIndexForTest);

        menu.OnMouseMove(LocalXInItem(menu, 1), menu.Height / 2);

        Assert.Equal(0, menu.OpenIndexForTest);
    }

    [Fact]
    public void Hover_OverAnEnabledTopLevelItemWithChildren_SwitchesTheDropdown()
    {
        var menu = NewBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);
        Assert.Equal(0, menu.OpenIndexForTest);

        menu.OnMouseMove(LocalXInItem(menu, 1), menu.Height / 2);

        Assert.Equal(1, menu.OpenIndexForTest);
        Assert.True(menu.IsDropdownOpenForTest);
    }

    // ── The whole-bar screen hit test: three outcomes ──

    [Fact]
    public void TryHitBar_InsideAnItem_ReturnsThatItemsIndex()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"), Parent("View"));

        Assert.True(menu.TryHitBar(ScreenPointInItem(menu, 1), out int edit));
        Assert.Equal(1, edit);
        Assert.True(menu.TryHitBar(ScreenPointInItem(menu, 2), out int view));
        Assert.Equal(2, view);
    }

    [Fact]
    public void TryHitBar_AboveOrBelowTheStrip_IsOffTheBar()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        var inside = ScreenPointInItem(menu, 1);
        Assert.True(menu.TryHitBar(inside, out int onStrip)); // precondition: this X resolves on the strip
        Assert.Equal(1, onStrip);

        // Straight down into the open dropdown's own area, and straight up above the bar: the same
        // vertical column, so an X-only probe would report Edit at both.
        var below = new POINT { X = inside.X, Y = StripScreenBottom(menu) + 200 };
        var above = new POINT { X = inside.X, Y = StripScreenBottom(menu) - menu.Height - 1 };

        Assert.False(menu.TryHitBar(below, out _));
        Assert.False(menu.TryHitBar(above, out _));
    }

    [Fact]
    public void TryHitBar_OnTheStripPastTheLastItem_IsOnTheBarWithNothingToOpen()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        int stripY = StripScreenBottom(menu) - menu.Height / 2;
        int lastItemRight = ItemScreenLeft(menu, 1) + menu.GetItemWidthForTest("Edit");

        var gap = new POINT { X = lastItemRight + 4, Y = stripY };
        var farRight = new POINT { X = lastItemRight + 100_000, Y = stripY };

        // On the bar, but on no item — distinct from being off the bar entirely.
        Assert.True(menu.TryHitBar(gap, out int inGap));
        Assert.Equal(-1, inGap);
        Assert.False(menu.TryHitBar(farRight, out _));
    }

    [Fact]
    public void TryHitBar_OnADisabledOrCommandOnlyItem_IsOnTheBarWithNothingToOpen()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit", enabled: false), CommandOnly("Run", () => { }));

        Assert.True(menu.TryHitBar(ScreenPointInItem(menu, 0), out int navigable));
        Assert.Equal(0, navigable);

        Assert.True(menu.TryHitBar(ScreenPointInItem(menu, 1), out int disabled));
        Assert.Equal(-1, disabled);
        Assert.True(menu.TryHitBar(ScreenPointInItem(menu, 2), out int commandOnly));
        Assert.Equal(-1, commandOnly);
    }

    // ── Deferral bookkeeping ──

    [Fact]
    public void TryTransferHoverTo_WithNoRunningMessageLoop_QueuesNothing()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);
        var target = ScreenPointInItem(menu, 1);

        // Preconditions: everything except a running pump says "transfer to Edit".
        Assert.False(MessageLoop.IsRunning);
        Assert.True(menu.IsDropdownOpenForTest);
        Assert.True(menu.TryHitBar(target, out int index));
        Assert.Equal(1, index);
        Assert.NotEqual(index, menu.OpenIndexForTest);

        Assert.False(menu.TryTransferHoverTo(target));
        Assert.Equal(-1, menu.PendingTransferIndexForTest); // nothing left in the process-wide invoke queue
    }

    [Fact]
    public void ClaimTransferSlot_PostsOnce_AndLetsLaterSamplesRetarget()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"), Parent("View"));

        Assert.True(menu.ClaimTransferSlotForTest(1)); // first sample of a sweep must post
        Assert.Equal(1, menu.PendingTransferIndexForTest);

        Assert.False(menu.ClaimTransferSlotForTest(2)); // later samples must not post a second time
        Assert.Equal(2, menu.PendingTransferIndexForTest); // but they do retarget the pending transfer
    }

    [Fact]
    public void PendingTransfer_IsNotClearedByCloseDropdown()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);
        Assert.True(menu.ClaimTransferSlotForTest(1));

        menu.CloseDropdown(); // what a transfer's own ReleaseCapture re-enters through WM_CAPTURECHANGED
        Assert.False(menu.IsDropdownOpenForTest); // precondition: CloseDropdown really ran its body

        Assert.Equal(1, menu.PendingTransferIndexForTest);
    }

    // ── Committing a queued transfer ──

    [Fact]
    public void CommitHoverTransfer_ToAnotherNavigableItem_SwitchesTheOpenDropdown()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);

        menu.CommitHoverTransfer(1, ScreenPointInItem(menu, 1));

        Assert.Equal(1, menu.OpenIndexForTest);
        Assert.True(menu.IsDropdownOpenForTest);
    }

    [Fact]
    public void CommitHoverTransfer_WhenTheCursorMovedOn_DoesNotOpenTheStaleTarget()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"), Parent("View"));
        menu.OpenDropdownForTest(0);

        // The queued target is Edit, but the pointer reached View before the pump drained.
        menu.CommitHoverTransfer(1, ScreenPointInItem(menu, 2));
        Assert.Equal(0, menu.OpenIndexForTest);

        // The identical call with the cursor actually on Edit does transfer — so the setup above was
        // capable of transferring and the assertion behind it is not vacuous.
        menu.CommitHoverTransfer(1, ScreenPointInItem(menu, 1));
        Assert.Equal(1, menu.OpenIndexForTest);
    }

    [Fact]
    public void CommitHoverTransfer_OverTheAlreadyOpenItem_LeavesTheDropdownStanding()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);
        var popup = menu.OpenPopupForTest;
        Assert.NotNull(popup);

        menu.CommitHoverTransfer(0, ScreenPointInItem(menu, 0));

        Assert.Same(popup, menu.OpenPopupForTest); // not torn down and rebuilt
        Assert.Equal(0, menu.OpenIndexForTest);
    }

    [Fact]
    public void CommitHoverTransfer_AfterTheMenuClosed_DoesNotReopenIt()
    {
        var menu = NewPositionedBar(Parent("File"), Parent("Edit"));
        menu.OpenDropdownForTest(0);
        menu.CloseDropdown();
        Assert.False(menu.IsDropdownOpenForTest);

        menu.CommitHoverTransfer(1, ScreenPointInItem(menu, 1));

        Assert.False(menu.IsDropdownOpenForTest);
        Assert.Equal(-1, menu.OpenIndexForTest);
    }

    // ── Chains not opened by a menubar keep the old miss behaviour ──

    [Fact]
    public void ContextMenuShapedChain_OnMiss_StillJustClearsTheMouseHighlight()
    {
        // A ContextMenu / tab-overflow popup has a plain Trigger, so the bar probe must never engage.
        var popup = new MenuPopup([Leaf("Cut"), Leaf("Copy")], null) { Trigger = new Button() };
        popup.SetMouseHighlightForTest(1);
        Assert.Equal(1, popup.HighlightedIndexForTest);

        popup.SimulateMouseMissForTest();

        Assert.Equal(-1, popup.HighlightedIndexForTest);
    }
}
