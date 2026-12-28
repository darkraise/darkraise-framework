namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Builds a geometry path backed by a Direct2D <c>ID2D1GeometrySink</c>.
/// Used by <c>SvgPathParser</c>, <c>Icon</c>, and controls that need custom shapes.
/// </summary>
public interface IPathBuilder : IDisposable
{
    // ── Cursor movement ──

    /// <summary>Begin a new subpath at the given point without drawing.</summary>
    void MoveTo(float x, float y);

    /// <summary>Add a line from the current point to (<paramref name="x"/>, <paramref name="y"/>).</summary>
    void LineTo(float x, float y);

    /// <summary>
    /// Fills what the figures wind around, as glyph outlines are made, so that figures which overlap leave no hole. Called
    /// before the first figure; without it a point inside two figures is outside the path.
    /// </summary>
    void FillByWinding() { }

    // ── Curves ──

    /// <summary>
    /// Add an elliptical arc from the current point.
    /// The arc is defined by a bounding rect (<paramref name="x"/>, <paramref name="y"/>,
    /// <paramref name="w"/>, <paramref name="h"/>), a start angle, and a sweep angle (degrees).
    /// </summary>
    void ArcTo(float x, float y, float w, float h, float startAngle, float sweepAngle);

    /// <summary>
    /// Add a cubic Bézier curve from the current point to (<paramref name="x"/>, <paramref name="y"/>)
    /// with control points (<paramref name="cx1"/>, <paramref name="cy1"/>) and
    /// (<paramref name="cx2"/>, <paramref name="cy2"/>).
    /// </summary>
    void BezierTo(float cx1, float cy1, float cx2, float cy2, float x, float y);

    // ── Absolute segment primitives ──

    /// <summary>Add a line segment from (<paramref name="x1"/>, <paramref name="y1"/>) to (<paramref name="x2"/>, <paramref name="y2"/>).</summary>
    void AddLine(float x1, float y1, float x2, float y2);

    /// <summary>
    /// Add an elliptical arc defined by a bounding rect, start angle, and sweep angle (degrees).
    /// </summary>
    void AddArc(float x, float y, float w, float h, float startAngle, float sweepAngle);

    /// <summary>Add a complete ellipse figure.</summary>
    void AddEllipse(float x, float y, float w, float h);

    /// <summary>
    /// Add a cubic Bézier segment with explicit start point
    /// (<paramref name="x1"/>, <paramref name="y1"/>) and end point
    /// (<paramref name="x2"/>, <paramref name="y2"/>).
    /// </summary>
    void AddBezier(float x1, float y1, float cx1, float cy1, float cx2, float cy2, float x2, float y2);

    // ── Figure control ──

    /// <summary>Close the current figure by drawing a line back to its start point.</summary>
    void CloseFigure();

    /// <summary>Start a new open figure at the current point.</summary>
    void StartFigure();

    /// <summary>
    /// Add a rounded-rectangle figure with uniform corner radius.
    /// </summary>
    void AddRoundedRect(float x, float y, float w, float h, float radius);

    /// <summary>
    /// Add a rounded-rectangle figure with per-corner radii (CSS border-radius order:
    /// top-left, top-right, bottom-right, bottom-left).
    /// </summary>
    void AddRoundedRect(float x, float y, float w, float h, CornerRadius radius)
    {
        // Default implementation delegates to uniform if all corners are equal
        if (radius.IsUniform || !radius.HasRounding)
        {
            AddRoundedRect(x, y, w, h, radius.TopLeft);
            return;
        }

        float tl = radius.TopLeft,
            tr = radius.TopRight;
        float br = radius.BottomRight,
            bl = radius.BottomLeft;

        MoveTo(x + tl, y);
        LineTo(x + w - tr, y);
        if (tr > 0)
            ArcTo(x + w - tr * 2, y, tr * 2, tr * 2, 270, 90);
        LineTo(x + w, y + h - br);
        if (br > 0)
            ArcTo(x + w - br * 2, y + h - br * 2, br * 2, br * 2, 0, 90);
        LineTo(x + bl, y + h);
        if (bl > 0)
            ArcTo(x, y + h - bl * 2, bl * 2, bl * 2, 90, 90);
        LineTo(x, y + tl);
        if (tl > 0)
            ArcTo(x, y, tl * 2, tl * 2, 180, 90);
        CloseFigure();
    }
}
