namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>One grid line: where it sits in document pixels, and whether it is a cell edge.</summary>
public readonly record struct GridLine(double DocumentPosition, bool IsMajor);

/// <summary>What the canvas needs to know to draw the grid, resolved per paint from the view settings.</summary>
public readonly record struct CanvasGrid(bool Visible, int SpacingDocumentPx, int Subdivisions);

/// <summary>
/// The arithmetic behind the grid (FR-UI-09), kept as pure functions for the reason
/// <see cref="RulerScale"/> gives: a grid drawn beautifully at the wrong pitch looks like a grid.
///
/// <para>The grid is in DOCUMENT pixels and the view is not, so it scrolls and zooms with the picture
/// rather than sitting on the glass. A grid fixed to the screen would be a texture, not a measure.</para>
/// </summary>
public static class GridScale
{
    /// <summary>
    /// The closest two lines may come on screen, in physical pixels, before that rank of lines is
    /// dropped. Without it the default twenty-pixel grid at 10% is a line every two pixels — the picture
    /// disappears under a wash, and the further out a person zooms the more solid it gets. Subdivisions
    /// go first; when even the cell edges are closer than this, the grid stops drawing entirely rather
    /// than filling the canvas with ink.
    /// </summary>
    public const double MinLineSpacingPx = 4.0;

    /// <summary>
    /// Every grid line visible across a span, in document order.
    /// </summary>
    /// <param name="originDocumentPx">The document coordinate at the canvas's leading edge.</param>
    /// <param name="lengthPhysicalPx">How far the canvas runs on this axis, in physical pixels.</param>
    /// <param name="scale">Physical pixels per document pixel.</param>
    /// <param name="spacingDocumentPx">The distance between two major lines, in document pixels.</param>
    /// <param name="subdivisions">How many minor intervals each major interval is split into; below 1 yields no lines.</param>
    public static IEnumerable<GridLine> Lines(
        double originDocumentPx,
        double lengthPhysicalPx,
        double scale,
        int spacingDocumentPx,
        int subdivisions
    )
    {
        if (scale <= 0 || lengthPhysicalPx <= 0 || spacingDocumentPx <= 0 || subdivisions < 1)
            yield break;

        double major = spacingDocumentPx;
        if (major * scale < MinLineSpacingPx)
            yield break;

        double minor = major / subdivisions;
        double step = minor * scale >= MinLineSpacingPx ? minor : major;
        double end = originDocumentPx + (lengthPhysicalPx / scale);

        // Ceiling rather than floor: a line before the leading edge is off screen, and the grid is
        // anchored to the DOCUMENT's origin rather than to wherever the view happens to start — which is
        // what makes it stay put under the picture while a person scrolls.
        double first = Math.Ceiling(originDocumentPx / step) * step;

        for (double at = first; at <= end; at += step)
        {
            // Against a fraction of the step rather than an absolute epsilon, for the reason
            // RulerScale.Ticks gives: the accumulation drifts in proportion to the step.
            double fromMajor = Math.Abs(at - (Math.Round(at / major) * major));
            yield return new GridLine(at, fromMajor < step / 1000.0);
        }
    }
}
