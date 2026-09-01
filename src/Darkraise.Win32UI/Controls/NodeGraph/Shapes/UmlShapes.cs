namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>A class box: a rectangle whose name sits in a top strip; compartments are painted by <c>ShapeContent</c>.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlClassGeometry : PolygonGeometry
{
    internal static UmlClassGeometry Instance { get; } = new();

    internal const float NameStrip = 26f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 120f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, 0f, w - ShapeMath.LabelPad * 2f, NameStrip)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>An interface: a class box whose name strip also holds the «interface» stereotype.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlInterfaceGeometry : PolygonGeometry
{
    internal static UmlInterfaceGeometry Instance { get; } = new();

    internal const float NameStrip = 40f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 100f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>The lower half of the strip; the stereotype takes the upper half.</summary>
    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, NameStrip / 2f, w - ShapeMath.LabelPad * 2f, NameStrip / 2f)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A package: a body rectangle with a smaller tab on its top-left.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlPackageGeometry : PolygonGeometry
{
    internal static UmlPackageGeometry Instance { get; } = new();

    internal const float TabHeight = 16f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 110f);

    internal override GraphPoint[] Vertices(float w, float h)
    {
        float tabW = MathF.Min(w * 0.4f, 70f);
        return [new(0f, 0f), new(tabW, 0f), new(tabW, TabHeight), new(w, TabHeight), new(w, h), new(0f, h)];
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(ShapeMath.LabelPad, TabHeight, w - ShapeMath.LabelPad * 2f, h - TabHeight)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A component: a rectangle; the two small side tabs are decoration and do not move the perimeter.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlComponentGeometry : PolygonGeometry
{
    internal static UmlComponentGeometry Instance { get; } = new();

    internal const float TabWidth = 18f;

    internal const float TabHeight = 10f;

    public override ShapeRect DefaultSize => new(0f, 0f, 160f, 90f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h, TabWidth, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>
/// An actor: a stick figure. The perimeter is its bounding box so edges attach around the figure;
/// the label defaults below because there is no room inside a figure for text.
/// </summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlActorGeometry : PolygonGeometry
{
    internal static UmlActorGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 40f, 70f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    /// <summary>The figure is stroked, not filled; the outline path is the figure itself.</summary>
    public override void Outline(IPathBuilder path, float w, float h, float cornerRadius)
    {
        float headR = MathF.Min(w, h) * 0.18f;
        float cx = w / 2f;
        path.AddEllipse(cx - headR, 0f, headR * 2f, headR * 2f);
        path.StartFigure();
        path.MoveTo(cx, headR * 2f);
        path.LineTo(cx, h * 0.62f); // spine
        path.StartFigure();
        path.MoveTo(0f, h * 0.35f);
        path.LineTo(w, h * 0.35f); // arms
        path.StartFigure();
        path.MoveTo(cx, h * 0.62f);
        path.LineTo(0f, h); // left leg
        path.StartFigure();
        path.MoveTo(cx, h * 0.62f);
        path.LineTo(w, h); // right leg
    }

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Above
            ? ShapeMath.LabelStrip(w, h, placement)
            : ShapeMath.LabelStrip(w, h, LabelPlacement.Below);
}

/// <summary>A use case is an ellipse with the ellipse's own attachment.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlUseCaseGeometry : IShapeGeometry
{
    internal static UmlUseCaseGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 150f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) =>
        EllipseGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        EllipseGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) => EllipseGeometry.Instance.LabelRect(w, h, placement);
}

/// <summary>A note: a rectangle with the top-right corner folded.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class UmlNoteGeometry : PolygonGeometry
{
    internal static UmlNoteGeometry Instance { get; } = new();

    internal const float Fold = 14f;

    public override ShapeRect DefaultSize => new(0f, 0f, 150f, 80f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w - Fold, 0f), new(w, Fold), new(w, h), new(0f, h)];
}
