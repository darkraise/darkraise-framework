namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A shape whose outline is a closed polygon. Subclasses supply the vertices; the outline, the
/// perimeter intersection and the inside label rect all derive from them, so a new polygonal
/// shape is one method.
/// </summary>
internal abstract class PolygonGeometry : IShapeGeometry
{
    public abstract ShapeRect DefaultSize { get; }

    /// <summary>Vertices in paint order, closed implicitly.</summary>
    internal abstract GraphPoint[] Vertices(float w, float h);

    public virtual void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        var v = Vertices(w, h);
        path.MoveTo(v[0].X, v[0].Y);
        for (int i = 1; i < v.Length; i++)
            path.LineTo(v[i].X, v[i].Y);
        path.CloseFigure();
    }

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        ShapeMath.RayToPolygon(new GraphPoint(w / 2f, h / 2f), target, Vertices(w, h));

    public virtual ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class RectangleGeometry : PolygonGeometry
{
    internal static RectangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 60f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class RoundedRectangleGeometry : PolygonGeometry
{
    internal static RoundedRectangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 60f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>Rounded corners via quarter arcs; the perimeter still uses the rectangle, which
    /// is within the corner radius of the true outline and never visible under an arrowhead.</summary>
    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float r = MathF.Min(cornerRadius, MathF.Min(w, h) / 2f);
        if (r <= 0f)
        {
            base.Outline(path, w, h, cornerRadius);
            return;
        }

        path.MoveTo(r, 0f);
        path.LineTo(w - r, 0f);
        path.ArcTo(w - 2f * r, 0f, 2f * r, 2f * r, 270f, 90f);
        path.LineTo(w, h - r);
        path.ArcTo(w - 2f * r, h - 2f * r, 2f * r, 2f * r, 0f, 90f);
        path.LineTo(r, h);
        path.ArcTo(0f, h - 2f * r, 2f * r, 2f * r, 90f, 90f);
        path.LineTo(0f, r);
        path.ArcTo(0f, 0f, 2f * r, 2f * r, 180f, 90f);
        path.CloseFigure();
    }
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class DiamondGeometry : PolygonGeometry
{
    internal static DiamondGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 120f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(w / 2f, 0f), new(w, h / 2f), new(w / 2f, h), new(0f, h / 2f)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside ? ShapeMath.LabelInset(w, h, w / 4f, h / 4f) : ShapeMath.LabelStrip(w, h, placement);
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class ParallelogramGeometry : PolygonGeometry
{
    internal static ParallelogramGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 60f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float skew = MathF.Min(w * 0.2f, h * 0.5f);
        return [new(skew, 0f), new(w, 0f), new(w - skew, h), new(0f, h)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, MathF.Min(w * 0.2f, h * 0.5f), ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class HexagonGeometry : PolygonGeometry
{
    internal static HexagonGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 140f, 60f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float inset = MathF.Min(w * 0.2f, h * 0.5f);
        return [new(inset, 0f), new(w - inset, 0f), new(w, h / 2f), new(w - inset, h), new(inset, h), new(0f, h / 2f)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, MathF.Min(w * 0.2f, h * 0.5f), ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class TriangleGeometry : PolygonGeometry
{
    internal static TriangleGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 100f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(w / 2f, 0f), new(w, h), new(0f, h)];

    /// <summary>The lower half is the only part wide enough for text.</summary>
    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(w / 4f, h / 2f, w / 2f, h / 2f - ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class EllipseGeometry : IShapeGeometry
{
    internal static EllipseGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => path.AddEllipse(0f, 0f, w, h);

    /// <summary>Analytic: scale to the unit circle, normalise the direction, scale back.</summary>
    public GraphPoint PerimeterToward(float w, float h, GraphPoint target)
    {
        float cx = w / 2f,
            cy = h / 2f;
        float dx = (target.X - cx) / MathF.Max(cx, 0.001f);
        float dy = (target.Y - cy) / MathF.Max(cy, 0.001f);
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.0001f)
            return new GraphPoint(w, cy);

        return new GraphPoint(cx + dx / length * cx, cy + dy / length * cy);
    }

    /// <summary>The inscribed rectangle of an ellipse is w/√2 × h/√2; padded slightly.</summary>
    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w * 0.15f, h * 0.15f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>
/// A starship in plan view, nose to the right so it reads with the left-to-right flow of a graph:
/// a hull that tapers to a point, two swept fins, and a notched tail. Wider than tall by default,
/// because a ship read at node size is recognisable by its silhouette and a square one is not.
/// </summary>
internal sealed class StarshipGeometry : PolygonGeometry
{
    internal static StarshipGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 150f, 70f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [
            new(w, h * 0.5f), // nose
            new(w * 0.72f, h * 0.74f),
            new(w * 0.42f, h), // lower fin tip
            new(w * 0.30f, h * 0.72f),
            new(0f, h * 0.86f), // tail, lower corner
            new(w * 0.13f, h * 0.5f), // exhaust notch
            new(0f, h * 0.14f), // tail, upper corner
            new(w * 0.30f, h * 0.28f),
            new(w * 0.42f, 0f), // upper fin tip
            new(w * 0.72f, h * 0.26f),
        ];

    /// <summary>
    /// The label lives in the hull, not the bounding box: the fins and the tapered nose are mostly
    /// empty, and text laid across them would overhang the silhouette on both sides.
    /// </summary>
    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, w * 0.22f, h * 0.28f)
            : ShapeMath.LabelStrip(w, h, placement);
}
