namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>A BPMN event: a circle. Which ring style it paints is <c>ShapeContent</c>'s decision, from the shape kind.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnEventGeometry : IShapeGeometry
{
    internal static BpmnEventGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 40f, 40f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) => path.AddEllipse(0f, 0f, w, h);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        EllipseGeometry.Instance.PerimeterToward(w, h, target);

    /// <summary>Events are labelled below: the circle holds an icon, not text.</summary>
    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A gateway: a diamond labelled below, with a kind glyph inside.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnGatewayGeometry : PolygonGeometry
{
    internal static BpmnGatewayGeometry Instance { get; } = new();

    public override ShapeRect DefaultSize => new(0f, 0f, 50f, 50f);

    internal override GraphPoint[] Vertices(float w, float h) => DiamondGeometry.Instance.Vertices(w, h);

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A data object: a page with the top-right corner folded, labelled below.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnDataObjectGeometry : PolygonGeometry
{
    internal static BpmnDataObjectGeometry Instance { get; } = new();

    internal const float Fold = 10f;

    public override ShapeRect DefaultSize => new(0f, 0f, 36f, 48f);

    internal override GraphPoint[] Vertices(float w, float h) =>
        [new(0f, 0f), new(w - Fold, 0f), new(w, Fold), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A data store is the cylinder, labelled below.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnDataStoreGeometry : IShapeGeometry
{
    internal static BpmnDataStoreGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 50f, 50f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) =>
        CylinderGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        CylinderGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        ShapeMath.LabelStrip(w, h, placement == LabelPlacement.Above ? LabelPlacement.Above : LabelPlacement.Below);
}

/// <summary>A task: a rounded rectangle. The marker in its corner is decoration.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnTaskGeometry : IShapeGeometry
{
    internal static BpmnTaskGeometry Instance { get; } = new();

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) =>
        RoundedRectangleGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        RoundedRectangleGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        RoundedRectangleGeometry.Instance.LabelRect(w, h, placement);
}

/// <summary>A collapsed sub-process: a task whose label sits above the bottom marker.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnSubProcessGeometry : IShapeGeometry
{
    internal static BpmnSubProcessGeometry Instance { get; } = new();

    internal const float MarkerSize = 12f;

    public ShapeRect DefaultSize => new(0f, 0f, 120f, 70f);

    public void Outline(IPathBuilder path, float w, float h, float cornerRadius) =>
        RoundedRectangleGeometry.Instance.Outline(path, w, h, cornerRadius);

    public GraphPoint PerimeterToward(float w, float h, GraphPoint target) =>
        RoundedRectangleGeometry.Instance.PerimeterToward(w, h, target);

    public ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? ShapeMath.LabelInset(w, h - MarkerSize - ShapeMath.LabelPad, ShapeMath.LabelPad, ShapeMath.LabelPad)
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A pool: a rectangle with a rotated-title band down its left side. The label rect is
/// the body to the right of the band; the title comes from ShapeData and is painted in the band.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnPoolGeometry : PolygonGeometry
{
    internal static BpmnPoolGeometry Instance { get; } = new();

    internal const float BandWidth = 28f;

    public override ShapeRect DefaultSize => new(0f, 0f, 480f, 220f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(
                BandWidth + ShapeMath.LabelPad,
                ShapeMath.LabelPad,
                w - BandWidth - ShapeMath.LabelPad * 2f,
                ShapeMath.LabelStripHeight
            )
            : ShapeMath.LabelStrip(w, h, placement);
}

/// <summary>A lane: a pool band without the outer weight; same layout, narrower band.</summary>
[ThemeExempt("shape proportions and default sizes in graph units — geometry, not themed chrome")]
internal sealed class BpmnLaneGeometry : PolygonGeometry
{
    internal static BpmnLaneGeometry Instance { get; } = new();

    internal const float BandWidth = 22f;

    public override ShapeRect DefaultSize => new(0f, 0f, 450f, 100f);

    internal override GraphPoint[] Vertices(float w, float h) => [new(0f, 0f), new(w, 0f), new(w, h), new(0f, h)];

    public override ShapeRect LabelRect(float w, float h, LabelPlacement placement) =>
        placement == LabelPlacement.Inside
            ? new ShapeRect(
                BandWidth + ShapeMath.LabelPad,
                ShapeMath.LabelPad,
                w - BandWidth - ShapeMath.LabelPad * 2f,
                ShapeMath.LabelStripHeight
            )
            : ShapeMath.LabelStrip(w, h, placement);
}
