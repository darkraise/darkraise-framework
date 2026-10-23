namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Lets the user pick a point and its colour on a full-screen snapshot of the desktop.</summary>
/// <remarks>
/// A magnifier and the point's coordinates and colour follow the cursor; a left release picks. Esc or a right-click
/// cancels.
/// </remarks>
public static class PointPicker
{
    /// <summary>Shows the capture overlay, on a thread of its own, until the user picks a point or cancels.</summary>
    /// <returns>The picked point; null when the user cancels or <paramref name="cancellationToken"/> is cancelled.</returns>
    public static Task<PickedPoint?> PickAsync(CancellationToken cancellationToken = default) =>
        CaptureOverlay.RunAsync<PickedPoint>(context => new PointGesture(context), cancellationToken);
}
