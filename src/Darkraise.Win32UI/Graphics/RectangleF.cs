namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Axis-aligned rectangle with floating-point coordinates — the sub-pixel-precision counterpart to
/// <see cref="Layout.Rectangle"/>, used wherever geometry needs fractional scale factors (image fit maths,
/// Direct2D draw calls) rather than whole layout pixels.
/// </summary>
public readonly record struct RectangleF(float X, float Y, float Width, float Height)
{
    /// <summary>Left edge — same as <see cref="X"/>.</summary>
    public float Left => X;

    /// <summary>Top edge — same as <see cref="Y"/>.</summary>
    public float Top => Y;

    /// <summary>Right edge: <see cref="X"/> + <see cref="Width"/>.</summary>
    public float Right => X + Width;

    /// <summary>Bottom edge: <see cref="Y"/> + <see cref="Height"/>.</summary>
    public float Bottom => Y + Height;

    /// <summary>A zero-sized rectangle at the origin, returned by <see cref="ImageFit.Compute"/> for degenerate inputs.</summary>
    public static RectangleF Empty => new(0, 0, 0, 0);
}
