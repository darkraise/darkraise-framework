namespace Darkraise.Tests.Win32UI;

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
}
