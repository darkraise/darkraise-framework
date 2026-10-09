namespace Darkraise.Win32UI.Tests;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// <see cref="ModalDialog"/>'s result and close model. Until this existed the type closed by
/// assigning <c>IsOpen = false</c> and reported nothing, so a consumer could not tell a confirm from
/// a dismissal, and nothing could refuse a close.
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogResultTests
{
    public ModalDialogResultTests() => ThemeManager.Initialize();

    [Fact]
    public void CloseRecordsItsResult()
    {
        var dialog = new ModalDialog { IsOpen = true };

        dialog.Close(DialogResult.OK);

        Assert.Equal(DialogResult.OK, dialog.Result);
        Assert.False(dialog.IsOpen);
    }

    [Fact]
    public void ReopeningClearsThePreviousResult()
    {
        var dialog = new ModalDialog { IsOpen = true };
        dialog.Close(DialogResult.OK);

        dialog.IsOpen = true;

        // These are long-lived fields reopened repeatedly, so a stale OK would be reported for every
        // later dismissal of the same instance.
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void RequestCloseHonoursAVeto()
    {
        var dialog = new ModalDialog { IsOpen = true };
        dialog.Closing += a => a.Cancel = true;

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.True(dialog.IsOpen);
        Assert.Equal(DialogResult.None, dialog.Result);
    }

    [Fact]
    public void RequestClosePassesTheAttemptedResult()
    {
        var dialog = new ModalDialog { IsOpen = true };
        DialogResult seen = DialogResult.None;
        dialog.Closing += a =>
        {
            seen = a.Result;
            a.Cancel = true;
        };

        dialog.RequestClose(DialogResult.OK);

        Assert.Equal(DialogResult.OK, seen);
    }

    [Fact]
    public void AThrowingHandlerVetoes()
    {
        var dialog = new ModalDialog { IsOpen = true };
        dialog.Closing += _ => throw new System.InvalidOperationException("consumer bug");

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.True(dialog.IsOpen); // a bug in consumer code must not become a silent discard
    }

    [Fact]
    public void RequestCloseIsRefusedWhileBusy()
    {
        var dialog = new ModalDialog { IsOpen = true, IsBusy = true };
        int raised = 0;
        dialog.Closing += _ => raised++;

        Assert.False(dialog.RequestClose(DialogResult.Cancel));
        Assert.Equal(0, raised);
    }

    [Fact]
    public void EscapeCanBeVetoed()
    {
        var dialog = new ModalDialog { IsOpen = true, Dismissible = true };
        dialog.Closing += a => a.Cancel = true;

        dialog.OnKeyDownForTest(0x1B);

        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void EscapeCompletesWithCancel()
    {
        var dialog = new ModalDialog { IsOpen = true, Dismissible = true };

        dialog.OnKeyDownForTest(0x1B);

        Assert.False(dialog.IsOpen);
        Assert.Equal(DialogResult.Cancel, dialog.Result);
    }

    [Fact]
    public void TheCloseButtonReportsCancelAndCanBeVetoed()
    {
        var dialog = new ModalDialog { IsOpen = true, ShowCloseButton = true };
        int raised = 0;
        dialog.Closing += a =>
        {
            raised++;
            a.Cancel = true;
        };

        dialog.CloseButtonForTest.InvokeForTest();

        Assert.Equal(1, raised);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void AScrimClickReportsCancelAndCanBeVetoed()
    {
        var dialog = new ModalDialog
        {
            IsOpen = true,
            Dismissible = true,
            Width = 800,
            Height = 600,
        };
        int raised = 0;
        dialog.Closing += a =>
        {
            raised++;
            a.Cancel = true;
        };

        dialog.OnMouseDownForTest(2, 2); // top-left corner is scrim, never the centred card

        Assert.Equal(1, raised);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void AlertConfirmReportsOk()
    {
        var alert = new AlertDialog { ConfirmText = "Delete", IsOpen = true };

        alert.ConfirmForTest();

        Assert.Equal(DialogResult.OK, alert.Result);
        Assert.False(alert.IsOpen);
    }

    [Fact]
    public void AlertCancelReportsCancel()
    {
        var alert = new AlertDialog { ConfirmText = "Delete", IsOpen = true };

        alert.CancelForTest();

        Assert.Equal(DialogResult.Cancel, alert.Result);
    }

    [Fact]
    public void AlertRecordsItsConfirmBeforeHandlersRun()
    {
        var alert = new AlertDialog { ConfirmText = "Delete", IsOpen = true };
        DialogResult seenInsideHandler = DialogResult.None;
        alert.Confirmed += () =>
        {
            seenInsideHandler = alert.Result;
            alert.IsBusy = true; // defers the close; the consumer closes later
        };

        alert.ConfirmForTest();

        // Recorded BEFORE Confirmed fires, so the deferred close still reports the confirm that
        // actually happened rather than None.
        Assert.Equal(DialogResult.OK, seenInsideHandler);
        Assert.Equal(DialogResult.OK, alert.Result);
    }

    [Fact]
    public void ModalPresetRequiresAVerbLabel()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.OKCancel };

        // modals.md: buttons here name the result — never "OK" / "Yes".
        Assert.Throws<System.InvalidOperationException>(() => dialog.IsOpen = true);
    }

    [Fact]
    public void ModalPresetBuildsAVerbRowOnOpen()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.OKCancel, ConfirmText = "Save changes" };

        dialog.IsOpen = true;

        Assert.NotNull(dialog.DefaultButton);
        Assert.Equal("Save changes", dialog.DefaultButton!.Text);
        Assert.NotNull(dialog.Footer);
    }

    [Fact]
    public void ModalRejectsYesNoPresets()
    {
        var dialog = new ModalDialog { Buttons = DialogButtons.YesNo, ConfirmText = "Keep" };

        Assert.Throws<System.InvalidOperationException>(() => dialog.IsOpen = true);
    }

    [Fact]
    public void ModalPresetConfirmClosesWithOk()
    {
        var dialog = new ModalDialog
        {
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Save changes",
            IsOpen = true,
        };

        dialog.DefaultButton!.OnClick();

        Assert.Equal(DialogResult.OK, dialog.Result);
    }

    [Fact]
    public void AlertDialogKeepsItsOwnFooter()
    {
        var alert = new AlertDialog { ConfirmText = "Delete" };

        // AlertDialog builds its own footer; Buttons defaults to null so the lazy preset build is a
        // no-op for it and it never grows a second row.
        alert.IsOpen = true;

        Assert.Null(alert.Buttons);
    }
}
