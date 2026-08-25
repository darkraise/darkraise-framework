namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>Fluent setters for the Spec 3b interaction flags, beside <see cref="GraphNodeShapeExtensions"/>.</summary>
public static class GraphInteractionExtensions
{
    public static GraphNode ZIndex(this GraphNode node, int zIndex)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.ZIndex = zIndex;
        return node;
    }

    public static GraphNode LabelEditable(this GraphNode node, bool editable = true)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.LabelEditable = editable;
        return node;
    }

    public static GraphEdge LabelEditable(this GraphEdge edge, bool editable = true)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.LabelEditable = editable;
        return edge;
    }

    /// <summary>A backdrop the user may select and delete but neither move nor resize.</summary>
    public static GraphAnnotation Locked(this GraphAnnotation annotation)
    {
        ArgumentNullException.ThrowIfNull(annotation);
        annotation.Movable = false;
        annotation.Resizable = false;
        return annotation;
    }
}
