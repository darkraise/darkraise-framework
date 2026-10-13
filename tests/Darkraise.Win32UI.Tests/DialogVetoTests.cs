namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Linq;
using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The close-veto contract shared by <see cref="Window"/>, <see cref="WindowDialog"/> and
/// <see cref="ModalDialog"/>. Native close gestures arrive only as WM_CLOSE, so these drive
/// <c>HandleMessage</c> on a never-Shown window exactly as <see cref="WindowClosingTests"/> does;
/// the suite's ban is on creating a real HWND, not on calling the message handler.
/// </summary>
[Collection("ThemeManager")]
public class DialogVetoTests
{
    public DialogVetoTests() => ThemeManager.Initialize();

    [Fact]
    public void DialogClosingArgs_CarryTheAttemptedResult()
    {
        var args = new DialogClosingEventArgs(DialogResult.OK);

        Assert.Equal(DialogResult.OK, args.Result);
        Assert.False(args.Cancel);
        Assert.IsAssignableFrom<WindowClosingEventArgs>(args);
    }

    private sealed class ProbeWindow : Window
    {
        public int ArgsCreated;

        protected override WindowClosingEventArgs CreateClosingArgs()
        {
            ArgsCreated++;
            return base.CreateClosingArgs();
        }

        public bool ApproveForTest() => TryApproveClose();

        public void DiscardForTest() => DiscardCloseApproval();
    }

    [Fact]
    public void TryApproveClose_ConsultsClosingOnceThenShortCircuits()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.ApproveForTest());
        Assert.True(window.ApproveForTest()); // already approved — must not ask again

        Assert.Equal(1, raised);
        Assert.Equal(1, window.ArgsCreated);
    }

    [Fact]
    public void TryApproveClose_ReturnsFalseWhenVetoed()
    {
        var window = new ProbeWindow();
        window.Closing += a => a.Cancel = true;

        Assert.False(window.ApproveForTest());
    }

    [Fact]
    public void DiscardCloseApproval_MakesTheNextAttemptAskAgain()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.ApproveForTest());
        window.DiscardForTest();
        Assert.True(window.ApproveForTest());

        Assert.Equal(2, raised);
    }

    [Fact]
    public void CaptionCloseButton_AsksBeforeClosing()
    {
        var window = new ProbeWindow();
        int raised = 0;
        window.Closing += a =>
        {
            raised++;
            a.Cancel = true;
        };

        // The caption X is a press-then-release pair on the framework's own chrome: the up-handler
        // acts only when the same button was pressed down first, and only when a title bar exists.
        window.TitleBar = new WindowTitleBar();
        window.HandleMessage(NativeConstants.WM_NCLBUTTONDOWN, (IntPtr)NativeConstants.HTCLOSE, IntPtr.Zero);
        window.HandleMessage(NativeConstants.WM_NCLBUTTONUP, (IntPtr)NativeConstants.HTCLOSE, IntPtr.Zero);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void RequestClose_PassesTheAttemptedResultToHandlers()
    {
        var dialog = new WindowDialog { Buttons = null };
        DialogResult seen = DialogResult.None;
        dialog.Closing += a =>
        {
            if (a is DialogClosingEventArgs d)
                seen = d.Result;
            a.Cancel = true;
        };

        Assert.False(dialog.RequestClose(DialogResult.OK));
        Assert.Equal(DialogResult.OK, seen);
        Assert.Equal(DialogResult.None, dialog.Result); // vetoed: nothing committed
    }

    [Fact]
    public void RequestClose_IsRefusedWhileBusy()
    {
        var dialog = new WindowDialog { Buttons = null, IsBusy = true };
        int raised = 0;
        dialog.Closing += _ => raised++;

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.Equal(0, raised);
    }

    [Fact]
    public void RequestClose_IgnoresASecondRequestOnceOneWentAhead()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ => raised++;

        Assert.True(dialog.RequestClose(DialogResult.OK));
        Assert.False(dialog.RequestClose(DialogResult.Cancel)); // key-repeat must not commit twice

        Assert.Equal(1, raised);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void Close_IsUnconditionalAndNeverAsks()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ => raised++;

        dialog.Close(DialogResult.OK);

        Assert.Equal(0, raised);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void RequestClose_DoesNotReenterFromInsideAClosingHandler()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ =>
        {
            raised++;
            // A handler that asks again must be a no-op, not a second trip through the veto.
            dialog.RequestClose(DialogResult.Cancel);
        };

        dialog.RequestClose(DialogResult.OK);

        Assert.Equal(1, raised);
        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void VetoedCaptionClose_LeavesTheDialogUntouched()
    {
        var dialog = new WindowDialog { Buttons = null };
        dialog.Closing += a => a.Cancel = true;

        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

        // The old arm assigned Result and re-enabled the owner BEFORE the base gate ran, so a veto
        // left the dialog open with its owner already restored.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void SwallowedCloseDoesNotBankAnApprovalForTheNextOne()
    {
        var dialog = new WindowDialog { Buttons = null, IsBusy = true };
        int raised = 0;
        dialog.Closing += _ => raised++;

        // The inherited unconditional close pre-approves WITHOUT marking the close as this dialog's
        // own, so the busy guard swallows the WM_CLOSE it leads to. That approval must not survive:
        // if it does, the next caption X skips the veto entirely.
        ((Window)dialog).Close();
        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // swallowed

        dialog.IsBusy = false;
        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero); // must still ask

        Assert.Equal(1, raised);
    }

    [Fact]
    public void AnInternallyDrivenCloseIsExemptFromTheBusyGuard()
    {
        var dialog = new WindowDialog { Buttons = null };
        int raised = 0;
        dialog.Closing += _ => raised++;

        // Close(result) is unconditional by contract — the CancellationToken registration in
        // ShowAsync uses it — so the WM_CLOSE it leads to must not be swallowed by the busy guard.
        dialog.Close(DialogResult.Cancel);
        dialog.IsBusy = true;
        dialog.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void UnconditionalCloseIsNotSwallowedWhileBusy()
    {
        var dialog = new WindowDialog { Buttons = null, IsBusy = true };

        dialog.Close(DialogResult.Cancel); // e.g. the CancellationToken registration

        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    private static IEnumerable<Control> Flatten(Control? c)
    {
        if (c is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var g in Flatten(child))
                yield return g;
        }
    }

    private static Button PresetButton(WindowDialog d, string text) =>
        Flatten(d.ContentRoot).OfType<Button>().Single(b => b.Text == text);

    [Fact]
    public void PresetButton_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;

        PresetButton(dialog, "OK").OnClick();

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void EscapeArm_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        Assert.False(router.HandleKeyDown(0x1B));

        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void EnterArm_HonoursAVeto()
    {
        var dialog = new WindowDialog { Buttons = DialogButtons.OKCancel };
        dialog.Closing += a => a.Cancel = true;
        var router = new InputRouter(dialog);
        dialog.SetInputRouterForTest(router);

        Assert.False(router.HandleKeyDown(0x0D));

        Assert.Equal(DialogResult.None, dialog.Result);
    }
}
