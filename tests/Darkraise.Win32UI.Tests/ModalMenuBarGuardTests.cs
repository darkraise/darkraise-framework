namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ModalMenuBarGuardTests
{
    public ModalMenuBarGuardTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;
    private const int F10 = 0x79;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (Window Window, Menu Menu, InputRouter Router) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var menu = new Menu { Width = 400, Height = 32 };
        var top = new MenuItem { Text = "File" };
        top.Children.Add(new MenuItem { Text = "Item" });
        menu.Items.Add(top);
        window.Add(menu);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, menu, router);
    }

    private static (ModalDialog Dialog, Button Body) Open(Window window)
    {
        var body = new Button { Text = "In dialog" };
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        dialog.Content = body;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (dialog, body);
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
    }

    private static void AssertMenuRefused(InputRouter router, Control focused)
    {
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
        Assert.True(router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false));
        Assert.False(router.IsMenuBarActive);
        Assert.Same(focused, router.FocusedControl);
    }

    [Fact]
    public void UnderADialog_AltAndF10_LeaveTheMenuBarInactive()
    {
        var (window, _, router) = Wire();
        var (_, body) = Open(window);

        Assert.True(window.HasModalOverlay);
        AssertMenuRefused(router, body);
    }

    [Fact]
    public void AScopeWithNoOverlayBeneathIt_KeepsAltEnteringTheMenuBar()
    {
        var (window, _, router) = Wire();
        router.PushFocusScope(new FocusProbe());

        Assert.False(window.HasModalOverlay);
        TapAlt(router);
        Assert.True(router.IsMenuBarActive);

        Assert.True(router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false));
        Assert.False(router.IsMenuBarActive);
        Assert.True(router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false));
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void APopoverScopeAboveADialog_StillRefusesTheMenuBar()
    {
        var (window, _, router) = Wire();
        Open(window);
        var popover = new FocusProbe();
        router.PushFocusScope(popover, popover);

        AssertMenuRefused(router, popover);
    }

    [Fact]
    public void ClosingStackedDialogs_ReleasesTheMenuBarOnlyAfterTheLast()
    {
        var (window, _, router) = Wire();
        var (lower, lowerBody) = Open(window);
        var (upper, _) = Open(window);

        upper.IsOpen = false;
        Assert.Same(lowerBody, router.FocusedControl);
        AssertMenuRefused(router, lowerBody);

        lower.IsOpen = false;
        Assert.False(window.HasModalOverlay);
        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void ADialogFadingOut_StaysModalUntilTheFadeEnds()
    {
        var (window, _, _) = Wire();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var (dialog, _) = Open(window);
        ((IFrameTickable)dialog).OnFrameTick(10_000);

        dialog.IsOpen = false;
        Assert.True(window.HasModalOverlay);

        ((IFrameTickable)dialog).OnFrameTick(10_000);
        Assert.False(window.HasModalOverlay);
    }

    [Fact]
    public void ADialogFadingOut_LetsPointerInputReachTheShell()
    {
        var (window, _, _) = Wire();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var host = new Panel { IsVisualNode = true, OwnerWindow = window };
        var shell = new FocusProbe { IsVisualNode = true };
        host.Add(shell);
        var dialog = new ModalDialog { Dismissible = true };
        host.Add(dialog);
        dialog.IsOpen = true;
        host.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        shell.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        ((IFrameTickable)dialog).OnFrameTick(10_000);
        Assert.Same(dialog, HitTestEngine.HitTest(host, 400, 300));

        dialog.IsOpen = false;

        Assert.True(window.HasModalOverlay);
        Assert.Same(shell, HitTestEngine.HitTest(host, 400, 300));
    }

    [Fact]
    public void ADrawerDisposedWhileOpen_ReleasesTheModalQuery()
    {
        var (window, _, router) = Wire();
        var drawer = new Drawer { OwnerWindow = window, IsVisualNode = true };
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        drawer.IsOpen = true;
        Assert.True(window.HasModalOverlay);

        window.Add(drawer);
        window.Remove(drawer);
        Assert.False(window.HasModalOverlay);
        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void ClosingTheLastDialog_ReturnsFocusToTheControlBehindIt()
    {
        var (window, _, router) = Wire();
        var behind = new FocusProbe { IsVisualNode = true, OwnerWindow = window };
        window.Add(behind);
        behind.ArrangeOverride(new Rectangle(0, 40, 100, 30));
        router.SetFocus(behind);
        Assert.Same(behind, router.FocusedControl);
        var (dialog, body) = Open(window);
        Assert.Same(body, router.FocusedControl);

        dialog.IsOpen = false;

        Assert.Same(behind, router.FocusedControl);
    }

    [Fact]
    public void AWindowWithNoRouter_ReportsNoModalOverlay()
    {
        Assert.False(new Window().HasModalOverlay);
    }
}
