namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>What the modal pump does with a WM_KEYDOWN it inspected.</summary>
internal enum ModalKeyDisposition
{
    /// <summary>Not a key the pump owns: translate and dispatch it as usual.</summary>
    Dispatch,

    /// <summary>The dialog's content claimed the key (e.g. an open inline editor): swallow it.</summary>
    Claimed,

    /// <summary>Esc, unclaimed: close the dialog.</summary>
    Close,

    /// <summary>Enter, unclaimed, with a default action: run it.</summary>
    DefaultAction,
}

/// <summary>
/// Runs a <see cref="ModalHostWindow"/> modally: disables the owner, shows and centers the
/// dialog, pumps a nested message loop until the dialog is destroyed, then restores the
/// owner. Enter invokes the dialog's <see cref="ModalHostWindow.DefaultAction"/>; Esc closes the
/// dialog (handled inline in the loop), intercepted before dispatch so they work even while a
/// native EDIT child holds focus — which is also why content that needs those keys must claim them
/// through <see cref="ModalHostWindow.KeyClaim"/> (see <see cref="ClassifyKeyDown"/>).
/// </summary>
internal static class DialogModalHost
{
    private const int VK_RETURN = 0x0D;
    private const int VK_ESCAPE = 0x1B;

    /// <summary>
    /// The pump's Enter/Esc policy, split out of <see cref="Run"/> so it is verifiable without a live
    /// message loop. Because both keys are inspected BEFORE <c>TranslateMessage</c>/
    /// <c>DispatchMessageW</c>, neither ever reaches the focused control: a dialog hosting an inline
    /// editor gets first refusal here or Esc would close the whole dialog instead of cancelling the
    /// edit. <paramref name="keyClaim"/> is consulted for those two keys only, and is the sole way the
    /// outcome can change — with no claim the dispositions are exactly what the loop did before.
    /// </summary>
    internal static ModalKeyDisposition ClassifyKeyDown(int virtualKey, bool hasDefaultAction, Func<int, bool>? keyClaim)
    {
        if (virtualKey is not (VK_ESCAPE or VK_RETURN))
            return ModalKeyDisposition.Dispatch;
        if (keyClaim?.Invoke(virtualKey) == true)
            return ModalKeyDisposition.Claimed;
        if (virtualKey == VK_ESCAPE)
            return ModalKeyDisposition.Close;
        return hasDefaultAction ? ModalKeyDisposition.DefaultAction : ModalKeyDisposition.Dispatch;
    }

    /// <summary>The window the dialog should be modal to — the current foreground window.</summary>
    public static IntPtr ActiveOwner() => NativeMethods.GetForegroundWindow();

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
            if (owner is not null)
                dialog.Show(owner);
            else
                dialog.Show(IntPtr.Zero);
            onShown?.Invoke();
            ThemedDialogs.RaiseShown(dialog);
        }
        catch
        {
            CloseNow(dialog);
            throw;
        }

        int getMessageResult = 1; // >0 normal; 0 = WM_QUIT pulled; -1 = error
        int quitCode = 0;
        while (!closed)
        {
            getMessageResult = NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0);
            if (getMessageResult <= 0)
            {
                if (getMessageResult == 0)
                    quitCode = (int)msg.wParam;
                break;
            }
            if (NativeWindow.TryDispatchNativeInput(in msg))
                continue;
            NativeMethods.TranslateMessage(in msg);
            NativeMethods.DispatchMessageW(in msg);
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

    public static void Run(ModalHostWindow dialog, IntPtr ownerHandle)
    {
        bool ownerDisabled = false;
        if (ownerHandle != IntPtr.Zero && NativeMethods.IsWindow(ownerHandle))
        {
            NativeMethods.EnableWindow(ownerHandle, false);
            ownerDisabled = true;
        }

        int getMessageResult = 1; // >0 = normal; 0 = WM_QUIT pulled out of the queue
        int swallowedQuitCode = 0;
        try
        {
            dialog.Show();
            Center(dialog, ownerHandle);

            while (NativeMethods.IsWindow(dialog.Handle))
            {
                getMessageResult = NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0);
                if (getMessageResult <= 0)
                {
                    if (getMessageResult == 0)
                        swallowedQuitCode = (int)msg.wParam;
                    break;
                }

                if (NativeWindow.TryDispatchNativeInput(in msg))
                    continue;

                if (msg.message == NativeConstants.WM_KEYDOWN)
                {
                    switch (ClassifyKeyDown((int)msg.wParam, dialog.DefaultAction is not null, dialog.KeyClaim))
                    {
                        case ModalKeyDisposition.Claimed:
                            continue;
                        case ModalKeyDisposition.Close:
                            dialog.Close(); // Result stays at its default (cancel)
                            continue;
                        case ModalKeyDisposition.DefaultAction:
                            dialog.DefaultAction!();
                            continue;
                    }
                }

                NativeMethods.TranslateMessage(in msg);
                NativeMethods.DispatchMessageW(in msg);
            }
        }
        finally
        {
            // Re-enable the owner even if Show()/dispatch threw — otherwise the owner window
            // would stay disabled and the whole app become unclickable.
            if (ownerDisabled && NativeMethods.IsWindow(ownerHandle))
            {
                NativeMethods.EnableWindow(ownerHandle, true);
                NativeMethods.SetForegroundWindow(ownerHandle);
            }
        }

        // If the nested loop swallowed a WM_QUIT (GetMessage returned 0), re-post it so the
        // app's outer message pump still sees the quit and can exit. (Raymond Chen's pattern.)
        if (getMessageResult == 0)
            NativeMethods.PostQuitMessage(swallowedQuitCode);
    }

    private static void Center(ModalHostWindow dialog, IntPtr ownerHandle)
    {
        // Centering happens in physical screen px, so measure the dialog's actual window
        // rect (Show() already grew the logical Width/Height by the monitor's DPI scale).
        int w = dialog.Width,
            h = dialog.Height;
        if (NativeMethods.GetWindowRect(dialog.Handle, out var self))
        {
            w = self.Width;
            h = self.Height;
        }
        int cx,
            cy;
        if (
            ownerHandle != IntPtr.Zero
            && NativeMethods.IsWindow(ownerHandle)
            && NativeMethods.GetWindowRect(ownerHandle, out var ownerRect)
        )
        {
            cx = ownerRect.Left + (ownerRect.Width - w) / 2;
            cy = ownerRect.Top + (ownerRect.Height - h) / 2;
        }
        else
        {
            // rcWork is already physical screen pixels, same as w/h above — fed straight in,
            // never through DpiUtil.ToPhysical.
            var work = ScreenArea.GetWorkArea();
            cx = work.Left + (work.Width - w) / 2;
            cy = work.Top + (work.Height - h) / 2;
        }

        NativeMethods.SetWindowPos(
            dialog.Handle,
            IntPtr.Zero,
            cx,
            cy,
            0,
            0,
            NativeConstants.SWP_NOSIZE | NativeConstants.SWP_NOZORDER
        );
    }
}
