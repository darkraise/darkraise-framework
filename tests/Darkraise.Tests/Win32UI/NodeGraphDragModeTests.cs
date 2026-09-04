namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphDragModeTests
{
    public NodeGraphDragModeTests() => ThemeManager.Initialize();

    internal static NodeGraph Canvas()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        return graph;
    }

    [Fact]
    public void DefaultModeIsMarquee()
    {
        Assert.Equal(CanvasDragMode.Marquee, Canvas().Options.Interaction.CanvasDragMode);
    }

    [Fact]
    public void LeftDragOnBlankCanvasMarqueesByDefault()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(50, 50);
        graph.OnMouseUpForTests(MouseButton.Left, 50, 50);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal(new GraphViewport(0f, 0f, 1f), graph.Viewport);
    }

    [Fact]
    public void LeftDragPansWhenTheModeIsPan()
    {
        var graph = Canvas();
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(520, 430);
        graph.OnMouseUpForTests(MouseButton.Left, 520, 430);
        Assert.Equal(20f, graph.Viewport.X, 3);
        Assert.Equal(30f, graph.Viewport.Y, 3);
    }

    [Fact]
    public void SpaceLeftDragPansInMarqueeMode()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400, space: true);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(510, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 510, 400);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void MiddleDragPansInMarqueeMode()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Middle, 500, 400);
        graph.OnMouseMoveForTests(515, 400);
        graph.OnMouseUpForTests(MouseButton.Middle, 515, 400);
        Assert.Equal(15f, graph.Viewport.X, 3);
    }

    [Fact]
    public void RightDragPansAndOpensNoMenu()
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(530, 400);
        graph.OnMouseUpForTests(MouseButton.Right, 530, 400);

        Assert.Equal(30f, graph.Viewport.X, 3);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void RightClickWithoutMovementOpensTheMenuOnRelease()
    {
        var graph = Canvas();
        GraphContextEventArgs? args = null;
        graph.ContextRequested += (_, e) => args = e;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Null(args);
        graph.OnMouseUpForTests(MouseButton.Right, 501, 400);

        Assert.NotNull(args);
        Assert.Equal(500f, args.Position.X, 3);
        Assert.Equal(new GraphViewport(0f, 0f, 1f), graph.Viewport);
    }

    [Theory]
    [InlineData(504, true)] // inside the 4 px tolerance
    [InlineData(505, false)] // one past it
    public void TheMenuDecisionSitsExactlyOnTheDragThreshold(int releaseX, bool expectMenu)
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        graph.OnMouseMoveForTests(releaseX, 400);
        graph.OnMouseUpForTests(MouseButton.Right, releaseX, 400);
        Assert.Equal(expectMenu ? 1 : 0, raised);
    }

    [Fact]
    public void AWheelMidRightDragDoesNotTurnItBackIntoAClick()
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        graph.OnMouseMoveForTests(600, 400);
        graph.OnMouseWheelForTests(120, 600, 400); // re-baselines the pan's press point
        graph.OnMouseUpForTests(MouseButton.Right, 600, 400);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void AWheelMidLeftDragPanDoesNotClearTheSelection()
    {
        var graph = Canvas();
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(600, 400);
        graph.OnMouseWheelForTests(120, 600, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 600, 400);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void ShiftSpaceLeftDragPans()
    {
        var graph = Canvas();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400, shift: true, space: true);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
    }

    [Fact]
    public void ALockedGraphNeverMarqueesEvenWithShift()
    {
        var graph = Canvas();
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseDownForTests(MouseButton.Left, 50, 50, shift: true);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void RightClickOnANodeReportsTheNodeOnRelease()
    {
        var graph = Canvas();
        var node = graph.Nodes["a"]!;
        var host = graph.HostFor(node)!;
        GraphContextEventArgs? args = null;
        graph.ContextRequested += (_, e) => args = e;

        graph.OnHostPressedForTests(host, MouseButton.Right, 10, 10);
        Assert.Null(args);
        graph.OnMouseUpForTests(MouseButton.Right, 110, 110);

        Assert.NotNull(args);
        Assert.Same(node, args.Node);
    }

    [Fact]
    public void RightDragFromANodePansWithoutAMenu()
    {
        var graph = Canvas();
        var host = graph.HostFor(graph.Nodes["a"]!)!;
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnHostPressedForTests(host, MouseButton.Right, 10, 10);
        graph.OnMouseMoveForTests(140, 110);
        graph.OnMouseUpForTests(MouseButton.Right, 140, 110);

        Assert.Equal(0, raised);
        Assert.Equal(30f, graph.Viewport.X, 3);
    }

    [Fact]
    public void ARightPressDuringALeftGestureIsIgnored()
    {
        var graph = Canvas();
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);

        graph.OnMouseDownForTests(MouseButton.Right, 520, 420);
        graph.OnMouseUpForTests(MouseButton.Right, 520, 420);

        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ALockedGraphStillOpensTheMenuOnRightRelease()
    {
        var graph = Canvas();
        graph.Options.Interaction.Interactive = false;
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Right, 500, 400);

        Assert.Equal(1, raised);
    }

    [Fact]
    public void ALockedGraphStillPansWithTheLeftButtonInMarqueeMode()
    {
        // A locked graph cannot marquee-select, so the plain left drag falls back to a pan.
        var graph = Canvas();
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(510, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 510, 400);
        Assert.Equal(10f, graph.Viewport.X, 3);
    }

    [Fact]
    public void InPanModeAPlainPressStillSelectsAnEdge()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        graph.SetDragThresholdForTests(4, 4);
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        var anchor = graph.GraphToScreen(
            graph.PathFor(graph.Edges["e"]!)!.LabelAnchor.X,
            graph.PathFor(graph.Edges["e"]!)!.LabelAnchor.Y
        );

        graph.OnMouseDownForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);
        graph.OnMouseUpForTests(MouseButton.Left, (int)anchor.X, (int)anchor.Y);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal(0f, graph.Viewport.X);
    }
}
