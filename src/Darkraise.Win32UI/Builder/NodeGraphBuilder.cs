namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

/// <summary>Fluent builder for <see cref="NodeGraph"/>.</summary>
public class NodeGraphBuilder : ViewBuilder<NodeGraph, NodeGraphBuilder>
{
    public NodeGraphBuilder()
        : base(new NodeGraph()) { }

    /// <summary>Add a node to the graph.</summary>
    public NodeGraphBuilder Node(GraphNode node)
    {
        Control.Nodes.Add(node);
        return this;
    }

    /// <summary>Add an edge to the graph.</summary>
    public NodeGraphBuilder Edge(GraphEdge edge)
    {
        Control.Edges.Add(edge);
        return this;
    }

    /// <summary>Register a template that builds content for nodes of the given type.</summary>
    public NodeGraphBuilder NodeType(
        string type,
        Func<GraphNode, Control> contentFactory,
        IReadOnlyList<GraphHandle>? defaultHandles = null
    )
    {
        Control.RegisterNodeType(type, contentFactory, defaultHandles);
        return this;
    }

    public NodeGraphBuilder Snap(bool enabled = true, int cellWidth = 15, int cellHeight = 15)
    {
        Control.SnapToGrid = enabled;
        Control.SnapGrid = new Size(cellWidth, cellHeight);
        return this;
    }

    public NodeGraphBuilder ZoomRange(float min, float max)
    {
        Control.MinZoom = min;
        Control.MaxZoom = max;
        return this;
    }

    public NodeGraphBuilder FitOnLoad(bool fit = true)
    {
        Control.FitViewOnLoad = fit;
        return this;
    }

    public NodeGraphBuilder ConnectionLine(GraphEdgeRouting routing)
    {
        Control.ConnectionLineRouting = routing;
        return this;
    }

    public NodeGraphBuilder ValidateConnection(Func<GraphConnection, bool> predicate)
    {
        Control.IsValidConnection = predicate;
        return this;
    }
}
