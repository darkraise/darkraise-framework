namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent setters so a shape node or a styled edge reads as one expression inside <see cref="NodeGraphBuilder"/>.</summary>
public static class GraphNodeShapeExtensions
{
    public static GraphNode Shape(this GraphNode node, GraphShape shape)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.Shape = shape;
        return node;
    }

    public static GraphNode Style(this GraphNode node, Action<GraphNodeStyle> configure)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(configure);
        configure(node.Style);
        return node;
    }

    public static GraphNode ShapeData(this GraphNode node, Action<GraphShapeData> configure)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(configure);
        node.ShapeData ??= new GraphShapeData();
        configure(node.ShapeData);
        return node;
    }

    public static GraphNode Perimeter(this GraphNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.EdgeAttachment = EdgeAttachment.Perimeter;
        return node;
    }

    public static GraphEdge Dash(this GraphEdge edge, GraphDash dash, DashStyle? custom = null)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.Dash = dash;
        edge.CustomDash = custom;
        return edge;
    }

    public static GraphEdge Markers(this GraphEdge edge, GraphMarker start, GraphMarker end)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.MarkerStart = start;
        edge.MarkerEnd = end;
        return edge;
    }

    public static GraphEdge Waypoints(this GraphEdge edge, params GraphPoint[] points)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.Waypoints.Replace(points);
        return edge;
    }

    public static GraphEdge CornerRadius(this GraphEdge edge, float radius)
    {
        ArgumentNullException.ThrowIfNull(edge);
        edge.CornerRadius = radius;
        return edge;
    }
}
