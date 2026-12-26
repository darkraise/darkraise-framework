namespace Darkraise.Layout.Painting;

/// <summary>A rectangle in CSS pixels, from the viewport's top left unless an item says otherwise.</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width, never negative.</param>
/// <param name="Height">The height, never negative.</param>
public readonly record struct DisplayRect(float X, float Y, float Width, float Height)
{
    /// <summary>The right edge.</summary>
    public float Right => X + Width;

    /// <summary>The bottom edge.</summary>
    public float Bottom => Y + Height;

    /// <summary>Whether the rectangle holds no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Whether a point lies inside: the left and top edges are in, the right and bottom ones out.</summary>
    /// <param name="x">The point's x.</param>
    /// <param name="y">The point's y.</param>
    /// <returns>True inside.</returns>
    public bool Contains(float x, float y) => x >= X && x < Right && y >= Y && y < Bottom;

    internal static DisplayRect Of(LayoutRect rect) => new(rect.X, rect.Y, Math.Max(0, rect.Width), Math.Max(0, rect.Height));

    internal DisplayRect Inflate(float top, float right, float bottom, float left) =>
        new(X - left, Y - top, Math.Max(0, Width + left + right), Math.Max(0, Height + top + bottom));
}

/// <summary>
/// An sRGB colour with straight alpha, each channel from 0 to 1; a colour from a wider space has been clipped to sRGB.
/// </summary>
/// <param name="R">Red.</param>
/// <param name="G">Green.</param>
/// <param name="B">Blue.</param>
/// <param name="A">Alpha: 0 transparent, 1 opaque.</param>
public readonly record struct DisplayColor(float R, float G, float B, float A)
{
    /// <summary>Whether the colour paints nothing.</summary>
    public bool IsTransparent => A <= 0;

    internal static DisplayColor Of(Css.Values.CssColor color) =>
        new(Channel(color.R), Channel(color.G), Channel(color.B), Channel(color.A));

    // This colour composited over another one.
    internal DisplayColor Over(DisplayColor under)
    {
        if (A >= 1 || under.A <= 0)
            return this;
        float below = under.A * (1 - A);
        float a = A + below;
        return new((R * A + under.R * below) / a, (G * A + under.G * below) / a, (B * A + under.B * below) / a, a);
    }

    private static float Channel(double value) => double.IsNaN(value) ? 0 : (float)Math.Clamp(value, 0, 1);
}

/// <summary>A corner's horizontal and vertical radius in CSS pixels; zero on either axis is a square corner.</summary>
/// <param name="X">The horizontal radius.</param>
/// <param name="Y">The vertical radius.</param>
public readonly record struct CornerRadius(float X, float Y)
{
    /// <summary>Whether the corner is square.</summary>
    public bool IsSquare => X <= 0 || Y <= 0;
}

/// <summary>The radii of a rectangle's four corners, already reduced so that adjacent ones do not overlap.</summary>
/// <param name="TopLeft">The top left corner.</param>
/// <param name="TopRight">The top right corner.</param>
/// <param name="BottomRight">The bottom right corner.</param>
/// <param name="BottomLeft">The bottom left corner.</param>
public readonly record struct BoxRadii(
    CornerRadius TopLeft,
    CornerRadius TopRight,
    CornerRadius BottomRight,
    CornerRadius BottomLeft
)
{
    /// <summary>Whether every corner is square.</summary>
    public bool IsSquare => TopLeft.IsSquare && TopRight.IsSquare && BottomRight.IsSquare && BottomLeft.IsSquare;

    // A point inside the rectangle is outside the rounded one when it lies beyond a corner's ellipse.
    internal bool Contains(DisplayRect rect, float x, float y)
    {
        if (!rect.Contains(x, y))
            return false;
        if (IsSquare)
            return true;
        return InCorner(TopLeft, rect.X + TopLeft.X, rect.Y + TopLeft.Y, x, y, x < rect.X + TopLeft.X && y < rect.Y + TopLeft.Y)
            && InCorner(
                TopRight,
                rect.Right - TopRight.X,
                rect.Y + TopRight.Y,
                x,
                y,
                x > rect.Right - TopRight.X && y < rect.Y + TopRight.Y
            )
            && InCorner(
                BottomRight,
                rect.Right - BottomRight.X,
                rect.Bottom - BottomRight.Y,
                x,
                y,
                x > rect.Right - BottomRight.X && y > rect.Bottom - BottomRight.Y
            )
            && InCorner(
                BottomLeft,
                rect.X + BottomLeft.X,
                rect.Bottom - BottomLeft.Y,
                x,
                y,
                x < rect.X + BottomLeft.X && y > rect.Bottom - BottomLeft.Y
            );
    }

    private static bool InCorner(CornerRadius radius, float cx, float cy, float x, float y, bool inCornerBox)
    {
        if (!inCornerBox || radius.IsSquare)
            return true;
        float dx = (x - cx) / radius.X;
        float dy = (y - cy) / radius.Y;
        return dx * dx + dy * dy <= 1;
    }

    // The radii of a box inset by the given widths (an inner border or padding edge): each shrinks by the adjacent
    // width, down to zero.
    internal BoxRadii Shrink(float top, float right, float bottom, float left) =>
        new(
            new(Math.Max(0, TopLeft.X - left), Math.Max(0, TopLeft.Y - top)),
            new(Math.Max(0, TopRight.X - right), Math.Max(0, TopRight.Y - top)),
            new(Math.Max(0, BottomRight.X - right), Math.Max(0, BottomRight.Y - bottom)),
            new(Math.Max(0, BottomLeft.X - left), Math.Max(0, BottomLeft.Y - bottom))
        );

    // The radii of a box grown by a spread or an outline: each grows by it, a square corner stays square.
    internal BoxRadii Grow(float by) => new(Grow(TopLeft, by), Grow(TopRight, by), Grow(BottomRight, by), Grow(BottomLeft, by));

    private static CornerRadius Grow(CornerRadius radius, float by) =>
        radius.IsSquare ? default : new(Math.Max(0, radius.X + by), Math.Max(0, radius.Y + by));
}

/// <summary>The line style of a border or outline side.</summary>
public enum BorderLineStyle
{
    /// <summary>No line: <c>none</c> or <c>hidden</c>.</summary>
    None,

    /// <summary>A solid line.</summary>
    Solid,

    /// <summary>Dashes.</summary>
    Dashed,

    /// <summary>Round dots.</summary>
    Dotted,

    /// <summary>Two lines with a gap, each a third of the width.</summary>
    Double,

    /// <summary>Carved in: the outer half darker on the top and left.</summary>
    Groove,

    /// <summary>Raised: the outer half lighter on the top and left.</summary>
    Ridge,

    /// <summary>The box looks pressed in.</summary>
    Inset,

    /// <summary>The box looks raised.</summary>
    Outset,
}

/// <summary>The line style of a text decoration.</summary>
public enum DecorationLineStyle
{
    /// <summary>A solid line.</summary>
    Solid,

    /// <summary>Two parallel lines.</summary>
    Double,

    /// <summary>Round dots.</summary>
    Dotted,

    /// <summary>Dashes.</summary>
    Dashed,

    /// <summary>A wave.</summary>
    Wavy,
}

/// <summary>How an image's pixels are sampled when it is drawn at another size.</summary>
public enum ImageInterpolation
{
    /// <summary>Smooth filtering (<c>image-rendering: auto</c>).</summary>
    Smooth,

    /// <summary>Nearest neighbour, so each source pixel is a sharp block (<c>pixelated</c>, <c>crisp-edges</c>).</summary>
    NearestNeighbor,
}
