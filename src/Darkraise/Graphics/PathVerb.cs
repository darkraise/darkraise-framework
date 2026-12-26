namespace Darkraise.Graphics;

/// <summary>One step of a <see cref="GraphicsPath"/>, and how many of its points it takes.</summary>
public enum PathVerb : byte
{
    /// <summary>Starts a contour; takes one point.</summary>
    Move,

    /// <summary>A straight line; takes its end.</summary>
    Line,

    /// <summary>A quadratic Bézier curve; takes its control point and its end.</summary>
    Quadratic,

    /// <summary>A cubic Bézier curve; takes its two control points and its end.</summary>
    Cubic,

    /// <summary>Joins the contour's last point to its first; takes no point.</summary>
    Close,
}
