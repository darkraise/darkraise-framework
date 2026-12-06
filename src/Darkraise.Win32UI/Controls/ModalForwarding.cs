namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Decides where a modal-blocked window's activation goes. Windows hands a blocked owner's activation to its dialog
/// only on shell paths that consult the last active popup of a non-minimized window (a taskbar click, Alt+Tab); a direct
/// <c>SetForegroundWindow</c> or a restore from minimized activates the disabled window itself, so the window forwards
/// that activation to the enabled end of its blocking chain, as a native modal's owner does.
/// </summary>
internal static class ModalForwarding
{
    /// <summary>
    /// The window to activate in place of <paramref name="window"/>, or null when it is enabled, minimized, not
    /// blocked, a link of its blocking chain has a dead handle, or the chain returns to a window it passed.
    /// </summary>
    internal static Window? Target(Window window, bool minimized, Func<Window, bool> isEnabled, Func<IntPtr, bool> isLive)
    {
        if (minimized || isEnabled(window))
            return null;
        var visited = new HashSet<Window>(ReferenceEqualityComparer.Instance) { window };
        for (var link = window.BlockingDialog; link is not null; link = link.BlockingDialog)
        {
            if (!visited.Add(link) || !isLive(link.Handle))
                return null;
            if (isEnabled(link))
                return link;
        }
        return null;
    }
}
