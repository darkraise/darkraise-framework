namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.5c (ON-7): the menu family made keyboard-operable — a shared highlight controller on
/// MenuPopup/MenuItemsView driven by forwarded keys, plus the Menu bar and the Alt/F10 + Shift+F10
/// entry seams. All tests are HWND-free: they construct popups (never <c>Show</c>) and drive the
/// nav handlers / router directly (creating a real popup HWND crashes the parallel suite).
/// </summary>
[Collection("ThemeManager")]
public class MenuKeyboardTests
{
    public MenuKeyboardTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text, RelayCommand? cmd = null, bool enabled = true) =>
        new()
        {
            Text = text,
            Command = cmd,
            IsEnabled = enabled,
        };

    private static MenuItem Parent(string text, params MenuItem[] children)
    {
        var item = new MenuItem { Text = text };
        item.Children.AddRange(children);
        return item;
    }

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    // ── MenuPopup: in-menu key map ──

    private static MenuPopup NewPopup(List<MenuItem> items, System.Action? onDismiss = null) => new(items, onDismiss);

    [Fact]
    public void MenuPopup_Down_FromNothing_LandsOnFirstEnabled_Up_LandsOnLast()
    {
        var popup = NewPopup([Leaf("A"), Leaf("B"), Leaf("C")]);
        Assert.True(popup.HandleNavigationKeyForTest(VirtualKeys.Down));
        Assert.Equal(0, popup.HighlightedIndexForTest);

        var popup2 = NewPopup([Leaf("A"), Leaf("B"), Leaf("C")]);
        popup2.HandleNavigationKeyForTest(VirtualKeys.Up);
        Assert.Equal(2, popup2.HighlightedIndexForTest);
    }

    [Fact]
    public void MenuPopup_DownUp_Wrap()
    {
        var popup = NewPopup([Leaf("A"), Leaf("B"), Leaf("C")]);
        popup.SetHighlightForTest(2);
        popup.HandleNavigationKeyForTest(VirtualKeys.Down);
        Assert.Equal(0, popup.HighlightedIndexForTest); // wrapped past the end

        popup.HandleNavigationKeyForTest(VirtualKeys.Up);
        Assert.Equal(2, popup.HighlightedIndexForTest); // wrapped past the start
    }

    [Fact]
    public void MenuPopup_Movement_SkipsDisabledAndSeparators()
    {
        var popup = NewPopup([Leaf("A"), MenuItem.Separator(), Leaf("Disabled", enabled: false), Leaf("D")]);
        popup.HandleNavigationKeyForTest(VirtualKeys.Down); // -1 → A(0)
        Assert.Equal(0, popup.HighlightedIndexForTest);
        popup.HandleNavigationKeyForTest(VirtualKeys.Down); // skip separator + disabled → D(3)
        Assert.Equal(3, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void MenuPopup_HomeEnd_JumpToFirstAndLastEnabled()
    {
        var popup = NewPopup([Leaf("Off", enabled: false), Leaf("A"), Leaf("B"), Leaf("Off2", enabled: false)]);
        popup.HandleNavigationKeyForTest(VirtualKeys.End);
        Assert.Equal(2, popup.HighlightedIndexForTest); // last enabled, not the disabled tail
        popup.HandleNavigationKeyForTest(VirtualKeys.Home);
        Assert.Equal(1, popup.HighlightedIndexForTest); // first enabled, not the disabled head
    }

    [Fact]
    public void MenuPopup_Enter_OnEnabledLeaf_RunsCommand_AndDismisses()
    {
        bool ran = false;
        bool dismissed = false;
        var popup = NewPopup([Leaf("A"), Leaf("Run", new RelayCommand(() => ran = true))], () => dismissed = true);
        popup.SetHighlightForTest(1);

        Assert.True(popup.HandleNavigationKeyForTest(VirtualKeys.Return));
        Assert.True(ran);
        Assert.True(dismissed);
    }

    [Fact]
    public void MenuPopup_RightOrEnter_OnParent_OpensSubmenu_HighlightsFirstRow()
    {
        var popup = NewPopup([Parent("More", Leaf("Sub1"), Leaf("Sub2"))]);
        popup.SetHighlightForTest(0);

        Assert.True(popup.HandleNavigationKeyForTest(VirtualKeys.Right));
        Assert.NotNull(popup.SubPopupForTest);
        Assert.Equal(0, popup.SubPopupForTest!.HighlightedIndexForTest); // first enabled child
    }

    [Fact]
    public void MenuPopup_Left_InSubmenu_ClosesIt_ParentStaysHighlighted()
    {
        var root = NewPopup([Parent("More", Leaf("Sub1"))]);
        root.SetHighlightForTest(0);
        var sub = NewPopup([Leaf("Sub1")]);
        root.AttachSubmenuForTest(sub);

        // The deepest popup is the submenu; Left closes it back to the parent.
        Assert.True(root.HandleNavigationKeyForTest(VirtualKeys.Left));
        Assert.Null(root.SubPopupForTest);
        Assert.Equal(0, root.HighlightedIndexForTest); // parent item stays highlighted
    }

    [Fact]
    public void MenuPopup_LeftRight_AtRoot_OnChildlessItem_ReturnFalse_ToBubble()
    {
        var popup = NewPopup([Leaf("A"), Leaf("B")]);
        popup.SetHighlightForTest(0);
        Assert.False(popup.HandleNavigationKeyForTest(VirtualKeys.Left));
        Assert.False(popup.HandleNavigationKeyForTest(VirtualKeys.Right));
    }

    [Fact]
    public void MenuPopup_Tab_Closes_AndReturnsFalse_SoRouterAdvancesFocus()
    {
        bool dismissed = false;
        var popup = NewPopup([Leaf("A")], () => dismissed = true);
        Assert.False(popup.HandleNavigationKeyForTest(VirtualKeys.Tab));
        Assert.True(dismissed);
    }

    [Fact]
    public void MenuPopup_TypeAhead_MovesHighlight()
    {
        var popup = NewPopup([Leaf("Apple"), Leaf("Banana"), Leaf("Cherry")]);
        Assert.True(popup.HandleNavigationCharForTest('b'));
        Assert.Equal(1, popup.HighlightedIndexForTest);
    }

    // ── MenuItemsView: same map, minus submenu ──

    private static MenuItemsView NewView(List<MenuItem> items, System.Action? dismiss = null)
    {
        var view = new MenuItemsView(items) { IsVisualNode = true };
        if (dismiss is not null)
            view.Dismiss = dismiss;
        var size = view.MeasureOverride(new Size(400, 600));
        view.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return view;
    }

    [Fact]
    public void MenuItemsView_DownUpHomeEnd_MoveHighlight_SkipDisabled()
    {
        var view = NewView([Leaf("A"), Leaf("Off", enabled: false), Leaf("C")]);
        var kb = (IMenuKeyboardTarget)view;
        kb.HandleNavigationKey(VirtualKeys.Down);
        Assert.Equal(0, view.HighlightedIndexForTest);
        kb.HandleNavigationKey(VirtualKeys.Down); // skip disabled → C(2)
        Assert.Equal(2, view.HighlightedIndexForTest);
        kb.HandleNavigationKey(VirtualKeys.Home);
        Assert.Equal(0, view.HighlightedIndexForTest);
        kb.HandleNavigationKey(VirtualKeys.End);
        Assert.Equal(2, view.HighlightedIndexForTest);
    }

    [Fact]
    public void MenuItemsView_RightLeft_AreConsumedNoOps()
    {
        var view = NewView([Leaf("A"), Leaf("B")]);
        var kb = (IMenuKeyboardTarget)view;
        kb.HandleNavigationKey(VirtualKeys.Down);
        int before = view.HighlightedIndexForTest;
        Assert.True(kb.HandleNavigationKey(VirtualKeys.Right)); // consumed
        Assert.True(kb.HandleNavigationKey(VirtualKeys.Left));
        Assert.Equal(before, view.HighlightedIndexForTest); // unchanged
    }

    [Fact]
    public void MenuItemsView_Enter_Activates_AndDismisses()
    {
        bool ran = false;
        bool dismissed = false;
        var view = NewView([Leaf("A"), Leaf("Run", new RelayCommand(() => ran = true))], () => dismissed = true);
        var kb = (IMenuKeyboardTarget)view;
        kb.HandleNavigationKey(VirtualKeys.Down);
        kb.HandleNavigationKey(VirtualKeys.Down); // → Run(1)
        Assert.True(kb.HandleNavigationKey(VirtualKeys.Return));
        Assert.True(ran);
        Assert.True(dismissed);
    }

    [Fact]
    public void MenuItemsView_Tab_Dismisses_ReturnsFalse()
    {
        bool dismissed = false;
        var view = NewView([Leaf("A")], () => dismissed = true);
        Assert.False(((IMenuKeyboardTarget)view).HandleNavigationKey(VirtualKeys.Tab));
        Assert.True(dismissed);
    }

    [Fact]
    public void MenuItemsView_KeyboardMove_ToOffscreenRow_ScrollsIntoView()
    {
        var items = new List<MenuItem>();
        for (int i = 0; i < 30; i++)
            items.Add(Leaf($"Item {i}"));
        var view = NewView(items);
        Assert.Equal(0, view.ScrollOffsetForTest);

        ((IMenuKeyboardTarget)view).HandleNavigationKey(VirtualKeys.End); // jump to the last row
        Assert.Equal(29, view.HighlightedIndexForTest);
        Assert.True(view.ScrollOffsetForTest > 0, $"expected a scroll to reveal row 29, offset={view.ScrollOffsetForTest}");
    }

    [Fact]
    public void MenuItemsView_TypeAhead_MovesHighlight()
    {
        var view = NewView([Leaf("Apple"), Leaf("Banana")]);
        Assert.True(((IMenuKeyboardTarget)view).HandleNavigationChar('b'));
        Assert.Equal(1, view.HighlightedIndexForTest);
    }

    // ── Router forwarding ──

    [Fact]
    public void Router_MenuOverlayTopmost_DownReachesMenu_ReturnsTrue()
    {
        var window = NewWindow();
        var router = Wire(window);
        var popup = NewPopup([Leaf("A"), Leaf("B")]);
        router.PushOverlay(popup);

        Assert.True(router.HandleKeyDown(VirtualKeys.Down));
        Assert.Equal(0, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void Router_HandleChar_DrivesTypeAhead()
    {
        var window = NewWindow();
        var router = Wire(window);
        var popup = NewPopup([Leaf("Apple"), Leaf("Banana")]);
        router.PushOverlay(popup);

        router.HandleChar('b');
        Assert.Equal(1, popup.HighlightedIndexForTest);
    }

    [Fact]
    public void Router_NonMenuPopoverTopmost_ArrowKeys_NotConsumed_BubbleToFocus()
    {
        // Regression guard: a plain (non-menu) popover must NOT eat arrow keys, so a hosted form's
        // focused control still handles them.
        var window = NewWindow();
        var router = Wire(window);
        var popover = new Popover(); // no Content → not a menu target
        router.PushOverlay(popover);

        var probe = new NavProbe { OwnerWindow = window };
        router.SetFocus(probe);

        Assert.False(router.HandleKeyDown(VirtualKeys.Down)); // overlay returns false → bubbles → probe false
        Assert.Equal(1, probe.KeyDownCalls);
    }

    [Fact]
    public void Router_TopmostOverlayIsMenu_ReflectsOverlayKind()
    {
        var window = NewWindow();
        var router = Wire(window);

        var popover = new Popover();
        router.PushOverlay(popover);
        Assert.False(router.TopmostOverlayIsMenu); // plain popover

        var popup = NewPopup([Leaf("A")]);
        router.PushOverlay(popup);
        Assert.True(router.TopmostOverlayIsMenu); // menu is now topmost
    }

    private sealed class NavProbe : Control
    {
        public int KeyDownCalls;

        public NavProbe() => Focusable = true;

        protected internal override bool OnKeyDown(int keyCode)
        {
            KeyDownCalls++;
            return false;
        }
    }

    // ── Menu bar ──

    private static Menu NewMenuBar()
    {
        var menu = new Menu();
        menu.Items.Add(Parent("File", Leaf("New"), Leaf("Open")));
        menu.Items.Add(Parent("Edit", Leaf("Cut"), Leaf("Copy")));
        menu.Items.Add(Parent("View", Leaf("Zoom")));
        return menu;
    }

    [Fact]
    public void MenuBar_LeftRight_MoveHighlight_Wrap_SkipDisabled()
    {
        var menu = new Menu();
        menu.Items.Add(Leaf("File"));
        menu.Items.Add(Leaf("Edit", enabled: false));
        menu.Items.Add(Leaf("View"));

        menu.OnKeyDown(VirtualKeys.Right); // -1 → File(0)
        Assert.Equal(0, menu.KeyboardIndexForTest);
        menu.OnKeyDown(VirtualKeys.Right); // skip disabled Edit → View(2)
        Assert.Equal(2, menu.KeyboardIndexForTest);
        menu.OnKeyDown(VirtualKeys.Right); // wrap → File(0)
        Assert.Equal(0, menu.KeyboardIndexForTest);
        menu.OnKeyDown(VirtualKeys.Left); // wrap back → View(2)
        Assert.Equal(2, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void MenuBar_DownOrEnter_OpensDropdown_HighlightsFirstRow()
    {
        var menu = NewMenuBar();
        Assert.False(menu.IsDropdownOpenForTest);

        menu.OnKeyDown(VirtualKeys.Down); // opens the first item's dropdown
        Assert.True(menu.IsDropdownOpenForTest);
        Assert.Equal(0, menu.OpenIndexForTest);
        Assert.Equal(0, menu.OpenPopupForTest!.HighlightedIndexForTest); // first dropdown row highlighted
    }

    [Fact]
    public void MenuBar_DropdownOpen_LeftRight_SwitchesToNeighborDropdown()
    {
        var menu = NewMenuBar();
        menu.OpenDropdownForTest(0, highlightFirst: true);
        Assert.Equal(0, menu.OpenIndexForTest);

        menu.OnKeyDown(VirtualKeys.Right); // neighbor-hop: close File, open Edit
        Assert.Equal(1, menu.OpenIndexForTest);
        Assert.Equal(0, menu.OpenPopupForTest!.HighlightedIndexForTest);
    }

    [Fact]
    public void MenuBar_RootMenuPopupLeft_BubblesToMenu_NeighborHop()
    {
        var window = NewWindow();
        var router = Wire(window);
        var menu = NewMenuBar();
        menu.OwnerWindow = window;
        router.SetFocus(menu);

        menu.OpenDropdownForTest(0, highlightFirst: true);
        var popup = menu.OpenPopupForTest!;
        router.PushOverlay(popup); // the open dropdown's root popup is topmost

        // Left goes to the popup first (root Left returns false), then bubbles to the focused Menu.
        Assert.True(router.HandleKeyDown(VirtualKeys.Left));
        Assert.Equal(2, menu.OpenIndexForTest); // File(0) → wrap left → View(2)
    }

    // ── Entry seams (Alt/F10, Shift+F10 / Apps) ──

    [Fact]
    public void AltEntersMenuBar_HighlightsFirst_SecondAltExits_RestoresPriorFocus()
    {
        var window = NewWindow();
        var router = Wire(window);
        var menu = NewMenuBar();
        menu.OwnerWindow = window;
        window.Add(menu);

        var prior = new NavProbe { OwnerWindow = window };
        router.SetFocus(prior);

        Assert.True(router.HandleSystemKeyDown(VirtualKeys.Alt, isRepeat: false, ctrlHeld: false));
        Assert.True(router.HandleSystemKeyUp(VirtualKeys.Alt));
        Assert.True(router.IsMenuBarActive);
        Assert.Same(menu, router.FocusedControl);
        Assert.Equal(0, menu.KeyboardIndexForTest);

        router.HandleSystemKeyDown(VirtualKeys.Alt, isRepeat: false, ctrlHeld: false);
        Assert.True(router.HandleSystemKeyUp(VirtualKeys.Alt)); // second Alt exits
        Assert.False(router.IsMenuBarActive);
        Assert.Same(prior, router.FocusedControl);
    }

    [Fact]
    public void MenuBarFocused_Esc_ExitsMenuBar_RestoresPriorFocus()
    {
        var window = NewWindow();
        var router = Wire(window);
        var menu = NewMenuBar();
        menu.OwnerWindow = window;
        window.Add(menu);

        var prior = new NavProbe { OwnerWindow = window };
        router.SetFocus(prior);
        router.HandleSystemKeyDown(VirtualKeys.F10, isRepeat: false, ctrlHeld: false); // enter via F10

        Assert.True(menu.OnKeyDown(VirtualKeys.Escape)); // Esc with no dropdown open exits
        Assert.False(router.IsMenuBarActive);
        Assert.Same(prior, router.FocusedControl);
    }

    [Fact]
    public void NoMenuInTree_Alt_NotConsumed()
    {
        var window = NewWindow();
        var router = Wire(window);
        Assert.False(router.HandleSystemKeyDown(VirtualKeys.Alt, isRepeat: false, ctrlHeld: false));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void ShiftF10_OpensFocusedControlsContextMenu_AnchoredAndFirstHighlighted()
    {
        var window = NewWindow();
        var router = Wire(window);

        var cm = new ContextMenu();
        cm.Items.Add(Leaf("Copy"));
        cm.Items.Add(Leaf("Paste"));

        var button = new Button { ContextMenu = cm, OwnerWindow = window };
        router.SetFocus(button);

        Assert.True(router.HandleShiftF10());
        Assert.NotNull(cm.PopupForTest);
        Assert.Equal(0, cm.PopupForTest!.HighlightedIndexForTest); // keyboard invocation highlights first
    }

    [Fact]
    public void AppsKey_OpensFocusedControlsContextMenu_ViaHandleKeyDown()
    {
        var window = NewWindow();
        var router = Wire(window);

        var cm = new ContextMenu();
        cm.Items.Add(Leaf("Copy"));
        var button = new Button { ContextMenu = cm, OwnerWindow = window };
        router.SetFocus(button);

        Assert.True(router.HandleKeyDown(VirtualKeys.Apps));
        Assert.NotNull(cm.PopupForTest);
    }

    [Fact]
    public void AppsKey_NoContextMenu_NotConsumedByContextPath()
    {
        var window = NewWindow();
        var router = Wire(window);
        var button = new Button { OwnerWindow = window }; // no ContextMenu
        router.SetFocus(button);

        Assert.False(router.HandleKeyDown(VirtualKeys.Apps));
    }
}
