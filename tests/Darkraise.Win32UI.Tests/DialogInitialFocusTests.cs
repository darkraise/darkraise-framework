using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// modals.md: a WindowDialog opens on its safest button (Cancel where present, else the default);
/// a ModalDialog opens on the first focusable body control, else its default footer button.
/// </summary>
[Collection("ThemeManager")]
public class DialogInitialFocusTests
{
    public DialogInitialFocusTests() => ThemeManager.Initialize();

    private sealed class FocusProbe : Control
    {
        public FocusProbe() => Focusable = true;
    }

    private static (InputRouter Router, ModalDialog Dialog) Open(Action<ModalDialog> configure)
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var dialog = new ModalDialog { Dismissible = true };
        dialog.OwnerWindow = window;
        dialog.IsVisualNode = true;
        configure(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return (router, dialog);
    }

    [Theory]
    [InlineData(DialogButtons.OK, "OK")]
    [InlineData(DialogButtons.OKCancel, "Cancel")]
    [InlineData(DialogButtons.YesNo, "Yes")]
    [InlineData(DialogButtons.YesNoCancel, "Cancel")]
    public void AWindowDialogPreset_TargetsItsSafestButton(DialogButtons buttons, string expected)
    {
        var dialog = new WindowDialog { Buttons = buttons };

        Assert.Equal(expected, dialog.InitialFocusTarget()?.Text);
    }

    [Fact]
    public void AWindowDialogWithNoButtons_TargetsNothing()
    {
        var dialog = new WindowDialog { Buttons = null };

        Assert.Null(dialog.InitialFocusTarget());
    }

    [Theory]
    [InlineData(true, true, "Discard")]
    [InlineData(false, true, "Save")]
    [InlineData(true, false, "Save")]
    public void ACustomFooter_TargetsItsCancelButton_ElseItsDefault(bool nominateCancel, bool cancelEnabled, string expected)
    {
        var save = new Button { Text = "Save" };
        var discard = new Button { Text = "Discard", Enabled = cancelEnabled };
        var row = new Panel();
        row.Add(discard);
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = nominateCancel ? discard : null,
        };

        Assert.Equal(expected, dialog.InitialFocusTarget()?.Text);
    }

    [Theory]
    [InlineData(true, "Save")]
    [InlineData(false, "Cancel")]
    public void ANominatedInitialFocusButton_WinsOverCancel_WhileItIsEnabled(bool saveEnabled, string expected)
    {
        var save = new Button { Text = "Save", Enabled = saveEnabled };
        var cancel = new Button { Text = "Cancel" };
        var row = new Panel();
        row.Add(save);
        row.Add(cancel);
        var dialog = new WindowDialog
        {
            Buttons = null,
            Footer = row,
            DefaultButton = save,
            CancelButton = cancel,
            InitialFocusButton = save,
        };

        Assert.Equal(expected, dialog.InitialFocusTarget()?.Text);
    }

    [Fact]
    public void AFooterAssignedAfterAPreset_DoesNotTargetTheDiscardedPresetButton()
    {
        var save = new Button { Text = "Save" };
        var row = new Panel();
        row.Add(save);
        var dialog = new WindowDialog
        {
            Buttons = DialogButtons.OKCancel,
            Footer = row,
            DefaultButton = save,
        };

        Assert.Same(save, dialog.InitialFocusTarget());
    }

    [Fact]
    public void PlaceInitialFocus_FocusesTheTargetWithTheRing()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        dialog.PlaceInitialFocus();

        var focused = Assert.IsType<Button>(router.FocusedControl);
        Assert.Equal("Cancel", focused.Text);
        Assert.True(focused.IsFocusVisible);
    }

    [Fact]
    public void AModalDialog_OpensOnItsFirstBodyControl_EvenWhenTheFooterWasAssignedFirst()
    {
        var body = new FocusProbe();
        var footerButton = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(footerButton);
        var (router, _) = Open(d =>
        {
            d.Footer = row;
            d.Content = body;
        });

        Assert.Same(body, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNoFocusableBody_OpensOnItsDefaultButton()
    {
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Publish the draft?" };
            d.Buttons = DialogButtons.OKCancel;
            d.ConfirmText = "Publish";
        });

        Assert.Same(dialog.DefaultButton, router.FocusedControl);
    }

    [Fact]
    public void AModalDialogWithNeither_OpensOnTheDialogItself()
    {
        var close = new Button { Text = "Close" };
        var row = new Panel();
        row.Add(close);
        var (router, dialog) = Open(d =>
        {
            d.Content = new Label { Text = "Done." };
            d.Footer = row;
        });

        // ModalDialog is focusable, so the scope's own first-focusable walk lands on the dialog.
        Assert.Same(dialog, router.FocusedControl);
    }
}
