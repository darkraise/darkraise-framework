namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The modal dialogs blocking each window handle, oldest first. A window under several dialogs at once (siblings shown
/// over one owner, or an application modal beside another) stays disabled until the last of them closes, and its
/// blocked-interaction cue and activation forward name the newest dialog still open.
/// </summary>
internal static class ModalBlocks
{
    private static readonly Lock s_lock = new();
    private static readonly Dictionary<IntPtr, List<WindowDialog>> s_blockers = [];

    /// <summary>
    /// Records <paramref name="dialog"/> as the newest blocker of <paramref name="handle"/> and points the cue and
    /// forward of <paramref name="window"/> (null for a bare handle) at it.
    /// </summary>
    internal static void Block(Window? window, IntPtr handle, WindowDialog dialog)
    {
        lock (s_lock)
        {
            if (!s_blockers.TryGetValue(handle, out var dialogs))
                s_blockers[handle] = dialogs = [];
            dialogs.Remove(dialog);
            dialogs.Add(dialog);
        }
        if (window is not null)
            PointAt(window, dialog);
    }

    /// <summary>
    /// Removes <paramref name="dialog"/> from the blockers of <paramref name="handle"/> and points
    /// <paramref name="window"/> at the newest one left. True when none is left, so the caller re-enables the window.
    /// </summary>
    internal static bool Release(Window? window, IntPtr handle, WindowDialog dialog)
    {
        WindowDialog? top = null;
        lock (s_lock)
        {
            if (s_blockers.TryGetValue(handle, out var dialogs))
            {
                dialogs.Remove(dialog);
                if (dialogs.Count == 0)
                    s_blockers.Remove(handle);
                else
                    top = dialogs[^1];
            }
        }
        if (window is not null)
            PointAt(window, top);
        return top is null;
    }

    /// <summary>The newest dialog blocking <paramref name="handle"/>, or null when none does.</summary>
    internal static WindowDialog? Top(IntPtr handle)
    {
        lock (s_lock)
            return s_blockers.TryGetValue(handle, out var dialogs) ? dialogs[^1] : null;
    }

    internal static bool IsBlocked(IntPtr handle) => Top(handle) is not null;

    private static void PointAt(Window window, WindowDialog? dialog)
    {
        window.BlockedInteractionHandler = dialog is null ? null : dialog.FlashAttention;
        window.BlockingDialog = dialog;
    }
}
