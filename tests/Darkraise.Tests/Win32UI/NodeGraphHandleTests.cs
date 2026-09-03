namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHandleTests
{
    public NodeGraphHandleTests() => ThemeManager.Initialize();

    private static NodeGraph OneNode()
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
        return graph;
    }

    [Fact]
    public void PressingTheRightHandleCentreFindsIt()
    {
        var graph = OneNode();

        // The right handle sits at graph (200, 125).
        var hit = graph.HandleAt(200f, 125f);

        Assert.NotNull(hit);
        Assert.Equal("a", hit!.Value.Node.Id);
        Assert.Equal(HandleSide.Right, hit.Value.Handle.Side);
    }

    [Fact]
    public void TheHitRadiusIsSixGraphUnits()
    {
        var graph = OneNode();

        Assert.NotNull(graph.HandleAt(205f, 125f));
        Assert.Null(graph.HandleAt(208f, 125f));
    }

    [Fact]
    public void HandlesAreFoundOnTheOverhangOutsideTheNode()
    {
        var graph = OneNode();

        // 3 units to the right of the node's own border, still within the handle.
        Assert.NotNull(graph.HandleAt(203f, 125f));
    }

    [Fact]
    public void HandleHitTestingFollowsTheViewport()
    {
        var graph = OneNode();
        graph.SetViewport(new GraphViewport(20f, 10f, 2f));

        // Graph (200, 125) maps to screen (420, 260).
        Assert.NotNull(graph.HandleAt(420f, 260f));
        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void TheHitRadiusStaysConstantInGraphUnitsWhenZoomed()
    {
        var graph = OneNode();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        // 5 graph units off the centre is 10 device pixels at 2x.
        Assert.NotNull(graph.HandleAt(410f, 250f));
    }

    /// <summary>
    /// Six graph units at half zoom is three device pixels, so ports faded as press targets exactly
    /// when the canvas was zoomed out enough to need them; the radius floors at six device pixels,
    /// the same shape the waypoint grips already use.
    /// </summary>
    [Fact]
    public void ZoomedOutAPortIsStillFoundWithinSixDevicePixels()
    {
        var graph = OneNode();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.5f));

        // The card is 100x50, so the short-axis cap is 17.5 graph units and the floor's 12 wins.
        // The right handle (200,125) sits at screen (100, 62.5); five device pixels away is ten
        // graph units, seven is fourteen. Without the floor the radius would be six and both miss.
        Assert.NotNull(graph.HandleAt(105f, 62.5f));
        Assert.Null(graph.HandleAt(107f, 62.5f));
    }

    /// <summary>
    /// The floor is capped against the node's short axis, because it is otherwise unbounded: at a
    /// tenth zoom it reaches sixty graph units, and two of those discs cover better than a third of
    /// a 100x50 card. Since HandleAt is consulted before the node drag, that turned pressing the
    /// middle of a zoomed-out card into a connection drag from a port too small to be painted.
    /// </summary>
    [Fact]
    public void APortDiscNeverSwallowsTheBodyItSitsOn()
    {
        var graph = OneNode();
        graph.Options.Viewport.MinZoom = 0.1f;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.1f));

        // A quarter of the 50-unit short axis is 12.5, so the cap beats the floor's sixty.
        Assert.Equal(12.5f, graph.HandleHitRadiusFor(graph.Nodes[0]), 3);

        // The card centre (150,125) is fifty graph units from either handle: still the body.
        Assert.Null(graph.HandleAt(15f, 12.5f));

        // Close in, the port is still there to be found.
        Assert.NotNull(graph.HandleAt(19f, 12.5f));
    }

    /// <summary>
    /// The shape the script canvas actually draws: a square card with ports on all four sides, at
    /// the default minimum zoom. Four opposing discs are what makes an unbounded floor untenable,
    /// so the guarantee is geometric — the card keeps a free central disc of the cap's own radius,
    /// which is the part a press must still reach to start a drag.
    /// </summary>
    [Fact]
    public void AFourPortSquareCardKeepsACentralDiscToDragBy()
    {
        var graph = OneNode();
        var node = graph.Nodes[0];
        node.Width = 72f;
        node.Height = 72f;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.25f));

        float hit = graph.HandleHitRadiusFor(node);
        Assert.Equal(18f, hit, 3);

        // Every side's midpoint is half the side away from the centre, so the free radius is
        // 36 - 18 = 18: the same as the cap, and never negative however far the camera pulls back.
        float half = MathF.Min(node.EffectiveWidth, node.EffectiveHeight) / 2f;
        Assert.True(half - hit >= hit - 0.001f, $"centre disc {half - hit} should be at least {hit}");
    }

    /// <summary>
    /// A Fixed attachment naming a handle the node does not carry used to return a null endpoint,
    /// which dropped the edge out of PathFor: unpainted, and unreachable because ReconnectHit needs
    /// a path to grab. Perimeter nodes commonly declare no handles, so the end falls back to the
    /// outline instead — visibly wrong beats invisibly gone.
    /// </summary>
    [Fact]
    public void AFixedEndOnANodeWithNoHandleFallsBackToThePerimeter()
    {
        var graph = OneNode();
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

        // Neither node declares a handle, and the edge pins an end that therefore cannot resolve.
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            SourceAttachment = EdgeAttachmentOverride.Fixed,
        };
        graph.Edges.Add(edge);

        Assert.NotNull(graph.EndpointFor(edge, atEnd: false));
        Assert.NotNull(graph.PathFor(edge));
    }

    /// <summary>The cap tracks the short axis, so a tall thin card yields on its width.</summary>
    [Fact]
    public void TheCapFollowsWhicheverAxisIsShorter()
    {
        var graph = OneNode();
        var node = graph.Nodes[0];
        node.Width = 20f;
        node.Height = 400f;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.1f));

        Assert.Equal(5f, graph.HandleHitRadiusFor(node), 3);
    }

    [Fact]
    public void PointsFarFromAnyHandleFindNothing()
    {
        var graph = OneNode();

        Assert.Null(graph.HandleAt(150f, 125f));
    }

    [Fact]
    public void NonConnectableHandlesAreNotFound()
    {
        var graph = OneNode();
        foreach (var handle in graph.Nodes["a"]!.Handles)
            handle.Connectable = false;

        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void NonConnectableNodesExposeNoHandles()
    {
        var graph = OneNode();
        graph.Nodes["a"]!.Connectable = false;

        Assert.Null(graph.HandleAt(200f, 125f));
    }

    [Fact]
    public void HostPaintsOneCirclePerHandle()
    {
        var graph = OneNode();
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.True(graph.HostFor(graph.Nodes["a"]!)!.HandlePaintCountForTests >= 2);
    }

    /// <summary>
    /// Painting has to agree with HandleAt and FindSnapTarget about what exists: a circle those two
    /// refuse to return is a target the user can see and never grab.
    /// </summary>
    [Fact]
    public void NonConnectableHandlesAreNotPainted()
    {
        var graph = OneNode();
        foreach (var handle in graph.Nodes["a"]!.Handles)
            handle.Connectable = false;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(graph.Nodes["a"]!)!.HandlePaintCountForTests);
    }

    [Fact]
    public void NonConnectableNodesPaintNoHandles()
    {
        var graph = OneNode();
        graph.Nodes["a"]!.Connectable = false;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.HostFor(graph.Nodes["a"]!)!.HandlePaintCountForTests);
    }

    /// <summary>
    /// The connectable flags decide whether the host paints a handle at all, so a silent change
    /// leaves a handle on screen that nothing can grab — the state painting them is meant to rule
    /// out. The existing paint tests render explicitly after mutating and so never needed the
    /// notification the live canvas depends on.
    /// </summary>
    [Fact]
    public void MakingANodeUnconnectable_NotifiesTheGraph()
    {
        var graph = OneNode();
        int before = graph.RestyleCountForTests;

        graph.Nodes["a"]!.Connectable = false;

        Assert.Equal(before + 1, graph.RestyleCountForTests);
    }

    [Fact]
    public void MakingAHandleUnconnectable_NotifiesTheGraph()
    {
        var graph = OneNode();
        int before = graph.RestyleCountForTests;

        graph.Nodes["a"]!.Handles[0].Connectable = false;

        Assert.Equal(before + 1, graph.RestyleCountForTests);
    }

    [Fact]
    public void MakingANodeResizable_NotifiesTheGraph()
    {
        var graph = OneNode();
        int before = graph.RestyleCountForTests;

        graph.Nodes["a"]!.Resizable = true;

        Assert.Equal(before + 1, graph.RestyleCountForTests);
    }

    /// <summary>A handle taken out of its node must stop reporting through it.</summary>
    [Fact]
    public void ARemovedHandle_NoLongerNotifiesItsFormerNode()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        var handle = node.Handles[0];
        node.Handles.RemoveAt(0);
        int before = graph.RestyleCountForTests;

        handle.Connectable = false;

        Assert.Equal(before, graph.RestyleCountForTests);
    }

    /// <summary>
    /// Handle ids are what an edge's SourceHandleId and TargetHandleId resolve against, so a
    /// duplicate silently bound every edge naming it to whichever copy came first. The node and
    /// edge collections have always guarded their ids; this one did not.
    /// </summary>
    [Fact]
    public void AddingASecondHandleWithAnExistingId_Throws()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        string existing = node.Handles[0].Id;

        Assert.Throws<ArgumentException>(() => node.Handles.Add(new GraphHandle { Id = existing }));
    }

    [Fact]
    public void ReplacingAHandleWithItsOwnIdIsAllowed()
    {
        var graph = OneNode();
        var node = graph.Nodes["a"]!;
        string existing = node.Handles[0].Id;

        node.Handles[0] = new GraphHandle { Id = existing };

        Assert.Equal(existing, node.Handles[0].Id);
    }
}
