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
    /// Six graph units at a tenth zoom is well under a pixel, so ports vanished as press targets
    /// exactly when the canvas was zoomed out enough to need them; the radius floors at six device
    /// pixels, the same shape the waypoint grips already use.
    /// </summary>
    [Fact]
    public void ZoomedFarOutAPortIsStillFoundWithinSixDevicePixels()
    {
        var graph = OneNode();
        graph.Options.Viewport.MinZoom = 0.1f;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.1f));

        // The right handle (200,125) sits at screen (20, 12.5); five device pixels is fifty graph
        // units, seven is seventy.
        Assert.NotNull(graph.HandleAt(25f, 12.5f));
        Assert.Null(graph.HandleAt(27f, 12.5f));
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
