namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Lets the user select a region on a full-screen snapshot of the desktop.</summary>
/// <remarks>
/// Press, drag and release select, both corner pixels included; a click without movement inside the selection keeps
/// it; arrow keys move it and Shift+arrow keys resize it by one pixel; Enter or a double-click inside it confirms. Esc
/// or a right-click cancels.
/// </remarks>
public static class RegionPicker
{
    /// <summary>Shows the capture overlay, on a thread of its own, until the user confirms a region or cancels.</summary>
    /// <returns>The region and its pixels; null when the user cancels or <paramref name="cancellationToken"/> is cancelled.</returns>
    public static Task<PickedRegion?> PickAsync(
        RegionPickerOptions? options = null,
        CancellationToken cancellationToken = default
    ) => CaptureOverlay.RunAsync<PickedRegion>(context => new RegionGesture(context, options), cancellationToken);
}
