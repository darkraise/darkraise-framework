namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Lets the user pick a top-level window on a full-screen snapshot of the desktop.</summary>
/// <remarks>
/// The window under the cursor is highlighted, with its class, name, program and bounds beside the cursor; a left
/// release picks it. Esc or a right-click cancels. The calling process's own windows cannot be picked.
/// </remarks>
public static class WindowPicker
{
    /// <summary>Shows the capture overlay, on a thread of its own, until the user picks a window or cancels.</summary>
    /// <returns>The picked window; null when the user cancels or <paramref name="cancellationToken"/> is cancelled.</returns>
    public static Task<PickedWindow?> PickAsync(CancellationToken cancellationToken = default) =>
        CaptureOverlay.RunAsync<PickedWindow>(context => new WindowGesture(context), cancellationToken);
}
