namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.5d (TI-1): a focused native-EDIT host forwards Tab to focus navigation instead of
/// swallowing it — a single-line <see cref="TextBox"/>'s Tab moves focus, a multi-line
/// <see cref="Textarea"/> swallows the 0x09 char instead of inserting a literal tab. The Tab twin
/// of Task 4.1's Esc forwarding: same seam (<c>TextBox.EditSubclassProc</c>), same testability
/// shape (drive <see cref="TextBox.HandleTabForward"/> / the gate decision directly, no live EDIT).
/// Everything routes through <see cref="InputRouter.HandleTabKey"/>, so Shift+Tab and focus-scope
/// confinement are inherited, not reimplemented.
/// </summary>
[Collection("ThemeManager")]
public class TabForwardingTests
{
    public TabForwardingTests() => ThemeManager.Initialize();

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    /// <summary>A TextBox-derived editor that keeps Tab for its own use (e.g. indentation), the
    /// CodeDisplay/DataGrid-inline-editor case the <see cref="Control.WantsTabKey"/> gate protects.</summary>
    private sealed class TabHungryBox : TextBox
    {
        protected internal override bool WantsTabKey => true;
    }

    /// <summary>Keeps Tab for its own use but yields Shift+Tab, the split <see cref="Control.WantsShiftTabKey"/> exists for.</summary>
    private sealed class ShiftTabYieldingBox : TextBox
    {
        protected internal override bool WantsTabKey => true;

        protected internal override bool WantsShiftTabKey => false;
    }

    /// <summary>Yields Tab to focus navigation but keeps Shift+Tab, the other half of the split.</summary>
    private sealed class ShiftTabKeepingBox : TextBox
    {
        protected internal override bool WantsShiftTabKey => true;
    }

    /// <summary>Exposes the protected <c>IsMultiline</c> so the Textarea case can be asserted.</summary>
    private sealed class MultilineProbe : Textarea
    {
        public bool Multi => IsMultiline;
    }

    private static Control AddVisual(Window window, Control child)
    {
        child.IsVisualNode = true;
        window.Add(child);
        return child;
    }

    // ── Plain single-line TextBox: Tab moves focus off the field ──

    [Fact]
    public void PlainTextBox_Tab_MovesFocusToNextControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var prev = (FocusProbe)AddVisual(window, new FocusProbe());
        var box = (TextBox)AddVisual(window, new TextBox());
        var next = (FocusProbe)AddVisual(window, new FocusProbe());
        router.SetFocus(box);

        bool handled = box.HandleTabForward(ctrl: false, shift: false);

        Assert.True(handled);
        Assert.Same(next, router.FocusedControl); // focus advanced, not stuck on the field
        Assert.NotSame(prev, router.FocusedControl);
    }

    [Fact]
    public void PlainTextBox_ShiftTab_MovesFocusToPreviousControl()
    {
        var window = NewWindow();
        var router = Wire(window);
        var prev = (FocusProbe)AddVisual(window, new FocusProbe());
        var box = (TextBox)AddVisual(window, new TextBox());
        AddVisual(window, new FocusProbe()); // a "next" so plain Tab and Shift+Tab differ
        router.SetFocus(box);

        bool handled = box.HandleTabForward(ctrl: false, shift: true);

        Assert.True(handled);
        Assert.Same(prev, router.FocusedControl); // Shift+Tab steps backward
    }

    [Fact]
    public void CtrlTab_IsNotConsumed_FallsThroughToEdit()
    {
        // InputRouter.HandleTabKey returns false for Ctrl+Tab (e.g. TabControl page cycling), so
        // HandleTabForward reports "not handled" and the subclass proc leaves the key with the EDIT.
        var window = NewWindow();
        var router = Wire(window);
        AddVisual(window, new FocusProbe());
        var box = (TextBox)AddVisual(window, new TextBox());
        AddVisual(window, new FocusProbe());
        router.SetFocus(box);

        Assert.False(box.HandleTabForward(ctrl: true, shift: false));
        Assert.Same(box, router.FocusedControl); // focus unchanged
    }

    [Fact]
    public void HandleTabForward_NoOwnerWindow_ReturnsFalse()
    {
        // A field not yet attached to any window has no router to forward to — must not throw.
        Assert.False(new TextBox().HandleTabForward(ctrl: false, shift: false));
    }

    // ── Multi-line Textarea: the 0x09 char is swallowed (never inserted) ──

    [Fact]
    public void Textarea_IsMultiline_AndSwallowsTabChar()
    {
        var probe = new MultilineProbe();
        Assert.True(probe.Multi); // the case where a literal \t used to be inserted
        Assert.True(probe.TabMovesFocus(shift: false)); // WM_CHAR 0x09 decision: swallow it after focus moved
    }

    // ── WantsTabKey opt-out: a Tab-keeping editor forwards nothing and swallows nothing ──

    [Fact]
    public void WantsTabKeyEditor_KeepsTab_NoForward_NoCharSwallow()
    {
        var editor = new TabHungryBox();
        Assert.False(editor.TabMovesFocus(shift: false)); // gate closed: proc leaves both keydown and char with the EDIT
    }

    [Fact]
    public void AnEditorThatKeepsTabButYieldsShiftTab_ForwardsOnlyShiftTab()
    {
        var editor = new ShiftTabYieldingBox();

        Assert.False(editor.TabMovesFocus(shift: false)); // Tab stays with the EDIT
        Assert.True(editor.TabMovesFocus(shift: true)); // Shift+Tab goes to the router
    }

    [Fact]
    public void AnEditorThatYieldsTabButKeepsShiftTab_ForwardsOnlyTab()
    {
        var editor = new ShiftTabKeepingBox();

        Assert.True(editor.TabMovesFocus(shift: false)); // Tab goes to the router
        Assert.False(editor.TabMovesFocus(shift: true)); // Shift+Tab stays with the EDIT
    }

    [Fact]
    public void PlainTextBox_TabMovesFocus_IsTrueByDefault()
    {
        Assert.True(new TextBox().TabMovesFocus(shift: false));
    }

    // ── Focus-scope confinement inherited from HandleTabKey (Task 4.2) ──

    [Fact]
    public void TabForward_ConfinedToPushedFocusScope_NeverReachesBackground()
    {
        var window = NewWindow();
        var router = Wire(window);
        var background = (FocusProbe)AddVisual(window, new FocusProbe());

        var scope = new ContainerControl { IsVisualNode = true };
        scope.OwnerWindow = window;
        var box = new TextBox { IsVisualNode = true };
        var scopeSibling = new FocusProbe { IsVisualNode = true };
        scope.Add(box);
        scope.Add(scopeSibling);
        window.Add(scope);

        router.PushFocusScope(scope); // initial focus -> box (first focusable in scope)
        Assert.Same(box, router.FocusedControl);

        Assert.True(box.HandleTabForward(ctrl: false, shift: false));
        Assert.Same(scopeSibling, router.FocusedControl); // moved within the scope
        Assert.NotSame(background, router.FocusedControl);

        // Last-in-scope Tab wraps back inside the scope, never escaping to the background.
        Assert.True(scopeSibling.OwnerWindow is not null);
        router.SetFocus(scopeSibling);
        // drive the wrap through the field again to prove the scope root is honored
        router.SetFocus(box);
        for (int i = 0; i < 4; i++)
        {
            Assert.True(box.HandleTabForward(ctrl: false, shift: false));
            Assert.NotSame(background, router.FocusedControl);
        }
    }

    // ── Regression: 4.1 Esc forwarding is untouched ──

    [Fact]
    public void HandleEscapeKey_StillForwardsToRouter_Unchanged()
    {
        var window = NewWindow();
        var router = Wire(window);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        var box = new TextBox();
        dialog.Content = box;
        dialog.ArrangeOverride(new Darkraise.Win32UI.Layout.Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(box, focusVisible: true);

        Assert.True(box.HandleEscapeKey());
        Assert.False(dialog.IsOpen);
    }
}
