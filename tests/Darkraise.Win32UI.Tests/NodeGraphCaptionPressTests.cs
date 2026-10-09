namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCaptionPressTests
{
    public NodeGraphCaptionPressTests() => ThemeManager.Initialize();

    /// <summary>A captioned 24-unit icon node at graph (100, 100), zoom 1, plus a second one at (200, 100).</summary>
    private static NodeGraph TwoCaptionedIcons()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        graph.RegisterNodeType(
            "icon",
            _ => new Panel
            {
                Width = 24,
                Height = 24,
                IsVisualNode = true,
            }
        );
        graph.Options.Nodes.LabelPlacement = LabelPlacement.Below;
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Type = "icon",
                Label = "Fetch",
                X = 100f,
                Y = 100f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Type = "icon",
                Label = "Store",
                X = 200f,
                Y = 100f,
            }
        );
        return graph;
    }

    /// <summary>The centre of a node's caption, in graph space — which is screen space at zoom 1.</summary>
    private static (int X, int Y) CaptionCentre(NodeGraph graph, string id)
    {
        var node = graph.Nodes[id]!;
        var caption = graph.CaptionRect(node);
        return ((int)(node.X + caption.X + caption.Width / 2f), (int)(node.Y + caption.Y + caption.Height / 2f));
    }

    [Fact]
    public void APressOnACaptionSelectsItsNode()
    {
        var graph = TwoCaptionedIcons();
        var (x, y) = CaptionCentre(graph, "a");

        // Guard: the caption must genuinely lie outside the footprint, or this presses the host.
        Assert.True(y > graph.Nodes["a"]!.Y + graph.Nodes["a"]!.EffectiveHeight);

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.True(graph.Nodes["a"]!.Selected);
    }

    [Fact]
    public void APressOnACaptionDoesNotStartAMarquee()
    {
        var graph = TwoCaptionedIcons();
        var (x, y) = CaptionCentre(graph, "a");

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// Selecting from the caption must not arm a move: the drag would come from a point outside the
    /// host, where the press path's own grip and handle geometry is not defined.
    /// </summary>
    [Fact]
    public void ADragFromACaptionDoesNotMoveTheNode()
    {
        var graph = TwoCaptionedIcons();
        var node = graph.Nodes["a"]!;
        var (x, y) = CaptionCentre(graph, "a");
        float startX = node.X;

        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        graph.OnMouseMoveForTests(x + 40, y);
        graph.OnMouseUpForTests(MouseButton.Left, x + 40, y);

        Assert.Equal(startX, node.X, 3);
    }

    [Fact]
    public void CtrlOnACaptionTogglesMembershipTheWayCtrlOnTheBoxDoes()
    {
        var graph = TwoCaptionedIcons();
        graph.SelectNode(graph.Nodes["b"]!);
        var (x, y) = CaptionCentre(graph, "a");

        graph.OnMouseDownForTests(MouseButton.Left, x, y, control: true);

        Assert.True(graph.Nodes["a"]!.Selected);
        Assert.True(graph.Nodes["b"]!.Selected);
    }

    [Fact]
    public void APressOnBlankCanvasStillStartsAMarquee()
    {
        var graph = TwoCaptionedIcons();

        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);

        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
    }
}
