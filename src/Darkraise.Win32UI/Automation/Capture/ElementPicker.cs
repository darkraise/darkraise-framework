using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>Lets the user pick an element (an MSAA object) on a full-screen snapshot of the desktop.</summary>
/// <remarks>
/// The element under the cursor is highlighted, with its role, name and path beside the cursor; a left release picks
/// it. Esc or a right-click cancels. Elements are read on worker threads, so an application that does not answer
/// shows "Not responding" instead of freezing the overlay.
/// </remarks>
public static class ElementPicker
{
    /// <summary>Shows the capture overlay, on a thread of its own, until the user picks an element or cancels.</summary>
    /// <returns>
    /// The picked element; null when the user cancels or <paramref name="cancellationToken"/> is cancelled. The task
    /// faults with <see cref="TimeoutException"/>, whose message names the window, when the element under the cursor
    /// could not be read within 2 s.
    /// </returns>
    public static Task<PickedElement?> PickAsync(CancellationToken cancellationToken = default) =>
        PickAsync(ElementDescent.At, cancellationToken);

    internal static Task<PickedElement?> PickAsync(
        Func<nint, AutoPoint, CancellationToken, PickedElement?> lookup,
        CancellationToken cancellationToken
    ) => CaptureOverlay.RunAsync<PickedElement>(context => new ElementGesture(context, lookup), cancellationToken);
}
