namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// MS-16 base halves (Task 8.3 Wave 1c) — the AlertDialog half landed in Phase 7.8. modals.md
/// ModalDialog Busy row: "all dialog input is ignored; Esc/scrim dismissal suspended; focus
/// preserved" (the footer primary button's spinner is consumer-owned via <c>Button.IsBusy</c>,
/// exactly as AlertDialog wires it). WindowDialog Busy row: "Default button swaps to a 16px
/// Spinner, close button disabled at 45%."
/// </summary>
[Collection("ThemeManager")]
public class DialogBusyTests
{
    private const int VkEscape = 0x1B;
    private const uint WmKeyDown = 0x0100;
    private const uint WmClose = 0x0010;

    public DialogBusyTests() => ThemeManager.Initialize();

    /// <summary>Recursive walk — the WindowDialog footer buttons sit two Panel levels below ContentRoot
    /// (the footer band, then the button row), which a single-level SelectMany can't see.</summary>
    private static IEnumerable<Control> Descendants(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    /// <summary>HWND-free arrange (the AlertDialogTests pattern) so the card rect is real geometry
    /// and a (5,5) click is genuinely outside it.</summary>
    private static void Arrange(ModalDialog dialog, int w = 800, int h = 600)
    {
        var window = new Window { Width = w, Height = h };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, w, h));
    }

    // ── ModalDialog ──

    [Fact]
    public void ModalDialog_IsBusy_SuspendsEscDismissal()
    {
        var d = new ModalDialog { Dismissible = true };
        d.IsOpen = true;
        d.IsBusy = true;

        d.OnKeyDown(VkEscape);
        Assert.True(d.IsOpen);

        d.IsBusy = false;
        d.OnKeyDown(VkEscape);
        Assert.False(d.IsOpen);
    }

    [Fact]
    public void ModalDialog_IsBusy_SuspendsScrimClickDismissal()
    {
        var d = new ModalDialog { Dismissible = true };
        Arrange(d);
        d.IsOpen = true;
        d.IsBusy = true;

        d.OnMouseDown(MouseButton.Left, 5, 5); // top-left corner, well outside the card
        Assert.True(d.IsOpen);

        d.IsBusy = false;
        d.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.False(d.IsOpen);
    }

    [Fact]
    public void ModalDialog_IsBusy_MakesTheCloseButtonInert()
    {
        var d = new ModalDialog();
        d.IsOpen = true;
        d.IsBusy = true;

        d.CloseButtonForTest.OnClick();
        Assert.True(d.IsOpen);

        d.IsBusy = false;
        d.CloseButtonForTest.OnClick();
        Assert.False(d.IsOpen);
    }

    [Fact]
    public void AlertDialog_IsBusy_ThroughBaseTypedReference_StillDrivesTheConfirmSpinner()
    {
        // AlertDialog.IsBusy is now an override of the base property, not a shadow — a consumer
        // holding a ModalDialog-typed reference must reach the verb button's spinner.
        var alert = new AlertDialog { Message = "m", ConfirmText = "Delete" };
        var confirm = ((Panel)alert.Footer!).Children.OfType<Button>().Last();

        ModalDialog baseRef = alert;
        baseRef.IsBusy = true;

        Assert.True(confirm.IsBusy);
    }

    // ── WindowDialog ──

    [Fact]
    public void WindowDialog_IsBusy_SwapsTheDefaultButtonToASpinner()
    {
        var d = new WindowDialog { Buttons = DialogButtons.OKCancel };

        d.IsBusy = true;

        var buttons = Descendants(d.ContentRoot).OfType<Button>().ToList();
        Assert.True(buttons.Single(b => b.Text == "OK").IsBusy); // the Enter-default button
        Assert.False(buttons.Single(b => b.Text == "Cancel").IsBusy);

        d.IsBusy = false;
        Assert.False(buttons.Single(b => b.Text == "OK").IsBusy);
    }

    [Fact]
    public void WindowDialog_IsBusy_DisablesTheTitleBarClose()
    {
        var d = new WindowDialog();
        var close = ((WindowTitleBar)d.TitleBar!).CloseButton;
        Assert.True(close.NcEnabled);

        d.IsBusy = true;
        Assert.False(close.NcEnabled);

        d.IsBusy = false;
        Assert.True(close.NcEnabled);
    }

    [Fact]
    public void WindowDialog_IsBusy_SuspendsEscEnterAndAltF4Close()
    {
        var d = new WindowDialog { Buttons = DialogButtons.OKCancel };
        bool closed = false;
        d.Closed += _ => closed = true;
        d.IsBusy = true;

        d.HandleMessage(WmKeyDown, VkEscape, 0); // Esc → Cancel: suspended
        d.HandleMessage(WmKeyDown, 0x0D, 0); // Enter → default: its button is busy, suspended
        d.HandleMessage(WmClose, 0, 0); // X / Alt+F4: suspended
        Assert.False(closed);
        Assert.Equal(DialogResult.None, d.Result);

        d.IsBusy = false;
        d.HandleMessage(WmKeyDown, VkEscape, 0);
        Assert.True(closed);
        Assert.Equal(DialogResult.Cancel, d.Result);
    }

    [Fact]
    public void SystemCaptionButton_NcDisabled_NoHoverFill_DimsGlyph()
    {
        var t = ThemeManager.Current;
        var close = new SystemCaptionButton(SystemCaptionButtonKind.Close) { NcHovered = true };
        Assert.NotNull(close.CurrentBoxStyle.Background); // enabled hover paints the destructive wash

        close.NcEnabled = false;

        Assert.Null(close.CurrentBoxStyle.Background); // disabled: hover inert
        var ctx = new RecordingDrawingContext();
        close.OnPaintContent(ctx, new Darkraise.Win32UI.Layout.Rectangle(0, 0, 46, 32));
        byte expected = (byte)(255 * ThemeTokens.DisabledOpacity);
        Assert.All(ctx.Rects.Where(r => r.Op == "DrawLine"), r => Assert.Equal(expected, r.Color.A));
    }
}
