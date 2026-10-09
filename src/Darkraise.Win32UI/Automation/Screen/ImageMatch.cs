using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Result of an image finding operation.
/// </summary>
public sealed class ImageMatch
{
    /// <summary>Location of the match in screen coordinates.</summary>
    public AutoRect Rect { get; }

    /// <summary>X coordinate of the match (left edge).</summary>
    public int X => Rect.Left;

    /// <summary>Y coordinate of the match (top edge).</summary>
    public int Y => Rect.Top;

    /// <summary>Center point of the match in screen coordinates.</summary>
    public AutoPoint Center => Rect.Center;

    public ImageMatch(AutoRect rect) => Rect = rect;

    /// <summary>Clicks at the center of the found image.</summary>
    public void MouseClick() => Mouse.Click(Center);

    /// <summary>Clicks at a relative offset within the found image.</summary>
    public void MouseClick(int offsetX, int offsetY) => Mouse.Click(Rect.Left + offsetX, Rect.Top + offsetY);

    /// <summary>Moves the mouse to the center of the found image.</summary>
    public void MouseMove() => Mouse.Move(Center);

    /// <summary>Right-clicks at the center of the found image.</summary>
    public void MouseRightClick() => Mouse.RightClick(Center.X, Center.Y);

    public override string ToString() => $"Match at {Rect}";
}
