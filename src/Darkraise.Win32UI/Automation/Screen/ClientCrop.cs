using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>A window's rectangles, in physical screen pixels.</summary>
/// <param name="Frame">What the desktop shows of the window: without its shadow and its invisible resize borders.</param>
/// <param name="Client">The client area to take a picture of: the window's own, or that of a child window in it.</param>
/// <param name="Border">
/// How far the frame lies inside the rectangle the window itself has, as wide as its invisible resize borders are, and its style.
/// </param>
internal readonly record struct WindowBounds(AutoRect Frame, AutoRect Client, (int Left, int Top, uint Style) Border)
{
    /// <summary>Whether a captured picture shows the window in the size it has here.</summary>
    public bool IsShownBy(int capturedWidth, int capturedHeight) =>
        (Frame.Width, Frame.Height) == (capturedWidth, capturedHeight);
}

/// <summary>Which pixels of a captured window belong into the picture of its client area.</summary>
/// <param name="Source">The pixels to take, measured from the captured picture's corner.</param>
/// <param name="Left">The column of the answer the first of them goes to.</param>
/// <param name="Top">The row of the answer the first of them goes to.</param>
/// <param name="Width">The width of the answer: the width asked for, whatever part of it the window covers.</param>
/// <param name="Height">The height of the answer.</param>
internal readonly record struct ClientCrop(AutoRect Source, int Left, int Top, int Width, int Height)
{
    /// <summary>False when nothing of what was asked for is in the captured picture.</summary>
    public bool HasPixels => Source.Width > 0 && Source.Height > 0;

    /// <summary>
    /// The crop for <paramref name="part"/> of the client area, null for all of it. A captured picture of another size than
    /// the window's is from before or after a resize. That changes the window's own client area as much as the window, but
    /// says nothing about a child window in it, which is taken where it lies now.
    /// </summary>
    public static ClientCrop Of(int capturedWidth, int capturedHeight, WindowBounds bounds, bool isChild, AutoRect? part)
    {
        // A captured picture starts at the frame's corner, whatever its size: the invisible borders are never in it. That
        // holds as long as they are what they were when the capture opened; WindowCapture opens another when they change.
        var captured = AutoRect.FromXYWH(bounds.Frame.Left, bounds.Frame.Top, capturedWidth, capturedHeight);
        var client = bounds.Client;
        if (!isChild)
            client = client with
            {
                Right = Math.Max(client.Left, client.Right + capturedWidth - bounds.Frame.Width),
                Bottom = Math.Max(client.Top, client.Bottom + capturedHeight - bounds.Frame.Height),
            };
        var asked = part?.Offset(client.Left, client.Top) ?? client;
        var taken = new AutoRect(
            Math.Max(asked.Left, Math.Max(client.Left, captured.Left)),
            Math.Max(asked.Top, Math.Max(client.Top, captured.Top)),
            Math.Min(asked.Right, Math.Min(client.Right, captured.Right)),
            Math.Min(asked.Bottom, Math.Min(client.Bottom, captured.Bottom))
        );
        return new ClientCrop(
            taken.Offset(-captured.Left, -captured.Top),
            taken.Left - asked.Left,
            taken.Top - asked.Top,
            asked.Width,
            asked.Height
        );
    }
}
