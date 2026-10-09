namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// P0.5. The ways a <see cref="ModalDialog"/> stops being shown, and what each must leave behind.
///
/// <para>A dialog disposed while open never runs the close path, so its focus scope stays on the
/// router's stack and every later key routes into a control that no longer exists. Popping it in
/// <c>OnDisposing</c> is not enough on its own: <c>ContainerControl.DisposeTree</c> nulls
/// <c>OwnerWindow</c> BEFORE calling <c>Dispose</c> (`:287-290`), so an <c>OnDisposing</c> that
/// resolves the router through <c>OwnerWindow</c> finds null every time and the pop is a silent
/// no-op. The dialog therefore remembers the router it pushed onto.</para>
///
/// <para>And the short-host throw this sub-project found: <c>CardRect</c> floors the card height at
/// <c>headerH + footerReserve</c> (56 + 60 with a Footer) but caps it at a <c>maxH</c> that shrinks
/// with the window, so <c>Math.Clamp(desiredH, 116, maxH)</c> raised once maxH fell below 116 —
/// on every layout pass of an open dialog on a short window.</para>
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogClosePathTests
{
    public ModalDialogClosePathTests() => ThemeManager.Initialize();

    // OwnerWindow is only ever set by Window.Show(), which a headless test must not call (the
    // framework throws on a real HWND from a worker thread), so it is assigned directly — the
    // FocusScopeTests / KeyBubblingTests pattern.
    private static (Window Window, InputRouter Router, ModalDialog Dialog) Open()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        dialog.Content = new Button { Text = "In dialog" };
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (window, router, dialog);
    }

    [Fact]
    public void Dispose_WhileOpen_PopsTheFocusScope()
    {
        var (window, router, dialog) = Open();
        Assert.True(router.HasFocusScope(dialog));

        window.Add(dialog);
        window.Remove(dialog); // DisposeTree -> Dispose -> OnDisposing

        Assert.False(router.HasFocusScope(dialog));
    }

    [Fact]
    public void OrdinaryClose_PopsTheScopeExactlyOnce()
    {
        // Paired positive for the test above: the normal path already pops, and the disposal pop must
        // not double-pop a scope that is already gone.
        var (_, router, dialog) = Open();
        Assert.True(router.HasFocusScope(dialog));

        dialog.IsOpen = false;
        Assert.False(router.HasFocusScope(dialog));

        dialog.Dispose();
        Assert.False(router.HasFocusScope(dialog));
    }

    [Fact]
    public void ClosedDialog_IsHitTestTransparent()
    {
        // A closing dialog must stop claiming its rect, or it blocks the surface underneath while
        // invisible — the "toolbar works, document does not" shape.
        var (_, _, dialog) = Open();
        Assert.False(dialog.IsHitTestTransparent);

        dialog.IsOpen = false;

        Assert.True(dialog.IsHitTestTransparent);
    }

    [Fact]
    public void ShortHost_LaysOutWithoutThrowing()
    {
        var window = new Window { Width = 600, Height = 120 };
        var dialog = new ModalDialog { Title = "Export frames" };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        dialog.Content = new Panel { Layout = new StackLayout(Orientation.Vertical, 10) };
        dialog.Footer = new Panel();

        // Was: ArgumentException "'116' cannot be greater than 76" out of Math.Clamp, raised from
        // inside ArrangeOverride, on every layout pass.
        dialog.ArrangeOverride(new Rectangle(0, 0, 600, 120));

        // Paired positive: a host with room still lays out, so this is not passing because the
        // dialog stopped laying out at all.
        var roomy = new ModalDialog { Title = "Export frames" };
        roomy.OwnerWindow = new Window { Width = 600, Height = 800 };
        roomy.IsVisualNode = true;
        roomy.Content = new Panel { Layout = new StackLayout(Orientation.Vertical, 10) };
        roomy.Footer = new Panel();
        roomy.ArrangeOverride(new Rectangle(0, 0, 600, 800));
        Assert.True(roomy.Width > 0);
    }
}
