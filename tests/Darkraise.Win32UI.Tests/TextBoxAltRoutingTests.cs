namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TextBoxAltRoutingTests
{
    public TextBoxAltRoutingTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;
    private const int KeyF = 0x46;

    private static (Window Window, InputRouter Router) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        var file = new MenuItem { Text = "File" };
        file.Children.Add(new MenuItem { Text = "Item" });
        menu.Items.Add(file);
        window.Add(menu);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    [Fact]
    public void AltTap_FromTheEdit_EntersTheMenuBar()
    {
        var (window, router) = Wire();

        Assert.True(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, Alt, (IntPtr)0x20380001));
        Assert.True(TextBox.RouteSystemKey(window, NativeConstants.WM_KEYUP, Alt, unchecked((IntPtr)0xC0380001L)));

        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void SysKeyUp_FromTheEdit_AlsoReleases()
    {
        var (window, router) = Wire();
        TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, Alt, (IntPtr)0x20380001);

        Assert.True(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYUP, Alt, unchecked((IntPtr)0xC0380001L)));

        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void OtherSystemKey_KeepsNativeHandling_AndDisarms()
    {
        var (window, router) = Wire();
        TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, Alt, (IntPtr)0x20380001);

        Assert.False(TextBox.RouteSystemKey(window, NativeConstants.WM_SYSKEYDOWN, KeyF, (IntPtr)0x20210001));

        Assert.False(router.IsAltArmedForTest);
        Assert.False(TextBox.RouteSystemKey(window, NativeConstants.WM_KEYUP, Alt, unchecked((IntPtr)0xC0380001L)));
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void NoWindow_LeavesTheKeyToTheEdit() =>
        Assert.False(TextBox.RouteSystemKey(null, NativeConstants.WM_SYSKEYDOWN, Alt, (IntPtr)0x20380001));
}
