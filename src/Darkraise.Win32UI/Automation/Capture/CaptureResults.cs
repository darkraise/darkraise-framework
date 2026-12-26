using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>A top-level window picked on the capture overlay: its identity and visible bounds when it was picked.</summary>
public sealed record PickedWindow(WindowHandle Window, string Name, string ClassName, string ProgramName, AutoRect Rect);

/// <summary>An element picked on the capture overlay: its identity, path and bounds when it was picked.</summary>
/// <param name="Window">The top-level window the element belongs to.</param>
/// <param name="Role">A canonical role name from <c>ElementRoleNames</c>.</param>
/// <param name="Name">Empty when the element has none.</param>
/// <param name="Path">The element's path from <paramref name="Window"/>'s client root, resolvable by <c>UIElementFinder.WithPath</c>.</param>
/// <param name="Rect">The element's bounds in screen pixels.</param>
public sealed record PickedElement(WindowHandle Window, string Role, string Name, string Path, AutoRect Rect);

/// <summary>A region selected on the capture overlay.</summary>
/// <param name="Rect">The selection in screen pixels.</param>
/// <param name="Image">The pixels of <paramref name="Rect"/> cropped from the overlay's snapshot.</param>
/// <param name="Window">
/// The top-level window under the middle of <paramref name="Rect"/> (<c>WindowBelow</c>), or a null handle over the bare
/// desktop.
/// </param>
public sealed record PickedRegion(AutoRect Rect, ImageData Image, WindowHandle Window = default);

/// <summary>A point picked on the capture overlay.</summary>
/// <param name="Point">The point in screen pixels.</param>
/// <param name="Argb">The pixel's colour in the snapshot, alpha 0xFF.</param>
/// <param name="Window">The top-level window under the point (<c>WindowBelow</c>), or a null handle over the bare desktop.</param>
public sealed record PickedPoint(AutoPoint Point, uint Argb, WindowHandle Window);

/// <summary>Options of <c>RegionPicker</c>.</summary>
public sealed record RegionPickerOptions
{
    /// <summary>When set, the card shows how often the selection matches the snapshot at this score.</summary>
    public double? MatchMinScore { get; init; }
}
