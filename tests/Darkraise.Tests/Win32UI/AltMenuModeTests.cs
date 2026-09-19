namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class AltMenuModeTests
{
    public AltMenuModeTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;
    private const int F10 = 0x79;
    private const int KeyF = 0x46;

    private static (Window Window, Menu Menu, InputRouter Router) Wire(bool withMenu = true)
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        foreach (var title in new[] { "File", "Edit" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item" });
            menu.Items.Add(top);
        }
        if (withMenu)
            window.Add(menu);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, menu, router);
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
    }

    [Fact]
    public void AltPress_OnlyArms_AndReleaseEnters()
    {
        var (_, menu, router) = Wire();

        Assert.True(router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false));
        Assert.True(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);

        Assert.True(router.HandleSystemKeyUp(Alt));
        Assert.True(router.IsMenuBarActive);
        Assert.False(router.IsAltArmedForTest);
        Assert.Same(menu, router.FocusedControl);
        Assert.Equal(0, menu.KeyboardIndexForTest);
    }

    [Fact]
    public void SecondTap_Exits()
    {
        var (_, _, router) = Wire();
        TapAlt(router);

        TapAlt(router);

        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void RepeatKeyDowns_ChangeNothing()
    {
        var (_, _, router) = Wire();
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        for (int i = 0; i < 3; i++)
            Assert.True(router.HandleSystemKeyDown(Alt, isRepeat: true, ctrlHeld: false));

        Assert.True(router.IsAltArmedForTest);
        Assert.False(router.IsMenuBarActive);
        Assert.True(router.HandleSystemKeyUp(Alt));
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void RepeatWithoutAPress_NeverArms()
    {
        var (_, _, router) = Wire();

        Assert.True(router.HandleSystemKeyDown(Alt, isRepeat: true, ctrlHeld: false));

        Assert.False(router.HandleSystemKeyUp(Alt));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void AltPlusLetter_DoesNotEnter()
    {
        var (_, _, router) = Wire();
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);

        Assert.False(router.HandleSystemKeyDown(KeyF, isRepeat: false, ctrlHeld: false));

        Assert.False(router.HandleSystemKeyUp(Alt));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void CtrlHeld_AltGr_NeverArms()
    {
        var (_, _, router) = Wire();

        Assert.True(router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: true));

        Assert.False(router.IsAltArmedForTest);
        Assert.False(router.HandleSystemKeyUp(Alt));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void MouseDown_EvenOnNothing_Disarms()
    {
        var (_, _, router) = Wire();
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);

        router.HandleMouseDown(MouseButton.Left, 5000, 5000);

        Assert.False(router.IsAltArmedForTest);
        Assert.False(router.HandleSystemKeyUp(Alt));
    }

    [Fact]
    public void DisarmAlt_CancelsAPendingPress()
    {
        var (_, _, router) = Wire();
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);

        router.DisarmAlt();

        Assert.False(router.HandleSystemKeyUp(Alt));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void F10_TogglesOnKeyDown_AndIgnoresRepeats()
    {
        var (_, _, router) = Wire();

        Assert.True(router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false));
        Assert.True(router.IsMenuBarActive);

        Assert.True(router.HandleSystemKeyDown(F10, isRepeat: true, ctrlHeld: false));
        Assert.True(router.IsMenuBarActive);

        router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false);
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void NoMenu_AltIsNotConsumed()
    {
        var (_, _, router) = Wire(withMenu: false);

        Assert.False(router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false));
        Assert.False(router.HandleSystemKeyUp(Alt));
    }

    [Fact]
    public void Alt_WithAKeyboardOpenedDropdown_ClosesItAndExits()
    {
        var (_, menu, router) = Wire();
        TapAlt(router);
        menu.OnKeyDown(VirtualKeys.Down);
        Assert.True(menu.IsDropdownOpen);

        TapAlt(router);

        Assert.False(menu.IsDropdownOpen);
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void Alt_WithAMouseOpenedDropdown_ClosesItWithoutEntering()
    {
        var (_, menu, router) = Wire();
        menu.OpenDropdownForTest(0);

        TapAlt(router);

        Assert.False(menu.IsDropdownOpen);
        Assert.False(router.IsMenuBarActive);
    }
}
