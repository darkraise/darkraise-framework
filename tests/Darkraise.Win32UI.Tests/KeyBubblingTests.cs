namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.1 (MS-2 / TI-1): <see cref="Control.OnKeyDown"/>'s return-bool "handled" contract,
/// <see cref="InputRouter"/>'s ancestor-bubbling walk, and the native-EDIT forwarding seam that
/// lets a focused <see cref="TextBox"/>'s offscreen EDIT reach that same bubble.
/// </summary>
[Collection("ThemeManager")]
public class KeyBubblingTests
{
    public KeyBubblingTests() => ThemeManager.Initialize();

    private sealed class KeyProbe : ContainerControl
    {
        public bool ShouldHandle;
        public int KeyDownCalls;

        public KeyProbe() => Focusable = true;

        protected internal override bool OnKeyDown(int keyCode)
        {
            KeyDownCalls++;
            return ShouldHandle;
        }
    }

    // ── Bubbling primitives ──

    [Fact]
    public void UnhandledKey_BubblesFromChildToParent()
    {
        var parent = new KeyProbe { ShouldHandle = true };
        var child = new KeyProbe { ShouldHandle = false };
        parent.Add(child);

        var router = new InputRouter(new Window());
        router.SetFocus(child);

        Assert.True(router.HandleKeyDown(0x41)); // 'A' — arbitrary, not VK_TAB
        Assert.Equal(1, child.KeyDownCalls);
        Assert.Equal(1, parent.KeyDownCalls);
    }

    [Fact]
    public void HandledKey_DoesNotReachParent()
    {
        var parent = new KeyProbe { ShouldHandle = true };
        var child = new KeyProbe { ShouldHandle = true };
        parent.Add(child);

        var router = new InputRouter(new Window());
        router.SetFocus(child);

        Assert.True(router.HandleKeyDown(0x41));
        Assert.Equal(1, child.KeyDownCalls);
        Assert.Equal(0, parent.KeyDownCalls); // stopped at the child — never walked up
    }

    [Fact]
    public void Bubble_StopsAtFirstTrue_NeverReachesGrandparent()
    {
        var grandparent = new KeyProbe { ShouldHandle = true };
        var parent = new KeyProbe { ShouldHandle = true };
        var child = new KeyProbe { ShouldHandle = false };
        grandparent.Add(parent);
        parent.Add(child);

        var router = new InputRouter(new Window());
        router.SetFocus(child);

        Assert.True(router.HandleKeyDown(0x41));
        Assert.Equal(1, child.KeyDownCalls);
        Assert.Equal(1, parent.KeyDownCalls); // consumed here
        Assert.Equal(0, grandparent.KeyDownCalls); // never reached
    }

    [Fact]
    public void UnhandledKey_FallsOffTheRoot_NoCrashNoHandledResult()
    {
        var root = new KeyProbe { ShouldHandle = false };
        var router = new InputRouter(new Window());
        router.SetFocus(root);

        Assert.False(router.HandleKeyDown(0x41));
        Assert.Equal(1, root.KeyDownCalls);
    }

    // ── Mandated dialog scenarios (MS-2) ──

    private static (Window Window, InputRouter Router, ModalDialog Dialog) ArrangeOpenDialog()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window; // before Content is set, so Add() propagates it to the child
        dialog.IsVisualNode = true;

        return (window, router, dialog);
    }

    [Fact]
    public void ButtonFocusedInsideModalDialog_Escape_ClosesDialog()
    {
        var (_, router, dialog) = ArrangeOpenDialog();
        var button = new Button();
        dialog.Content = button;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        // Focus moves off the dialog root onto the descendant Button — the pre-4.1 bug: only the
        // focused control's own OnKeyDown ran, so Esc never reached ModalDialog.OnKeyDown at all.
        router.SetFocus(button, focusVisible: true);

        Assert.True(router.HandleKeyDown(0x1B)); // VK_ESCAPE
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void TextBoxFocusedInsideModalDialog_Escape_ClosesDialog_ViaEditForwardingSeam()
    {
        // A live native EDIT + Win32 message loop isn't available in a unit test, so this drives
        // the exact method EditSubclassProc calls on VK_ESCAPE (TextBox.HandleEscapeKey) rather
        // than crafting a WM_KEYDOWN against a real HWND — the seam the brief allows extracting.
        var (_, router, dialog) = ArrangeOpenDialog();
        var textBox = new TextBox();
        dialog.Content = textBox;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        // OS keyboard focus would sit on textBox's offscreen native EDIT, not on the router — but
        // the router's logical FocusedControl still tracks it (TextBox.OnGotFocus doesn't change
        // that), matching what SetFocus does for a mouse click or Tab stop into the field.
        router.SetFocus(textBox, focusVisible: true);

        Assert.True(textBox.HandleEscapeKey());
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void TextBoxFocusedInsideModalDialog_LocalCancelled_WinsOverBubbling()
    {
        // Existing TextBox behavior (Esc → Cancelled, e.g. a search field clearing itself) must
        // keep taking priority over the new bubble — this task only adds a fallback for fields
        // that don't wire Cancelled.
        var (_, _, dialog) = ArrangeOpenDialog();
        var textBox = new TextBox();
        dialog.Content = textBox;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;

        bool cancelledFired = false;
        textBox.Cancelled += () => cancelledFired = true;

        Assert.True(textBox.HandleEscapeKey());
        Assert.True(cancelledFired);
        Assert.True(dialog.IsOpen); // the dialog never saw the key — the field claimed it locally
    }

    [Fact]
    public void TextBoxWhoseCancelDoesNotConsumeEscape_RunsCancelled_AndClosesTheDialog()
    {
        var (_, router, dialog) = ArrangeOpenDialog();
        var textBox = new TextBox { CancelConsumesEscape = false };
        dialog.Content = textBox;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(textBox, focusVisible: true);

        bool cancelledFired = false;
        textBox.Cancelled += () => cancelledFired = true;

        Assert.True(textBox.HandleEscapeKey());
        Assert.True(cancelledFired);
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void NumberInputFocusedInsideModalDialog_Escape_RestoresTheField_AndClosesTheDialog()
    {
        var (_, router, dialog) = ArrangeOpenDialog();
        var number = new NumberInput { Value = 10 };
        dialog.Content = number;
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        router.SetFocus(number.InputBox, focusVisible: true);
        number.InputBox.OnGotFocus(); // snapshots (10, "10")
        number.InputBox.Text = "abc";

        Assert.True(number.InputBox.HandleEscapeKey());
        Assert.Equal("10", number.InputBox.Text);
        Assert.Equal(10d, number.Value);
        Assert.False(dialog.IsOpen);
    }
}
