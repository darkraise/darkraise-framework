namespace Darkraise.Win32UI.Tests;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>modals.md Do/Don't: "Do disable scrim dismissal while a form has unsaved edits." The guard
/// gates only the scrim click; Esc and the close button keep closing.</summary>
[Collection("ThemeManager")]
public class ModalDialogScrimGuardTests
{
    private const int VkEscape = 0x1B;

    public ModalDialogScrimGuardTests() => ThemeManager.Initialize();

    private static ModalDialog Open(Func<bool>? guard)
    {
        var dialog = new ModalDialog { Dismissible = true, ScrimCloses = guard };
        var window = new Window { Width = 800, Height = 600 };
        window.SetInputRouterForTest(new InputRouter(window));
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return dialog;
    }

    [Fact]
    public void ScrimClick_WithoutAGuard_Closes()
    {
        var d = Open(null);

        d.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.False(d.IsOpen);
    }

    [Fact]
    public void ScrimClick_GuardAllows_Closes()
    {
        var d = Open(() => true);

        d.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.False(d.IsOpen);
    }

    [Fact]
    public void ScrimClick_GuardRefuses_StaysOpen()
    {
        var d = Open(() => false);

        d.OnMouseDown(MouseButton.Left, 5, 5);

        Assert.True(d.IsOpen);
    }

    [Fact]
    public void GuardRefuses_EscAndCloseButtonStillClose()
    {
        var esc = Open(() => false);
        esc.OnKeyDown(VkEscape);
        Assert.False(esc.IsOpen);

        var close = Open(() => false);
        close.CloseButtonForTest.OnClick();
        Assert.False(close.IsOpen);
    }
}
