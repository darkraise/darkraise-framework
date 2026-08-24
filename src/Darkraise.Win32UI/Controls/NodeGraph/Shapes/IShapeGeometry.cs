namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// One shape's geometry in local space (origin at the node's top-left, size <c>w</c> × <c>h</c>).
/// Three questions: what to fill and stroke, where an edge meets the outline when aimed at a
/// point, and where the label goes. Implementations are stateless singletons.
/// </summary>
internal interface IShapeGeometry
{
    /// <summary>Append the closed outline. <paramref name="cornerRadius"/> is honoured only by shapes with corners.</summary>
    void Outline(IPathBuilder path, float w, float h, float cornerRadius);

    /// <summary>The outline point on the ray from the shape's centre toward <paramref name="target"/>.
    /// A target at the centre aims right, so a degenerate edge still has an endpoint.</summary>
    GraphPoint PerimeterToward(float w, float h, GraphPoint target);

    ShapeRect LabelRect(float w, float h, LabelPlacement placement);

    /// <summary>Size a node of this shape takes when it has no explicit one. Only Width/Height are read.</summary>
    ShapeRect DefaultSize { get; }
}
