namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHandleVisibilityTests
{
    public NodeGraphHandleVisibilityTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 400f,
                Y = 100f,
                Width = 100f,
                Height = 50f,
            }
        );
        return graph;
    }

    private static int HandlesPainted(NodeGraph graph, string id)
    {
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        return graph.HostFor(graph.Nodes[id]!)!.HandlePaintCountForTests;
    }

    [Fact]
    public void HandlesAreHiddenUntilTheNodeIsHovered()
    {
        var graph = TwoNodes();

        Assert.Equal(GraphHandleVisibility.OnHover, graph.Options.Nodes.HandleVisibility);
        Assert.Equal(0, HandlesPainted(graph, "a"));

        graph.UpdateHover(150, 125);
        Assert.True(graph.Nodes["a"]!.Hovered);
        Assert.True(HandlesPainted(graph, "a") >= 2);
        Assert.Equal(0, HandlesPainted(graph, "b"));

        graph.UpdateHover(50, 50);
        Assert.False(graph.Nodes["a"]!.Hovered);
        Assert.Equal(0, HandlesPainted(graph, "a"));
    }

    [Fact]
    public void ASelectedNodeShowsItsHandlesWithoutHover()
    {
        var graph = TwoNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        Assert.True(HandlesPainted(graph, "a") >= 2);
        Assert.Equal(0, HandlesPainted(graph, "b"));
    }

    [Fact]
    public void AlwaysShowsEveryNodeHandles()
    {
        var graph = TwoNodes();
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.True(HandlesPainted(graph, "a") >= 2);
        Assert.True(HandlesPainted(graph, "b") >= 2);
    }

    /// <summary>
    /// A connection drag shows the drop target its handles, and shows them to no one else. Painting
    /// every node's handles for the length of a drag -- which is what keying on the graph's own
    /// IsConnecting did -- made the node the drop would actually land on indistinguishable from the
    /// rest of the graph.
    /// </summary>
    [Fact]
    public void AConnectionDragShowsHandlesOnTheDropTargetOnly()
    {
        var graph = TwoNodes();
        var a = graph.Nodes["a"]!;
        var source = a.Handles.First(h => h.Kind == HandleKind.Source);

        graph.BeginConnectionForTests(a, source, 200, 125);
        graph.UpdateConnectionForTests(700, 500);
        Assert.Null(graph.ConnectionSnapNode);
        Assert.Equal(0, HandlesPainted(graph, "b"));

        // Onto b's left port.
        graph.UpdateConnectionForTests(400, 125);
        Assert.Same(graph.Nodes["b"], graph.ConnectionSnapNode);
        Assert.True(HandlesPainted(graph, "b") >= 2);

        graph.CancelConnectionForTests();
        Assert.Equal(0, HandlesPainted(graph, "b"));
    }

    [Fact]
    public void ANodeWithoutBackgroundPaintsNoCardChromeUntilHoveredOrSelected()
    {
        var graph = TwoNodes();
        var a = graph.Nodes["a"]!;
        a.ShowBackground = false;

        var host = graph.HostFor(a)!;
        Assert.Null(host.CurrentBoxStyle.Background);
        Assert.Null(host.CurrentBoxStyle.BorderColor);

        graph.UpdateHover(150, 125);
        Assert.Null(host.CurrentBoxStyle.Background);
        Assert.NotNull(host.CurrentBoxStyle.BorderColor);

        graph.UpdateHover(50, 50);
        graph.SelectNode(a);
        Assert.Null(host.CurrentBoxStyle.Background);
        Assert.Equal(2f, host.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void AShapeWithoutBackgroundPaintsNeitherFillNorStrokeButKeepsItsLabel()
    {
        var graph = TwoNodes();
        var shape = new GraphNode
        {
            Id = "s",
            Type = "shape",
            Shape = GraphShape.Diamond,
            Label = "Hello",
            X = 100f,
            Y = 300f,
            Width = 120f,
            Height = 60f,
            ShowBackground = false,
        };
        graph.Nodes.Add(shape);
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillPath" && r.W > 100f);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "StrokePath" && r.W > 100f);
        Assert.Contains(ctx.Texts, t => t.Text == "Hello");

        graph.SelectNode(shape);
        ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath" && r.W > 100f);
    }

    [Fact]
    public void ShowBackgroundRoundTripsThroughJson()
    {
        var graph = TwoNodes();
        graph.Nodes["a"]!.ShowBackground = false;

        var copy = new NodeGraph();
        copy.LoadJson(graph.ToJson());

        Assert.False(copy.Nodes["a"]!.ShowBackground);
        Assert.True(copy.Nodes["b"]!.ShowBackground);
    }
}
