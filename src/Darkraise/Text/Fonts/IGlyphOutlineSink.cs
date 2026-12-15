namespace Darkraise.Text.Fonts;

/// <summary>
/// Receives a glyph's outline, contour by contour, in font units with y pointing up. Each contour is one
/// <see cref="MoveTo"/>, its segments and one <see cref="Close"/>; a line back to the start is left to the closing.
/// </summary>
public interface IGlyphOutlineSink
{
    /// <summary>Starts a contour.</summary>
    /// <param name="x">The x coordinate of its first point.</param>
    /// <param name="y">The y coordinate of its first point.</param>
    void MoveTo(float x, float y);

    /// <summary>Adds a straight line.</summary>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    void LineTo(float x, float y);

    /// <summary>Adds a quadratic Bézier curve, the segment of TrueType outlines.</summary>
    /// <param name="controlX">The x coordinate of the control point.</param>
    /// <param name="controlY">The y coordinate of the control point.</param>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    void QuadraticTo(float controlX, float controlY, float x, float y);

    /// <summary>Adds a cubic Bézier curve, the segment of PostScript outlines.</summary>
    /// <param name="control1X">The x coordinate of the first control point.</param>
    /// <param name="control1Y">The y coordinate of the first control point.</param>
    /// <param name="control2X">The x coordinate of the second control point.</param>
    /// <param name="control2Y">The y coordinate of the second control point.</param>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y);

    /// <summary>Ends the contour, joining its last point to its first.</summary>
    void Close();
}
