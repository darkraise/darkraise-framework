namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>
/// Runs a <see cref="WindowDialog"/> as a blocking modal: <see cref="Run"/> shows it and pumps a nested
/// message loop until it closes. The dialog owns modality and its own Enter/Esc handling, which the
/// focused control is offered first; a text box forwards the Enter and Esc it does not handle.
/// </summary>
internal static class DialogModalHost
{
    /// <summary>
    /// The window a blocking dialog should be owned by: the foreground window when it is one of this
    /// app's own, otherwise the app's last visible, enabled window, otherwise none. A foreign process's
    /// window or a popup is never returned — a dialog owned by one would follow it, or die with it.
    /// </summary>
    internal static Window? ActiveOwnerWindow()
    {
        var live = new List<(Window Window, IntPtr Handle, bool Usable)>();
        foreach (var window in Window.LiveWindows)
        {
            IntPtr handle = window.Handle;
            bool usable = handle != IntPtr.Zero && NativeMethods.IsWindowVisible(handle) && NativeMethods.IsWindowEnabled(handle);
            live.Add((window, handle, usable));
        }
        return ResolveOwner(NativeMethods.GetForegroundWindow(), live);
    }

    /// <summary>The decision behind <see cref="ActiveOwnerWindow"/>, pure so it is testable without windows.
    /// <paramref name="live"/> is in the order the windows were shown.</summary>
    internal static Window? ResolveOwner(IntPtr foreground, IReadOnlyList<(Window Window, IntPtr Handle, bool Usable)> live)
    {
        if (foreground != IntPtr.Zero)
            foreach (var entry in live)
                if (entry.Handle == foreground)
                    return entry.Window;
        for (int i = live.Count - 1; i >= 0; i--)
            if (live[i].Usable)
                return live[i].Window;
        return null;
    }

    /// <summary>Shows the dialog, which places its initial focus, and only then runs <paramref name="onShown"/>, so a
    /// caller's own focus call wins over the dialog's rule.</summary>
    internal static void Open(WindowDialog dialog, Action show, Action? onShown)
    {
        show();
        onShown?.Invoke();
        ThemedDialogs.RaiseShown(dialog);
    }

    /// <summary>
    /// Shows <paramref name="dialog"/> and pumps a nested message loop until it closes, then returns its
    /// result. The dialog owns modality — it disables <paramref name="owner"/> on show and restores it on
    /// close — and its own key handling; the pump intercepts nothing. <paramref name="onShown"/> runs once
    /// the window exists (for initial focus).
    /// <para>A <c>WM_QUIT</c> pulled while the dialog is open ends the loop; the dialog is then closed
    /// synchronously as cancelled so the owner is re-enabled before this returns, and the quit is
    /// re-posted for the outer loop.</para>
    /// </summary>
    internal static DialogResult Run(WindowDialog dialog, Window? owner, Action? onShown = null)
    {
        bool closed = false;
        dialog.Closed += _ => closed = true;

        try
        {
            Open(
                dialog,
                () =>
                {
                    if (owner is not null)
                        dialog.Show(owner);
                    else
                        dialog.Show(IntPtr.Zero);
                },
                onShown
            );
        }
        catch
        {
            CloseNow(dialog);
            throw;
        }

        int getMessageResult = 1; // >0 normal; 0 = WM_QUIT pulled; -1 = error
        int quitCode = 0;
        // A dialog waiting on the user is a legitimate block of the outer pump, not a stall.
        UiThreadWatchdog.Pause();
        try
        {
            while (!closed)
            {
                getMessageResult = NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0);
                if (getMessageResult <= 0)
                {
                    if (getMessageResult == 0)
                        quitCode = (int)msg.wParam;
                    break;
                }
                MessageLoop.HandleMessageInline(in msg);
            }
        }
        finally
        {
            UiThreadWatchdog.Resume();
        }

        if (!closed)
            CloseNow(dialog);
        if (getMessageResult == 0)
            NativeMethods.PostQuitMessage(quitCode); // the outer loop still has to see the quit
        return dialog.Result;
    }

    /// <summary>Close <paramref name="dialog"/> as cancelled before returning: <see cref="WindowDialog.Close"/>
    /// only posts WM_CLOSE, which nothing would dispatch once the pump has stopped.</summary>
    private static void CloseNow(WindowDialog dialog)
    {
        dialog.Close(DialogResult.Cancel);
        if (dialog.Handle != IntPtr.Zero && NativeMethods.IsWindow(dialog.Handle))
            NativeMethods.SendMessage(dialog.Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }
}
