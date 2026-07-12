namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.3 (ON-5): VK_ESCAPE's owner-scoped overlay dismissal stack. Both the Popover family
/// (Popover/Tooltip/HoverCard/DropdownMenu) and MenuPopup chains (Menu/ContextMenu/TabControl
/// overflow) register their open overlays on <see cref="InputRouter"/> — one instance per
/// <see cref="Window"/>, which is what scopes the stack by owner. Esc closes the topmost
/// registered overlay and returns focus to its trigger, one level per press, checked ahead of
/// Tab and the general <see cref="InputRouter.BubbleKeyDown"/> walk.
/// </summary>
[Collection("ThemeManager")]
public class EscapeDismissalTests
{
    public EscapeDismissalTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private sealed class EscapeProbe : Control
    {
        public bool ShouldHandle;
        public int KeyDownCalls;

        protected internal override bool OnKeyDown(int keyCode)
        {
            KeyDownCalls++;
            return ShouldHandle;
        }
    }

    /// <summary>Minimal <see cref="IDismissibleOverlay"/> double for router-stack unit tests that
    /// don't need a real Popover/MenuPopup native window.</summary>
    private sealed class FakeOverlay(Control? trigger) : IDismissibleOverlay
    {
        public int DismissCalls;

        /// <summary>Simulates a MenuPopup submenu-only close: the chain stays open, no focus move.</summary>
        public bool StaysOpen;

        public Control? DismissForEscape()
        {
            DismissCalls++;
            return StaysOpen ? null : trigger;
        }
    }

    // ── Router-level stack mechanics ──

    [Fact]
    public void HandleEscape_EmptyStack_FallsBackToBubble()
    {
        var window = NewWindow();
        var router = Wire(window);
        var probe = new EscapeProbe { ShouldHandle = true };
        probe.OwnerWindow = window;
        router.SetFocus(probe);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, probe.KeyDownCalls);
    }

    [Fact]
    public void HandleEscape_ClosesTopmostOverlay_ReturnsFocusToTrigger()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new EscapeProbe { Focusable = true };
        trigger.OwnerWindow = window;
        var overlay = new FakeOverlay(trigger);
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, overlay.DismissCalls);
        Assert.Same(trigger, router.FocusedControl);
    }

    [Fact]
    public void HandleEscape_NonFocusableTrigger_LeavesFocusAlone()
    {
        // Fallback choice (documented on InputRouter.HandleEscape): a trigger that fails the same
        // { Visible, Focusable, same-window } guard PopFocusScope uses for its restore target is
        // never force-focused — better to leave focus wherever it already is than yank it onto a
        // decorative, non-interactive trigger.
        var window = NewWindow();
        var router = Wire(window);
        var priorFocus = new EscapeProbe { Focusable = true };
        priorFocus.OwnerWindow = window;
        router.SetFocus(priorFocus);

        var nonFocusableTrigger = new EscapeProbe { Focusable = false };
        nonFocusableTrigger.OwnerWindow = window;
        var overlay = new FakeOverlay(nonFocusableTrigger);
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Same(priorFocus, router.FocusedControl);
    }

    [Fact]
    public void HandleEscape_SubmenuOnlyClose_KeepsOverlayRegistered_ThenClosesOnSecondPress()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new EscapeProbe { Focusable = true };
        trigger.OwnerWindow = window;
        var overlay = new FakeOverlay(trigger) { StaysOpen = true };
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Null(router.FocusedControl);
        Assert.Equal(1, overlay.DismissCalls);

        // Not popped — the same registered overlay is hit again by the next Esc.
        overlay.StaysOpen = false;
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(2, overlay.DismissCalls);
        Assert.Same(trigger, router.FocusedControl);
    }

    [Fact]
    public void PushOverlay_ReRegistering_IsIdempotent()
    {
        var window = NewWindow();
        var router = Wire(window);
        var overlay = new FakeOverlay(null);
        router.PushOverlay(overlay);
        router.PushOverlay(overlay);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, overlay.DismissCalls);
        router.PopOverlay(overlay); // mirrors what the real overlay's own Close() does

        // A double-registration would still be on the stack after one pop, so this second Esc
        // would hit the SAME overlay again instead of falling through — assert it reaches the bubble.
        var probe = new EscapeProbe { ShouldHandle = true };
        probe.OwnerWindow = window;
        router.SetFocus(probe);
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, probe.KeyDownCalls);
    }

    [Fact]
    public void MultipleOverlays_TopmostClosesFirst_ThenTheNext()
    {
        var window = NewWindow();
        var router = Wire(window);
        var triggerA = new EscapeProbe { Focusable = true };
        triggerA.OwnerWindow = window;
        var triggerB = new EscapeProbe { Focusable = true };
        triggerB.OwnerWindow = window;
        var overlayA = new FakeOverlay(triggerA);
        var overlayB = new FakeOverlay(triggerB);
        router.PushOverlay(overlayA);
        router.PushOverlay(overlayB); // opened after A — topmost

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, overlayB.DismissCalls);
        Assert.Equal(0, overlayA.DismissCalls);
        Assert.Same(triggerB, router.FocusedControl);

        router.PopOverlay(overlayB); // mirrors what the real overlay's own Close() does
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, overlayA.DismissCalls);
        Assert.Same(triggerA, router.FocusedControl);
    }

    [Fact]
    public void OwnerWindowScoping_OverlayOnWindowA_DoesNotRespondToWindowBsEscape()
    {
        var windowA = NewWindow();
        var routerA = Wire(windowA);
        var windowB = NewWindow();
        var routerB = Wire(windowB);

        var trigger = new EscapeProbe { Focusable = true };
        trigger.OwnerWindow = windowA;
        var overlay = new FakeOverlay(trigger);
        routerA.PushOverlay(overlay);

        var probeB = new EscapeProbe { ShouldHandle = false };
        probeB.OwnerWindow = windowB;
        routerB.SetFocus(probeB);

        // Window B's Esc must not reach window A's overlay — it only has its own (empty) stack.
        Assert.False(routerB.HandleKeyDown(VkEscape));
        Assert.Equal(0, overlay.DismissCalls);

        // Window A's own Esc still closes it.
        Assert.True(routerA.HandleKeyDown(VkEscape));
        Assert.Equal(1, overlay.DismissCalls);
    }

    // ── Popover registration wiring + focus-to-trigger + dead-branch removal ──
    //
    // These drive Popover.MarkOpenForTest() / ComboBox.MarkOpenForTest() rather than the real
    // IsOpen=true / OnClick() path: a real Popover.Open() creates an actual WS_POPUP HWND + D2D
    // render target, and doing that from a unit test crashed the test host when run as part of
    // the full (heavily parallel) suite, even though it passed reliably in isolation — no other
    // test in this suite creates a real native window, and this task doesn't need to be the first.
    // The seams set exactly what DismissForEscape()/the router integration depend on (_isOpen +
    // the stack registration) without touching CreateHandleCore/D2D/DWM.

    [Fact]
    public void Popover_MarkOpen_RegistersOnOwnerWindow_Escape_ClosesAndRefocusesTrigger()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;

        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();
        Assert.True(popover.IsOpen);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.Same(trigger, router.FocusedControl);
    }

    [Fact]
    public void Popover_InsideModal_FirstEscapeClosesPopover_SecondClosesDialog()
    {
        var window = NewWindow();
        var router = Wire(window);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window; // before Content, so Add() propagates it to the child
        dialog.IsVisualNode = true;

        var trigger = new Button();
        dialog.Content = trigger;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(trigger, focusVisible: true);

        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();

        // First Esc: the popover is topmost on the stack — closes it, dialog stays open.
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.True(dialog.IsOpen);
        Assert.Same(trigger, router.FocusedControl);

        // Second Esc: the stack is empty now — bubbles up to the dialog, which closes.
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void PopoverHostedTextBox_EditForwardedEscape_ClosesTopmostOverlay()
    {
        // Mirrors KeyBubblingTests' EDIT-forwarding seam (TextBox.HandleEscapeKey). A real Popover
        // never has a Control.Parent (it's a standalone top-level HWND owner, never added to any
        // tree) — a plain Parent bubble from a hosted field would dead-end there. The field's
        // OwnerWindow is set directly here (mirroring what Popover.Open()'s Add(Content) would
        // propagate for real) so HandleEscapeKey resolves the same router the popover registered on.
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;

        var textBox = new TextBox();
        textBox.OwnerWindow = window;

        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();
        Assert.Null(popover.Parent); // confirms the dead-end premise a plain bubble would hit

        Assert.True(textBox.HandleEscapeKey());
        Assert.False(popover.IsOpen);
        Assert.Same(trigger, router.FocusedControl);
    }

    [Fact]
    public void PopoverHostedTextBox_LocalCancelled_StillWinsOverForwarding()
    {
        // 4.1's design choice, preserved: a wired Cancelled handler claims Esc locally — the
        // popover must NOT also close on the same press.
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;

        var textBox = new TextBox();
        textBox.OwnerWindow = window;
        bool cancelledFired = false;
        textBox.Cancelled += () => cancelledFired = true;

        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();

        Assert.True(textBox.HandleEscapeKey());
        Assert.True(cancelledFired);
        Assert.True(popover.IsOpen); // the popover never saw the key — the field claimed it locally
    }

    // ── ComboBox regression: dropdown still Esc-closes exactly once, now via the router ──

    [Fact]
    public void ComboBox_Escape_ClosesDropdownExactlyOnce_ViaRouter()
    {
        var window = NewWindow();
        var router = Wire(window);
        var combo = new ComboBox();
        combo.Items.AddRange(["One", "Two"]);
        combo.OwnerWindow = window;
        combo.IsVisualNode = true;
        router.SetFocus(combo);

        combo.MarkOpenForTest();
        Assert.True(combo.IsOpen);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(combo.IsOpen);

        // A second Esc must not double-close (no-op / falls through cleanly, no throw).
        Assert.False(router.HandleKeyDown(VkEscape));
    }

    // ── MenuPopup chain: deepest-first close, root registration, Trigger focus-return ──

    [Fact]
    public void MenuPopup_DismissForEscape_NoSubmenu_DismissesRoot_ReturnsTrigger()
    {
        var trigger = new EscapeProbe { Focusable = true };
        bool dismissed = false;
        var root = new MenuPopup([], onDismiss: () => dismissed = true) { Trigger = trigger };

        var focusTarget = root.DismissForEscapeForTest();

        Assert.True(dismissed);
        Assert.Same(trigger, focusTarget);
    }

    [Fact]
    public void MenuPopup_DismissForEscape_WithSubmenu_ClosesOnlyDeepestLevel()
    {
        var trigger = new EscapeProbe { Focusable = true };
        bool dismissed = false;
        var root = new MenuPopup([], onDismiss: () => dismissed = true) { Trigger = trigger };
        var sub = new MenuPopup([], onDismiss: () => dismissed = true);
        root.AttachSubmenuForTest(sub);

        var focusTarget = root.DismissForEscapeForTest();

        Assert.False(dismissed); // the chain itself is still open — only the submenu closed
        Assert.Null(root.SubPopupForTest);
        Assert.Null(focusTarget); // no focus move while the chain is still open

        // Second Esc: no submenu left — this time the whole chain closes.
        var secondFocusTarget = root.DismissForEscapeForTest();
        Assert.True(dismissed);
        Assert.Same(trigger, secondFocusTarget);
    }

    [Fact]
    public void MenuPopup_DismissForEscape_NestedTwoLevelsDeep_ClosesInnermostFirst()
    {
        var trigger = new EscapeProbe { Focusable = true };
        var root = new MenuPopup([], onDismiss: () => { }) { Trigger = trigger };
        var mid = new MenuPopup([], onDismiss: () => { });
        var deep = new MenuPopup([], onDismiss: () => { });
        root.AttachSubmenuForTest(mid);
        mid.AttachSubmenuForTest(deep);

        Assert.Null(root.DismissForEscapeForTest());
        Assert.Same(mid, root.SubPopupForTest); // only "deep" closed — "mid" is still open
        Assert.Null(mid.SubPopupForTest);

        Assert.Null(root.DismissForEscapeForTest());
        Assert.Null(root.SubPopupForTest); // "mid" closed too — root is now the leaf

        var finalTarget = root.DismissForEscapeForTest();
        Assert.Same(trigger, finalTarget); // nothing left but the root — closes the whole chain
    }

    // ── Nested popover -> menu chain (both families on one owner-scoped stack) ──

    [Fact]
    public void NestedPopoverThenMenu_ClosesOnePerEscape_FocusToEachTrigger()
    {
        var window = NewWindow();
        var router = Wire(window);

        var popoverTrigger = new Button();
        popoverTrigger.OwnerWindow = window;
        popoverTrigger.IsVisualNode = true;
        var popover = new Popover { Target = popoverTrigger };

        var menuTrigger = new EscapeProbe { Focusable = true };
        menuTrigger.OwnerWindow = window;
        bool menuDismissed = false;
        // onDismiss must call CloseAll() itself, same as every real caller (Menu.CloseDropdown,
        // ContextMenu.Close, TabControl's overflow lambda) — that's what pops the router
        // registration; DismissForEscape() only invokes onDismiss, it doesn't pop directly.
        MenuPopup? menu = null;
        menu = new MenuPopup(
            [],
            onDismiss: () =>
            {
                menuDismissed = true;
                menu?.CloseAll();
            }
        )
        {
            OwnerWindow = window,
            Trigger = menuTrigger,
        };

        popover.MarkOpenForTest(); // opened first — bottom of the stack
        router.PushOverlay(menu); // menu opened second, nested "on top" of the popover — topmost

        // First Esc: topmost (the menu) closes; the popover is untouched.
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.True(menuDismissed);
        Assert.True(popover.IsOpen);
        Assert.Same(menuTrigger, router.FocusedControl);

        // Second Esc: the popover is now topmost — closes, focus returns to ITS trigger.
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.Same(popoverTrigger, router.FocusedControl);
    }
}
