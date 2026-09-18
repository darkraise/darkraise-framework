namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A leaf command must run after its menu is gone. Help › About opens a themed dialog that blocks in
/// its own message loop; a menu dismissed after Execute stayed on screen, holding capture and painting
/// its open bar item, for as long as the dialog was up.
/// </summary>
[Collection("ThemeManager")]
public class MenuDismissOrderTests
{
    public MenuDismissOrderTests() => ThemeManager.Initialize();

    private static MenuItem Leaf(string text, Action onExecute) =>
        new() { Text = text, Command = new Darkraise.Mvvm.RelayCommand(onExecute) };

    private static Menu BarWithDropdown(Action onExecute)
    {
        var file = new MenuItem { Text = "File" };
        file.Children.Add(Leaf("About", onExecute));
        var menu = new Menu { Width = 400, Height = 32 };
        menu.Items.Add(file);
        return menu;
    }

    private static int LocalXInItem(Menu menu, int index)
    {
        int x = 0;
        for (int i = 0; i < index; i++)
            x += menu.GetItemWidthForTest(menu.Items[i].Text);
        return x + menu.GetItemWidthForTest(menu.Items[index].Text) / 2;
    }

    private static MenuItemsView View(params MenuItem[] items)
    {
        var v = new MenuItemsView(items) { IsVisualNode = true };
        new Popover().Add(v);
        var size = v.MeasureOverride(new Size(400, 600));
        v.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        return v;
    }

    [Fact]
    public void MenuPopup_Keyboard_DismissesBeforeTheCommandRuns()
    {
        bool? openWhenRun = null;
        int openIndexWhenRun = 99;
        Menu? menu = null;
        menu = BarWithDropdown(() =>
        {
            openWhenRun = menu!.IsDropdownOpenForTest;
            openIndexWhenRun = menu.OpenIndexForTest;
        });
        menu.OpenDropdownForTest(0);
        var popup = menu.OpenPopupForTest!;
        popup.SetHighlightForTest(0);

        popup.HandleNavigationKeyForTest(VirtualKeys.Return);

        Assert.False(openWhenRun);
        Assert.Equal(-1, openIndexWhenRun);
    }

    [Fact]
    public void MenuPopup_LeafActivation_DismissesBeforeTheCommandRuns()
    {
        bool? openWhenRun = null;
        Menu? menu = null;
        menu = BarWithDropdown(() => openWhenRun = menu!.IsDropdownOpenForTest);
        menu.OpenDropdownForTest(0);

        menu.OpenPopupForTest!.ActivateIndexForTest(0);

        Assert.False(openWhenRun);
    }

    [Fact]
    public void MenuItemsView_Mouse_DismissesBeforeTheCommandRuns()
    {
        bool dismissed = false;
        bool? dismissedWhenRun = null;
        var v = View(Leaf("Profile", () => dismissedWhenRun = dismissed));
        v.Dismiss = () => dismissed = true;

        v.OnMouseDown(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);
        v.OnMouseUp(MouseButton.Left, 10, MenuItemsView.VerticalPad + 4);

        Assert.True(dismissedWhenRun);
    }

    [Fact]
    public void MenuItemsView_Keyboard_DismissesBeforeTheCommandRuns()
    {
        bool dismissed = false;
        bool? dismissedWhenRun = null;
        var v = View(Leaf("Profile", () => dismissedWhenRun = dismissed));
        v.Dismiss = () => dismissed = true;
        var keys = (IMenuKeyboardTarget)v;

        keys.HandleNavigationKey(VirtualKeys.Down);
        keys.HandleNavigationKey(VirtualKeys.Return);

        Assert.True(dismissedWhenRun);
    }

    [Fact]
    public void Menu_ChildlessBarItem_IsUnhighlightedBeforeItsCommandRuns()
    {
        int highlightWhenRun = 99;
        Menu? menu = null;
        menu = new Menu { Width = 400, Height = 32 };
        menu.Items.Add(Leaf("Run", () => highlightWhenRun = menu!.HighlightedIndexForTest));
        menu.OnMouseMove(LocalXInItem(menu, 0), menu.Height / 2);
        Assert.Equal(0, menu.HighlightedIndexForTest); // precondition: hover highlighted it

        menu.OpenDropdownForTest(0);

        Assert.Equal(-1, highlightWhenRun);
    }
}
