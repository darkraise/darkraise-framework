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

    /// <summary>
    /// How closely the match agrees with its template, from 0 to 1: 1 minus the mean per-channel absolute difference
    /// over the template's opaque pixels (alpha above 0), divided by 255. A colour match scores 1.
    /// </summary>
    public double Score { get; }

    /// <summary>X coordinate of the match (left edge).</summary>
    public int X => Rect.Left;

    /// <summary>Y coordinate of the match (top edge).</summary>
    public int Y => Rect.Top;

    /// <summary>Center point of the match in screen coordinates.</summary>
    public AutoPoint Center => Rect.Center;

    /// <exception cref="ArgumentOutOfRangeException"><paramref name="score"/> is NaN or outside [0, 1].</exception>
    public ImageMatch(AutoRect rect, double score = 1)
    {
        if (double.IsNaN(score) || score < 0 || score > 1)
            throw new ArgumentOutOfRangeException(nameof(score), score, "A score lies between 0 and 1.");
        Rect = rect;
        Score = score;
    }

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
