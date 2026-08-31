namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCaptionViewportTests
{
    public NodeGraphCaptionViewportTests() => ThemeManager.Initialize();

    /// <summary>A 24-unit icon node at the graph origin, captioned below it.</summary>
    private static (NodeGraph Graph, GraphNode Node) CaptionedIcon()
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
        var node = new GraphNode
        {
            Id = "i",
            Type = "icon",
            Label = "Fetch",
            X = 0f,
            Y = 0f,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    [Fact]
    public void ANodeScrolledOffTheTopKeepsPaintingWhileItsCaptionIsOnScreen()
    {
        var (graph, node) = CaptionedIcon();
        var visual = graph.VisualBounds(node);

        // Guard: without a caption below the box this test would assert nothing.
        Assert.True(visual.Bottom > node.EffectiveHeight);

        // Park the footprint's bottom thirty screen pixels above the canvas — past the cull
        // overscan, so the footprint alone is out of view — at a zoom where the caption below it
        // still reaches the visible area.
        const float Zoom = 2f;
        float offsetY = -30f - node.EffectiveHeight * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        // Guard: the caption has to be genuinely on screen for the assertion below to mean anything.
        Assert.True(visual.Bottom * Zoom + offsetY > 0f);

        Assert.True(graph.HostFor(node)!.IsInViewport);
    }

    [Fact]
    public void ANodeAndItsCaptionBothOffScreenAreStillCulled()
    {
        var (graph, node) = CaptionedIcon();
        var visual = graph.VisualBounds(node);

        const float Zoom = 2f;
        // Far enough that even the caption's bottom clears the overscan.
        float offsetY = -200f - visual.Bottom * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        Assert.False(graph.HostFor(node)!.IsInViewport);
    }

    [Fact]
    public void ANodeWithNoOutsideCaptionCullsExactlyAsItDidBefore()
    {
        var graph = NodeGraphPaddingTests.Canvas();
        var (node, _) = NodeGraphPaddingTests.Card(graph);

        const float Zoom = 2f;
        float offsetY = -30f - node.EffectiveHeight * Zoom;
        graph.SetViewport(new GraphViewport(0f, offsetY, Zoom));

        Assert.False(graph.HostFor(node)!.IsInViewport);
    }
}
