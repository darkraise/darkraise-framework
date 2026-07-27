namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-1.5: keyboard input reaching content hosted inside a <see cref="Popover"/>. A popup is
/// WS_EX_NOACTIVATE, so its WM_KEYDOWN is delivered to the MAIN window and dispatched from
/// <see cref="InputRouter.FocusedControl"/>. While the popover tracked a private focused child of
/// its own, that field and the router's disagreed and every key went to whatever the main window
/// had focused — a hosted <c>CodeDisplay</c> never saw Ctrl+C. These tests pin the router as the
/// single owner of keyboard focus, and pin the pre-dispatch order (Esc overlay stack, then the
/// <c>IMenuKeyboardTarget</c> forward, then the focus bubble) that ordering change could break.
/// </summary>
[Collection("ThemeManager")]
public class PopoverKeyRoutingTests
{
    public PopoverKeyRoutingTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;
    private const int VkC = 0x43;

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    /// <summary>Records every dispatch entry point the router can reach a control through.</summary>
    private sealed class KeyProbe : Control
    {
        public int KeyDowns;
        public int KeyUps;
        public int Chars;
        public int GotFocus;
        public int LostFocus;
        public bool Handles = true;

        public KeyProbe(bool focusable = true) => Focusable = focusable;

        protected internal override bool OnKeyDown(int keyCode)
        {
            KeyDowns++;
            return Handles;
        }

        protected internal override void OnKeyUp(int keyCode) => KeyUps++;

        protected internal override void OnChar(char c) => Chars++;

        protected internal override void OnGotFocus()
        {
            base.OnGotFocus();
            GotFocus++;
        }

        protected internal override void OnLostFocus()
        {
            base.OnLostFocus();
            LostFocus++;
        }
    }

    /// <summary>
    /// Content that redirects keyboard focus from inside its own OnMouseDown, the way CodeDisplay
    /// routes a click in its (out-of-tree) find bar to the bar's field.
    /// </summary>
    private sealed class RedirectingProbe : Control
    {
        private readonly Action? _redirect;

        public RedirectingProbe(Action? redirect)
        {
            _redirect = redirect;
            Focusable = true;
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            _redirect?.Invoke();
        }
    }

    /// <summary>Popover content that is a menu keyboard target (what DropdownMenu hosts).</summary>
    private sealed class MenuProbe : Control, IMenuKeyboardTarget
    {
        public int NavKeys;
        public int NavChars;
        public int KeyDowns;

        public MenuProbe() => Focusable = true;

        public bool HandleNavigationKey(int keyCode)
        {
            NavKeys++;
            return true;
        }

        public bool HandleNavigationChar(char c)
        {
            NavChars++;
            return true;
        }

        protected internal override bool OnKeyDown(int keyCode)
        {
            KeyDowns++;
            return true;
        }
    }

    /// <summary>
    /// Mirrors what <c>Popover.Open</c> does for a real popup minus the HWND/D2D creation: borrow the
    /// trigger's owner window (<c>Popover.cs</c>'s <c>OwnerWindow = owner</c>) and <c>Add(Content)</c>,
    /// which is what gives hosted content its <see cref="Control.Parent"/> chain up to the popover and
    /// its <see cref="Control.OwnerWindow"/>. <c>MarkOpenForTest</c> then runs the real
    /// <c>LogicalOpen</c>. A live popup HWND is thread-affine and destabilizes this parallel suite.
    /// </summary>
    private static (Popover Popover, Button Trigger) OpenPopover(Window window, Control content)
    {
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;

        var popover = new Popover { Target = trigger, Content = content };
        popover.OwnerWindow = window;
        popover.Add(content);
        popover.MarkOpenForTest();
        return (popover, trigger);
    }

    // ── The reported defect: keys must reach the popover's focused child ──

    [Fact]
    public void FocusedPopoverChild_OwnsRouterFocus_NotJustThePopoversOwnField()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);

        popover.FocusChildForTest(hosted);

        Assert.Same(hosted, router.FocusedControl);
        Assert.True(hosted.IsFocused);
        Assert.False(hosted.IsFocusVisible); // mouse-driven focus — no ring
        Assert.False(mainField.IsFocused);
        Assert.Equal(1, mainField.LostFocus);
    }

    [Fact]
    public void KeyDown_ReachesTheFocusedPopoverChild_NotTheMainWindowControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);

        Assert.True(router.HandleKeyDown(VkC)); // Ctrl+C's VK — the user-reported key
        Assert.Equal(1, hosted.KeyDowns);
        Assert.Equal(0, mainField.KeyDowns);
    }

    [Fact]
    public void Char_ReachesTheFocusedPopoverChild_NotTheMainWindowControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);

        router.HandleChar('x');
        Assert.Equal(1, hosted.Chars);
        Assert.Equal(0, mainField.Chars);
    }

    [Fact]
    public void KeyUp_ReachesTheFocusedPopoverChild_SoAnArmedActivationCompletesOnOneControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);

        router.HandleKeyUp(VkC);
        Assert.Equal(1, hosted.KeyUps);
        Assert.Equal(0, mainField.KeyUps);
    }

    [Fact]
    public void KeyDown_BubblesFromTheChildThroughThePopover_NotIntoTheMainWindowTree()
    {
        // The popover is a detached root (no Control.Parent), so an unconsumed key stops there
        // instead of leaking into the window's tree behind the popup.
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var host = new Panel();
        var hosted = new KeyProbe { Handles = false };
        host.Add(hosted);
        var (popover, _) = OpenPopover(window, host);
        popover.FocusChildForTest(hosted);

        Assert.False(router.HandleKeyDown(VkC));
        Assert.Equal(1, hosted.KeyDowns);
        Assert.Equal(0, mainField.KeyDowns);
        Assert.Null(popover.Parent); // the bubble's dead end
    }

    // ── Pre-dispatch order that must survive (T-1.4's Escape path first) ──

    [Fact]
    public void Escape_DismissesThePopover_BeforeTheFocusedChildEverSeesTheKey()
    {
        var window = NewWindow();
        var router = Wire(window);
        var hosted = new KeyProbe();
        var (popover, trigger) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.Equal(0, hosted.KeyDowns); // the overlay stack wins ahead of content handling
        Assert.Same(trigger, router.FocusedControl);
        Assert.True(trigger.IsFocusVisible); // keyboard-driven close restores WITH the ring
    }

    [Fact]
    public void MenuNavigationKey_StillGoesToMenuContent_AheadOfTheFocusBubble()
    {
        var window = NewWindow();
        var router = Wire(window);
        var menu = new MenuProbe();
        var (popover, _) = OpenPopover(window, menu);
        popover.FocusChildForTest(menu);

        Assert.True(router.HandleKeyDown(VirtualKeys.Down));
        Assert.Equal(1, menu.NavKeys);
        Assert.Equal(0, menu.KeyDowns); // consumed by the IMenuKeyboardTarget forward, never bubbled
    }

    [Fact]
    public void MenuTypeAhead_StillGoesToMenuContent_AheadOfTheFocusedChildsOnChar()
    {
        var window = NewWindow();
        var router = Wire(window);
        var menu = new MenuProbe();
        var (popover, _) = OpenPopover(window, menu);
        popover.FocusChildForTest(menu);

        router.HandleChar('s');
        Assert.Equal(1, menu.NavChars);
    }

    [Fact]
    public void EscapeWhileASpaceIsArmedOnAPopoverChild_CancelsTheActivationInsteadOfDismissing()
    {
        // HandleEscape's armed-activation guard reads the focused control, which is now the popover's
        // child rather than a main-window one. A Space armed inside a popover therefore owns the next
        // Esc — the activation is cancelled and the popover stays open, matching what the guard
        // already did for an armed control in a plain window. Before this task the guard could only
        // ever see a main-window control, so a popover child's armed Space was unreachable.
        var window = NewWindow();
        var router = Wire(window);
        var hosted = new Button();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);

        router.HandleKeyDown(VirtualKeys.Space);
        Assert.True(hosted.IsKeyActivationArmed);

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(hosted.IsKeyActivationArmed); // the armed Space was cancelled
        Assert.True(popover.IsOpen); // and the same press did NOT also dismiss the popover

        // The next Esc, with nothing armed, dismisses as normal.
        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
    }

    // ── Content that redirects focus during its own OnMouseDown ──

    [Fact]
    public void ClickIntoAPopoverHostedCodeDisplaysFindField_LeavesFocusOnTheField()
    {
        // CodeDisplay.OnMouseDown routes a click inside its find bar to the bar's own field
        // (CodeDisplay.FindBar.cs's TryFindBarMouseDown), because the bar is NOT in the control tree
        // and HitTestEngine therefore returns the CodeDisplay itself. Popover's post-dispatch
        // FocusChild(hit) must not then overwrite that redirect with the editor, or typing after a
        // click in the find field goes into the document. A MOUSE path — Ctrl+F focuses the field
        // directly and never exercises this.
        var window = NewWindow();
        var router = Wire(window);

        var editor = new CodeDisplay
        {
            Code = "alpha beta",
            Width = 600,
            Height = 400,
        };
        var (popover, _) = OpenPopover(window, editor);
        editor.ShowFindBar();
        editor.TickFrameForTest(1000f); // settle the bar's slide-in, so its rect is the rest rect
        editor.LayoutForTest();

        var bar = editor.FindBarForTest!;
        var field = bar.FindInput;
        var barRect = editor.FindBarRectForTest;
        int x = barRect.X + field.X + field.Width / 2;
        int y = barRect.Y + field.Y + field.Height / 2;

        // The popup's WM_LBUTTONDOWN hit-tests to the editor (the bar is outside the tree).
        Assert.Same(editor, HitTestEngine.HitTest(popover, x, y));

        popover.PressAndFocusChildForTest(editor, x, y);

        Assert.Same(field, router.FocusedControl);
        Assert.NotSame(editor, router.FocusedControl);
    }

    [Fact]
    public void ContentThatRedirectsFocusDuringMouseDown_KeepsItsRedirect()
    {
        // The general rule behind the find-bar case, matching InputRouter.HandleMouseDown's own
        // post-dispatch guard: a handler that claimed focus itself wins over the click's default.
        var window = NewWindow();
        var router = Wire(window);

        var redirectTarget = new KeyProbe();
        redirectTarget.OwnerWindow = window;
        redirectTarget.IsVisualNode = true;

        var content = new RedirectingProbe(() => router.SetFocus(redirectTarget));
        var (popover, _) = OpenPopover(window, content);

        popover.PressAndFocusChildForTest(content, 1, 1);

        Assert.Same(redirectTarget, router.FocusedControl);
        Assert.False(content.IsFocused);
    }

    [Fact]
    public void ContentThatDoesNotRedirect_StillGetsTheClickFocus()
    {
        // The complement: the redirect guard must not suppress the ordinary case, which is what
        // makes a hosted TextBox typeable in the first place.
        var window = NewWindow();
        var router = Wire(window);
        var content = new RedirectingProbe(null);
        var (popover, _) = OpenPopover(window, content);

        popover.PressAndFocusChildForTest(content, 1, 1);

        Assert.Same(content, router.FocusedControl);
        Assert.True(content.IsFocused);
    }

    [Fact]
    public void Tab_AfterContentRedirectedFocus_StaysInsideThePopover()
    {
        // Skipping FocusChild on the redirect path must not also skip claiming the focus SCOPE —
        // it is the only thing confining Tab to the popup. Without it, the redirected-to control is
        // not in the window's tree, FocusManager falls to its "return all[0]" branch, and Tab jumps
        // to the window's first focusable: tunnelling out of an open popover, which overlays.md
        // forbids.
        var window = NewWindow();
        var router = Wire(window);
        var mainFirst = new KeyProbe();
        var mainSecond = new KeyProbe();
        mainFirst.IsVisualNode = true;
        mainSecond.IsVisualNode = true;
        window.Add(mainFirst);
        window.Add(mainSecond);
        router.SetFocus(mainSecond);

        var redirectTarget = new KeyProbe();
        redirectTarget.OwnerWindow = window; // placed by content, NOT parented into the window tree
        var content = new RedirectingProbe(() => router.SetFocus(redirectTarget));
        var (popover, _) = OpenPopover(window, content);

        popover.PressAndFocusChildForTest(content, 1, 1);
        Assert.Same(redirectTarget, router.FocusedControl);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.NotSame(mainFirst, router.FocusedControl); // must NOT tunnel back into the page
        Assert.Same(content, router.FocusedControl); // the popover's own focusable
    }

    [Fact]
    public void ClosingAfterContentRedirectedFocus_RestoresThePriorFocus()
    {
        // The other half: with no scope claimed there is nothing to pop, so a click-away close left
        // FocusedControl on a control inside a torn-down popup. (Esc masks this — HandleEscape sets
        // focus to the trigger explicitly — but click-away does not.)
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var redirectTarget = new KeyProbe();
        redirectTarget.OwnerWindow = window;
        var content = new RedirectingProbe(() => router.SetFocus(redirectTarget));
        var (popover, _) = OpenPopover(window, content);

        popover.PressAndFocusChildForTest(content, 1, 1);
        Assert.Same(redirectTarget, router.FocusedControl);

        popover.LogicalCloseForTest();

        Assert.Same(mainField, router.FocusedControl);
    }

    [Fact]
    public void AContentInitiatedCloseThroughTheRealClickPath_LeavesNoTrappedFocusScope()
    {
        // The trapped-scope case driven through PressAndFocusChild rather than FocusChild directly,
        // so the Begin/End redirect bracket actually runs. This is what distinguishes the closed
        // popover guard from the redirect check: the close moves no focus, so the bracket reports
        // no redirect and only the !_isOpen guard stops the stranded push.
        var window = NewWindow();
        var router = Wire(window);
        var mainFirst = new KeyProbe();
        var mainSecond = new KeyProbe();
        mainFirst.IsVisualNode = true;
        mainSecond.IsVisualNode = true;
        window.Add(mainFirst);
        window.Add(mainSecond);
        router.SetFocus(mainFirst);

        Popover? popover = null;
        var content = new RedirectingProbe(() => popover!.LogicalCloseForTest());
        (popover, _) = OpenPopover(window, content);

        popover.PressAndFocusChildForTest(content, 1, 1);

        Assert.False(popover.IsOpen);
        Assert.Same(mainFirst, router.FocusedControl);
        Assert.False(content.IsFocused);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(mainSecond, router.FocusedControl); // traversal is the window's, not a dead popup's
    }

    [Fact]
    public void ClickingAChildThenContentThatRedirects_StillRestoresOnClose()
    {
        // The scope is claimed by the FIRST click (an ordinary focus move), so the later redirect
        // finds it already there. The claim must still be upgraded to "hosts detached focus", or the
        // close strands focus outside the tree — and the ORIGINAL restore target must survive, since
        // it is the older and therefore correct pre-popover focus.
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var redirectTarget = new KeyProbe();
        redirectTarget.OwnerWindow = window;
        var host = new Panel();
        var plainChild = new KeyProbe();
        var redirecting = new RedirectingProbe(() => router.SetFocus(redirectTarget));
        host.Add(plainChild);
        host.Add(redirecting);
        var (popover, _) = OpenPopover(window, host);

        popover.PressAndFocusChildForTest(plainChild, 1, 1); // ordinary click — claims the scope
        Assert.Same(plainChild, router.FocusedControl);

        popover.PressAndFocusChildForTest(redirecting, 1, 1); // now a redirecting click
        Assert.Same(redirectTarget, router.FocusedControl);

        popover.LogicalCloseForTest();

        Assert.Same(mainField, router.FocusedControl);
    }

    [Fact]
    public void DataGridInlineEditorInAPopover_KeepsFocusOnTheEditor()
    {
        // The second instance of the redirect class: DataGrid opens its inline editor from
        // OnMouseDown (DataGrid.cs's HandleCellMouseDown, reached from the mouse-down path), and
        // InlineEditorHost focuses the hosted TextBox. Popover must not overwrite that with the grid.
        var window = NewWindow();
        var router = Wire(window);

        var people = new List<GridRow>
        {
            new() { Name = "Ada" },
            new() { Name = "Grace" },
        };
        var grid = new DataGrid { Width = 300, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<GridRow>("Name", p => p.Name, (p, v) => p.Name = v));
        grid.ItemsSource = people;

        var (popover, _) = OpenPopover(window, grid);

        int y = grid.HeaderHeight + 10; // first data row
        popover.PressAndFocusChildForTest(grid, 40, y);
        popover.PressAndFocusChildForTest(grid, 40, y); // second click within the double-click window

        Assert.True(grid.IsEditingForTest);
        var editor = grid.EditorHostForTest!.Editor;
        Assert.NotNull(editor);
        Assert.Same(editor, router.FocusedControl);
        Assert.NotSame(grid, router.FocusedControl);
    }

    private sealed class GridRow
    {
        public string Name { get; set; } = "";
    }

    // ── Stacked popovers ──

    [Fact]
    public void ANestedPopover_TakesFocusAndHandsItBackToTheOuterOneOnClose()
    {
        // A popover opened from inside another (a ComboBox dropdown in a settings popover) stacks.
        // The inner scope must be the one that pops, and focus must land back on the outer popover's
        // child rather than escaping to the page behind both.
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var outerChild = new KeyProbe();
        var (outer, _) = OpenPopover(window, outerChild);
        outer.FocusChildForTest(outerChild);

        var innerChild = new KeyProbe();
        var (inner, _) = OpenPopover(window, innerChild);
        inner.FocusChildForTest(innerChild);
        Assert.Same(innerChild, router.FocusedControl);

        Assert.True(router.HandleKeyDown(VkC));
        Assert.Equal(1, innerChild.KeyDowns);
        Assert.Equal(0, outerChild.KeyDowns);

        inner.LogicalCloseForTest();
        Assert.Same(outerChild, router.FocusedControl); // back to the outer popover, not the page

        outer.LogicalCloseForTest();
        Assert.Same(mainField, router.FocusedControl);
    }

    // ── Restore on close ──

    [Fact]
    public void ClosingThePopover_RestoresTheFocusItDisplaced()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);
        Assert.Same(hosted, router.FocusedControl);

        popover.LogicalCloseForTest();

        Assert.Same(mainField, router.FocusedControl);
        Assert.False(hosted.IsFocused);
        Assert.Equal(1, hosted.LostFocus);
        Assert.Null(popover.FocusedChildForTest);
    }

    [Fact]
    public void ClosingAPopoverThatNeverTookFocus_LeavesFocusExactlyWhereItWas()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);

        popover.LogicalCloseForTest();

        Assert.Same(mainField, router.FocusedControl);
        Assert.Equal(0, mainField.LostFocus);
    }

    [Fact]
    public void ReopeningAfterAClose_TakesFocusAgainAndRestoresAgain()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);
        popover.FocusChildForTest(hosted);
        popover.LogicalCloseForTest();

        popover.MarkOpenForTest();
        popover.FocusChildForTest(hosted);
        Assert.Same(hosted, router.FocusedControl);

        popover.LogicalCloseForTest();
        Assert.Same(mainField, router.FocusedControl);
    }

    [Fact]
    public void AClickThatClosesThePopoverFromItsOwnContent_LeavesNoTrappedFocusScope()
    {
        // Popover's WM_LBUTTONDOWN runs hit.OnMouseDown BEFORE FocusChild (Popover.cs). Content that
        // commits and closes on mouse-DOWN tears the popover down inside that first call — Calendar
        // does exactly this (Calendar.cs:1180 -> :1260), which is how a mouse-picked day in a
        // DatePicker closes its popover. The FocusChild that follows would then push a focus scope
        // for an already-closed popover, and nothing ever pops it: Tab stays trapped in a dead popup
        // and FocusedControl points into torn-down content. Reproduces that order directly, since
        // driving it through the real message needs a live popup HWND.
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        var mainOther = new KeyProbe();
        mainField.IsVisualNode = true;
        mainOther.IsVisualNode = true;
        window.Add(mainField);
        window.Add(mainOther);
        router.SetFocus(mainField);

        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);

        popover.LogicalCloseForTest(); // what the content's OnMouseDown did, synchronously
        popover.FocusChildForTest(hosted); // the FocusChild that follows it in the same message

        Assert.Same(mainField, router.FocusedControl);
        Assert.False(hosted.IsFocused);
        Assert.Null(popover.FocusedChildForTest);

        // No scope leaked: Tab still traverses the window, not the closed popover's content.
        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(mainOther, router.FocusedControl);
    }

    // ── Focus containment while the popover owns focus ──

    [Fact]
    public void Tab_WhileAPopoverOwnsFocus_StaysInsideThePopoverContent()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        window.Add(mainField);
        router.SetFocus(mainField);

        var host = new Panel();
        var first = new KeyProbe();
        var second = new KeyProbe();
        host.Add(first);
        host.Add(second);
        var (popover, _) = OpenPopover(window, host);
        popover.FocusChildForTest(first);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(second, router.FocusedControl);

        Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        Assert.Same(first, router.FocusedControl); // wraps within the popover, never out to mainField
    }

    // ── Unchanged semantics ──

    [Fact]
    public void NonFocusableChild_DoesNotTakeRouterFocus()
    {
        var window = NewWindow();
        var router = Wire(window);
        var mainField = new KeyProbe();
        mainField.OwnerWindow = window;
        mainField.IsVisualNode = true;
        router.SetFocus(mainField);

        var host = new Panel();
        var label = new KeyProbe(focusable: false);
        host.Add(label);
        var (popover, _) = OpenPopover(window, host);

        popover.FocusChildForTest(label);

        Assert.Same(mainField, router.FocusedControl);
        Assert.Null(popover.FocusedChildForTest);
    }

    [Fact]
    public void ClickingASecondChildOfAnAlreadyOpenPopover_MovesRouterFocusToIt()
    {
        // The focus scope is pushed once, on the first child that takes focus; every later click
        // inside the same open popover must still move focus, and keys must follow it.
        var window = NewWindow();
        var router = Wire(window);
        var host = new Panel();
        var first = new KeyProbe();
        var second = new KeyProbe();
        host.Add(first);
        host.Add(second);
        var (popover, _) = OpenPopover(window, host);

        popover.FocusChildForTest(first);
        popover.FocusChildForTest(second);

        Assert.Same(second, router.FocusedControl);
        Assert.Same(second, popover.FocusedChildForTest);
        Assert.False(first.IsFocused);
        Assert.Equal(1, first.LostFocus);

        Assert.True(router.HandleKeyDown(VkC));
        Assert.Equal(1, second.KeyDowns);
        Assert.Equal(0, first.KeyDowns);
    }

    [Fact]
    public void RefocusingTheSameChild_DoesNotRefireGotFocus()
    {
        var window = NewWindow();
        var router = Wire(window);
        var hosted = new KeyProbe();
        var (popover, _) = OpenPopover(window, hosted);

        popover.FocusChildForTest(hosted);
        popover.FocusChildForTest(hosted);

        Assert.Equal(1, hosted.GotFocus);
        Assert.Equal(0, hosted.LostFocus);
        Assert.Same(hosted, router.FocusedControl);
    }
}
