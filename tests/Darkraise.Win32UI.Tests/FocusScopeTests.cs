namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.2 (MS-1): <see cref="InputRouter"/>'s focus-scope stack. While one or more scopes are
/// pushed, Tab/Shift+Tab traversal is confined to the topmost scope's subtree instead of the
/// whole window — <see cref="ModalDialog"/> and <see cref="Drawer"/> push their root on open and
/// pop it on close, trapping keyboard focus inside whatever overlay is open. Each push also
/// captures the pre-open <see cref="InputRouter.FocusedControl"/> to restore on pop, replacing
/// what used to be a duplicated <c>_restoreFocus</c> field/method pair on every overlay control.
/// </summary>
[Collection("ThemeManager")]
public class FocusScopeTests
{
    public FocusScopeTests() => ThemeManager.Initialize();

    private const int VK_TAB = 0x09;

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    // ── Direct InputRouter stack mechanics ──

    [Fact]
    public void PushFocusScope_FocusesFirstFocusableControlInScope()
    {
        var window = NewWindow();
        var router = Wire(window);
        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        var a = new FocusProbe();
        var b = new FocusProbe();
        scope.Add(a);
        scope.Add(b);

        router.PushFocusScope(scope);

        Assert.Equal(a, router.FocusedControl);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PushFocusScope_ShowsTheRingOnlyWhenAKeyOpenedTheScope(bool byKeyboard)
    {
        var window = NewWindow();
        var router = Wire(window);
        var scope = new ContainerControl { OwnerWindow = window, IsVisualNode = true };
        var first = new FocusProbe();
        scope.Add(first);
        if (byKeyboard)
            router.MarkKeyboardInput();

        router.PushFocusScope(scope);

        Assert.Equal(first, router.FocusedControl);
        Assert.Equal(byKeyboard, first.IsFocusVisible);
    }

    [Fact]
    public void PushFocusScope_ScopeRootItselfFocusable_BecomesInitialFocus()
    {
        // Mirrors ModalDialog/Drawer: the scope root is itself Focusable, so it's element 0 in
        // document order (CollectFocusable visits the node before its children) and wins.
        var window = NewWindow();
        var router = Wire(window);
        var scope = new ContainerControl { Focusable = true };
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());

        router.PushFocusScope(scope);

        Assert.Equal(scope, router.FocusedControl);
    }

    [Fact]
    public void HandleKeyDown_PlainTab_UsesTopScopeAsRoot_ViaRealEntryPoint()
    {
        // End-to-end through the public entry point (reads live, unheld modifier state) — a
        // background control outside the scope is never reached even via the real HandleKeyDown
        // path, not just the internal HandleTabKey seam exercised by the rest of this file.
        var window = NewWindow();
        var router = Wire(window);
        var background = new FocusProbe();
        background.OwnerWindow = window;
        background.IsVisualNode = true;

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());
        router.PushFocusScope(scope);

        Assert.True(router.HandleKeyDown(VK_TAB));
        Assert.NotEqual(background, router.FocusedControl);
    }

    [Fact]
    public void Tab_ScopedToTopScope_NeverReachesControlOutsideIt()
    {
        var window = NewWindow();
        var router = Wire(window);

        var background = new FocusProbe();
        background.OwnerWindow = window;
        background.IsVisualNode = true;

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        var inScope = new FocusProbe();
        scope.Add(inScope);

        router.PushFocusScope(scope);
        Assert.Equal(inScope, router.FocusedControl); // only focusable control in scope

        // Cycling Tab any number of times must never land on the background control — the
        // pre-4.2 bug let Tab walk the whole window (root == _window) even with a modal open.
        for (int i = 0; i < 5; i++)
        {
            Assert.True(router.HandleTabKey(ctrl: false, shift: false));
            Assert.NotEqual(background, router.FocusedControl);
            Assert.Equal(inScope, router.FocusedControl); // single-item scope cycles to itself
        }
    }

    [Fact]
    public void ShiftTab_WithinScope_WrapsToLastFocusable()
    {
        var window = NewWindow();
        var router = Wire(window);
        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        var a = new FocusProbe();
        var b = new FocusProbe();
        scope.Add(a);
        scope.Add(b);

        router.PushFocusScope(scope); // initial focus -> a
        Assert.Equal(a, router.FocusedControl);

        Assert.True(router.HandleTabKey(ctrl: false, shift: true));

        Assert.Equal(b, router.FocusedControl); // shift+tab from the first item wraps to the last
    }

    [Fact]
    public void PopFocusScope_RestoresPreOpenFocusedControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new FocusProbe();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());

        router.PushFocusScope(scope);
        Assert.NotEqual(trigger, router.FocusedControl);

        router.PopFocusScope(scope);

        Assert.Equal(trigger, router.FocusedControl);
    }

    [Fact]
    public void PopFocusScope_FocusMovedOutsideScope_DoesNotStealItBack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new FocusProbe();
        var elsewhere = new FocusProbe();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        elsewhere.OwnerWindow = window;
        elsewhere.IsVisualNode = true;
        router.SetFocus(trigger);

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());
        router.PushFocusScope(scope);

        // Something moved focus outside the scope by the time it closes (app code, not Tab).
        router.SetFocus(elsewhere);

        router.PopFocusScope(scope);

        Assert.Equal(elsewhere, router.FocusedControl); // must not be overridden back to trigger
    }

    [Fact]
    public void PopFocusScope_UnknownScope_IsNoOp()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new FocusProbe();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var neverPushed = new ContainerControl();

        router.PopFocusScope(neverPushed); // must not throw, must not touch focus

        Assert.Equal(trigger, router.FocusedControl);
    }

    [Fact]
    public void PushFocusScope_EmptyScope_TabIsNoOp()
    {
        var window = NewWindow();
        var router = Wire(window);
        var background = new FocusProbe();
        background.OwnerWindow = window;
        background.IsVisualNode = true;
        router.SetFocus(background);

        // A scope root with no focusable descendants and not itself Focusable.
        var emptyScope = new ContainerControl();
        emptyScope.OwnerWindow = window;
        emptyScope.IsVisualNode = true;

        router.PushFocusScope(emptyScope);
        Assert.Equal(background, router.FocusedControl); // "focus stays where it was"

        bool handled = router.HandleTabKey(ctrl: false, shift: false);

        Assert.True(handled); // Tab is still consumed — it must not escape to the background
        Assert.Equal(background, router.FocusedControl); // but nothing moved
    }

    [Fact]
    public void StackedScopes_TopScopeWins_ClosingTopRestoresSchemeBeneath()
    {
        var window = NewWindow();
        var router = Wire(window);

        var outerScope = new ContainerControl();
        outerScope.OwnerWindow = window;
        outerScope.IsVisualNode = true;
        var outerControl = new FocusProbe();
        outerScope.Add(outerControl);
        router.PushFocusScope(outerScope);
        Assert.Equal(outerControl, router.FocusedControl);

        var innerScope = new ContainerControl();
        innerScope.OwnerWindow = window;
        innerScope.IsVisualNode = true;
        var innerA = new FocusProbe();
        var innerB = new FocusProbe();
        innerScope.Add(innerA);
        innerScope.Add(innerB);
        router.PushFocusScope(innerScope);
        Assert.Equal(innerA, router.FocusedControl); // top scope wins over outer

        // Tab inside the inner (top) scope never reaches the outer scope's control.
        router.HandleTabKey(ctrl: false, shift: false);
        Assert.Equal(innerB, router.FocusedControl);
        router.HandleTabKey(ctrl: false, shift: false);
        Assert.Equal(innerA, router.FocusedControl); // wraps within inner only

        router.PopFocusScope(innerScope);

        Assert.Equal(outerControl, router.FocusedControl); // restored to what was focused pre-inner-push

        // Now Tab is scoped to the outer scope again.
        router.HandleTabKey(ctrl: false, shift: false);
        Assert.Equal(outerControl, router.FocusedControl); // single-item outer scope cycles to itself
    }

    [Fact]
    public void OutOfOrderClose_PoppingNonTopScope_DoesNotCorruptStack()
    {
        var window = NewWindow();
        var router = Wire(window);

        var scopeA = new ContainerControl();
        scopeA.OwnerWindow = window;
        scopeA.IsVisualNode = true;
        var aControl = new FocusProbe();
        scopeA.Add(aControl);
        router.PushFocusScope(scopeA);

        var scopeB = new ContainerControl();
        scopeB.OwnerWindow = window;
        scopeB.IsVisualNode = true;
        var bControl = new FocusProbe();
        scopeB.Add(bControl);
        router.PushFocusScope(scopeB);
        Assert.Equal(bControl, router.FocusedControl);

        // Close A (the non-top scope) while B is still open — must not disturb B's traversal
        // or steal focus back to A's restore target.
        router.PopFocusScope(scopeA);

        Assert.Equal(bControl, router.FocusedControl); // untouched — B still owns live focus
        router.HandleTabKey(ctrl: false, shift: false);
        Assert.Equal(bControl, router.FocusedControl); // still scoped to B (single item)

        // B is now the only (and top) scope left; closing it must restore normally — to
        // whatever was focused right before B was pushed, which was A's control (A was still
        // the active scope when B opened).
        router.PopFocusScope(scopeB);
        Assert.Equal(aControl, router.FocusedControl);
    }

    [Fact]
    public void PushFocusScope_ReopeningAlreadyPushedScope_IsIdempotent()
    {
        // An overlay re-opened before its close animation popped it (rapid IsOpen toggling)
        // must not stack a duplicate entry — that would leak a phantom scope that a later,
        // single Pop can never fully remove.
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new FocusProbe();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());

        router.PushFocusScope(scope);
        router.PushFocusScope(scope); // re-push while still open — must be a no-op

        router.PopFocusScope(scope); // a single pop must fully remove it

        Assert.Equal(trigger, router.FocusedControl); // restored — no phantom entry left behind
        router.HandleTabKey(ctrl: false, shift: false);
        Assert.Equal(trigger, router.FocusedControl); // Tab no longer scoped — the stack is empty
    }

    // ── Real overlay controls (ModalDialog / Drawer push/pop wiring) ──
    // Mirrors KeyBubblingTests.ArrangeOpenDialog: OwnerWindow is only set by Window.Show()
    // (never in a headless test), so it's assigned directly, before Content, so Add() propagates
    // it to the child subtree.

    private static (Window Window, InputRouter Router) ArrangeWindow()
    {
        var window = NewWindow();
        var router = Wire(window);
        return (window, router);
    }

    [Fact]
    public void ModalDialog_Open_TrapsTab_BackgroundButtonBehindScrimNeverReached()
    {
        var (window, router) = ArrangeWindow();
        var background = new Button { Text = "Background" };
        background.OwnerWindow = window;
        background.IsVisualNode = true;

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var contentButton = new Button { Text = "In dialog" };
        dialog.Content = contentButton;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true; // pushes the focus scope, focuses the first body control
        Assert.Equal(contentButton, router.FocusedControl);

        // Cycle Tab across the whole scope (content button -> close × -> dialog -> wraps) — the
        // background button, outside the scope, must never be reached.
        for (int i = 0; i < 4; i++)
        {
            router.HandleTabKey(ctrl: false, shift: false);
            Assert.NotEqual(background, router.FocusedControl);
        }
    }

    [Fact]
    public void ModalDialog_ShiftTab_WrapsWithinCard()
    {
        var (window, router) = ArrangeWindow();
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var contentButton = new Button { Text = "In dialog" };
        dialog.Content = contentButton;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true;
        Assert.Equal(contentButton, router.FocusedControl); // initial focus -> the first body control

        router.HandleTabKey(ctrl: false, shift: true); // back to the dialog itself (element 0)
        Assert.Equal(dialog, router.FocusedControl);

        router.HandleTabKey(ctrl: false, shift: true); // shift+tab from the first item wraps

        // The close × (kept the LAST child by layout, MS-30) is the wrap target.
        Assert.Equal(dialog.CloseButtonForTest, router.FocusedControl);
    }

    [Fact]
    public void ModalDialog_Close_RestoresPreOpenFocusedControl()
    {
        var (window, router) = ArrangeWindow();
        var trigger = new Button { Text = "Open dialog" };
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        dialog.Content = new Button { Text = "In dialog" };
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        dialog.IsOpen = true;
        Assert.NotEqual(trigger, router.FocusedControl);

        dialog.IsOpen = false; // no FrameScheduler in this headless test -> closes instantly

        Assert.Equal(trigger, router.FocusedControl);
    }

    [Fact]
    public void StackedModalDialogs_ClosingTopRestoresFocusToDialogBeneath()
    {
        var (window, router) = ArrangeWindow();

        var outer = new ModalDialog { Dismissible = true };
        outer.OwnerWindow = window;
        outer.IsVisualNode = true;
        var openInnerButton = new Button { Text = "Open nested dialog" };
        outer.Content = openInnerButton;
        outer.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        outer.IsOpen = true;
        router.SetFocus(openInnerButton, focusVisible: true); // e.g. user tabbed to the button

        var inner = new ModalDialog { Dismissible = true };
        inner.OwnerWindow = window;
        inner.IsVisualNode = true;
        var confirmButton = new Button { Text = "Confirm" };
        inner.Content = confirmButton;
        inner.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        inner.IsOpen = true; // nested confirmation opened from within the outer dialog

        Assert.Equal(confirmButton, router.FocusedControl); // the nested (top) dialog's body wins

        inner.IsOpen = false; // closing the nested dialog...

        Assert.Equal(openInnerButton, router.FocusedControl); // ...restores focus inside the outer one
        Assert.True(outer.IsOpen); // the outer dialog itself is untouched by the nested close
    }

    [Fact]
    public void Drawer_Open_TrapsTab_AndClose_RestoresPreOpenFocus()
    {
        var (window, router) = ArrangeWindow();
        var trigger = new Button { Text = "Open drawer" };
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var background = new Button { Text = "Background" };
        background.OwnerWindow = window;
        background.IsVisualNode = true;

        var drawer = new Drawer { Dismissible = true };
        drawer.OwnerWindow = window;
        drawer.IsVisualNode = true;
        drawer.Content = new Button { Text = "In drawer" };
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        drawer.IsOpen = true;
        Assert.Equal(drawer, router.FocusedControl);

        for (int i = 0; i < 4; i++)
        {
            router.HandleTabKey(ctrl: false, shift: false);
            Assert.NotEqual(background, router.FocusedControl); // Tab never escapes the sheet
        }

        drawer.IsOpen = false; // no FrameScheduler in this headless test -> closes instantly

        Assert.Equal(trigger, router.FocusedControl);
    }

    [Fact]
    public void Drawer_WithHeaderAndFooter_TrapsTab_AndCloseStaysReachable()
    {
        // T-6.12: header/footer children join the focus scope — Tab still never escapes the sheet,
        // and the close × (kept the LAST child) is still reachable by keyboard.
        var (window, router) = ArrangeWindow();
        var trigger = new Button { Text = "Open drawer" };
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var background = new Button { Text = "Background" };
        background.OwnerWindow = window;
        background.IsVisualNode = true;

        var headerButton = new Button { Text = "Header action" };
        var bodyButton = new Button { Text = "In drawer" };
        var footerButton = new Button { Text = "Save" };

        var drawer = new Drawer { Dismissible = true };
        drawer.OwnerWindow = window; // before the slots, so Add() propagates it to the child subtree
        drawer.IsVisualNode = true;
        drawer.Header = headerButton;
        drawer.Content = bodyButton;
        drawer.Footer = footerButton;
        drawer.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        drawer.IsOpen = true;
        Assert.Equal(drawer, router.FocusedControl);

        bool reachedHeader = false,
            reachedFooter = false,
            reachedClose = false;
        for (int i = 0; i < 8; i++)
        {
            router.HandleTabKey(ctrl: false, shift: false);
            Assert.NotEqual(background, router.FocusedControl); // never escapes the sheet
            if (router.FocusedControl == headerButton)
                reachedHeader = true;
            if (router.FocusedControl == footerButton)
                reachedFooter = true;
            if (router.FocusedControl == drawer.CloseButtonForTest)
                reachedClose = true;
        }
        Assert.True(reachedHeader); // the header child actually joins the scope and takes focus
        Assert.True(reachedFooter); // as does the footer child
        Assert.True(reachedClose); // and the close × stays keyboard-reachable

        drawer.IsOpen = false;
        Assert.Equal(trigger, router.FocusedControl);
    }

    // ── Restore modality (design-system.md §6: ring visibility follows the input modality) ──

    [Fact]
    public void PopFocusScope_EscKeyClose_RestoresFocusWithRing()
    {
        // Esc on an open dialog is a KEYBOARD interaction: the §6 ring must survive the focus
        // restore, exactly as the overlay-stack Esc path already does (HandleEscape passes
        // focusVisible: true). Before the fix, PopFocusScope always restored ring-less.
        var (window, router) = ArrangeWindow();
        var trigger = new Button { Text = "Open dialog" };
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger); // mouse-style focus — no ring

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        dialog.Content = new Button { Text = "In dialog" };
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE bubbles to the dialog, which closes

        Assert.False(dialog.IsOpen);
        Assert.Equal(trigger, router.FocusedControl);
        Assert.True(trigger.IsFocusVisible);
    }

    [Fact]
    public void PopFocusScope_AfterMouseInput_RestoresWithoutRing()
    {
        // The most recent input was a pointer press, so the restored focus shows no ring (§6:
        // "mouse/pointer focus shows no ring").
        var (window, router) = ArrangeWindow();
        var trigger = new FocusProbe();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var scope = new ContainerControl();
        scope.OwnerWindow = window;
        scope.IsVisualNode = true;
        scope.Add(new FocusProbe());
        router.PushFocusScope(scope);

        router.HandleMouseDown(MouseButton.Left, 700, 550); // empty space — still pointer input
        router.PopFocusScope(scope);

        Assert.Equal(trigger, router.FocusedControl);
        Assert.False(trigger.IsFocusVisible);
    }

    [Fact]
    public void Sheet_InheritsDrawerFocusScopeWiring()
    {
        // Sheet doesn't override IsOpen — a light smoke test confirms the inherited push/pop
        // wiring actually runs for the subclass, not just Drawer itself.
        var (window, router) = ArrangeWindow();
        var trigger = new Button { Text = "Open sheet" };
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        router.SetFocus(trigger);

        var sheet = new Sheet { Dismissible = true };
        sheet.OwnerWindow = window;
        sheet.IsVisualNode = true;
        sheet.Content = new Button { Text = "In sheet" };
        sheet.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        sheet.IsOpen = true;
        Assert.Equal(sheet, router.FocusedControl);

        sheet.IsOpen = false;

        Assert.Equal(trigger, router.FocusedControl);
    }
}
