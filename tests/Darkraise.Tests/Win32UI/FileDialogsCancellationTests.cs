namespace Darkraise.Tests.Win32UI;

using System.Threading;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FileDialogsCancellationTests
{
    public FileDialogsCancellationTests() => ThemeManager.Initialize();

    [Fact]
    public async Task OpenFileAsync_Overlay_AlreadyCancelledToken_CompletesImmediatelyWithNull()
    {
        // Perturbation: registering the cancellation callback BEFORE `dialog.IsOpen = true` (the
        // pre-existing ordering) fires the callback synchronously for an already-cancelled token
        // while IsOpen is still false, so the IsOpen setter's equal-value early-return swallows it
        // as a no-op; `dialog.IsOpen = true` two lines later then opens the dialog anyway and the
        // returned task hangs until a user manually dismisses it. `owner` needs no live HWND —
        // ContainerControl.Add only threads OwnerWindow/HWND-child creation when the parent already
        // has one, so this exercises the real FileDialogs.OpenFileAsync code path synchronously.
        var owner = new Window();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var task = FileDialogs.OpenFileAsync(owner, presentation: DialogPresentation.Overlay, cancellationToken: cts.Token);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Null(await task);
        Assert.Empty(owner.Children); // Closed's owner.Remove(dialog) already ran
    }

    [Fact]
    public async Task OpenFilesAsync_Overlay_AlreadyCancelledToken_CompletesImmediatelyWithNull()
    {
        // Same hazard as ShowOverlay, mirrored in ShowOverlayMany.
        var owner = new Window();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var task = FileDialogs.OpenFilesAsync(owner, presentation: DialogPresentation.Overlay, cancellationToken: cts.Token);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Null(await task);
        Assert.Empty(owner.Children);
    }
}
