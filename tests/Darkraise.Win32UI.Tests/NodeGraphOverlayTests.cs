namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphOverlayTests
{
    public NodeGraphOverlayTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph
        {
            Width = w,
            Height = h,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void TheOverlayStaysLastInChildrenAsNodesAreAdded()
    {
        var graph = Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 50f,
                Height = 20f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Width = 50f,
                Height = 20f,
            }
        );

        Assert.Same(graph.OverlayForTests, graph.Children[^1]);
    }

    [Fact]
    public void TheOverlayPaintsOnTop()
    {
        var graph = Canvas();

        Assert.True(graph.OverlayForTests.PaintOnTop);
    }

    [Fact]
    public void TheOverlayFillsTheCanvasAndDoesNotScaleWithZoom()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(120f, 80f, 2.5f));

        var overlay = graph.OverlayForTests;
        Assert.Equal(0, overlay.X);
        Assert.Equal(0, overlay.Y);
        Assert.Equal(graph.Width, overlay.Width);
        Assert.Equal(graph.Height, overlay.Height);
    }

    /// <summary>
    /// The overlay covers the whole canvas and is picked first (last in Children), so without
    /// <c>IsHitTestVisible = false</c> on the empty layer it would claim every blank-canvas click
    /// itself — and since it is not <see cref="Control.Focusable"/>, that click would never move
    /// keyboard focus onto the graph the way a real click on blank canvas must (mirrors
    /// NodeGraphFocusRoutingTests.PressingBlankCanvas_FocusesTheGraph, but pins it to the overlay's
    /// pass-through specifically rather than relying on that suite catching a regression here).
    /// </summary>
    [Fact]
    public void PressingBlankOverlayAreaReachesTheGraph()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        window.Add(graph);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        router.HandleMouseDown(MouseButton.Left, 400, 300); // blank canvas, over the empty overlay

        Assert.Same(graph, router.FocusedControl);
    }

    /// <summary>
    /// Pins the collective invariant that the overlay stays re-raised above node hosts added after
    /// it, so an overlay child wins the pick. PaintOnTop fixes painting only; HitTestEngine walks
    /// Children in reverse insertion order, so without re-raising, a node added after the overlay
    /// would be picked in front of chrome that visibly sits on top of it.
    ///
    /// This does NOT pin any single call site: both OnNodeAdded and SyncOverlayBounds call
    /// BringToFront(Overlay), and removing either one alone leaves the other to re-raise the
    /// overlay, so this test still passes. It only fails when overlay re-raising is absent
    /// altogether (verified by removing both call sites together).
    /// </summary>
    [Fact]
    public void ChromeOverANodeIsPickedBeforeTheNode()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        window.Add(graph);
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));

        // Node first would be the easy case; add it AFTER the overlay exists, which is the real one.
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 0f,
                Y = 0f,
                Width = 200f,
                Height = 200f,
            }
        );

        var probe = new Panel
        {
            X = 20,
            Y = 20,
            Width = 60,
            Height = 30,
            IsVisualNode = true,
        };
        graph.OverlayForTests.Add(probe);

        var hit = HitTestEngine.HitTest(graph, 40, 30);

        Assert.Same(probe, hit);
    }

    /// <summary>
    /// Object-anchored chrome tracks its node through pan and zoom but never scales: the node's
    /// on-screen box doubles at 2x, the toolbar's does not.
    /// </summary>
    [Fact]
    public void ObjectAnchoredChromeTracksTheNodeWithoutScaling()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 100f,
            Y = 100f,
            Width = 80f,
            Height = 40f,
        };
        graph.Nodes.Add(node);
        var chrome = new Panel
        {
            Width = 60,
            Height = 20,
            IsVisualNode = true,
        };
        graph.OverlayForTests.Add(chrome);

        graph.AnchorToNode(chrome, node, gap: 8);
        // Node spans screen x 100..180, centre 140; top edge y = 100. Chrome is 60 wide, 20 tall.
        Assert.Equal(110, chrome.X);
        Assert.Equal(72, chrome.Y);

        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        graph.AnchorToNode(chrome, node, gap: 8);
        // Node now spans 200..360, centre 280; top edge 200. Chrome size is unchanged.
        Assert.Equal(250, chrome.X);
        Assert.Equal(172, chrome.Y);
        Assert.Equal(60, chrome.Width);
        Assert.Equal(20, chrome.Height);
    }

    /// <summary>
    /// Point-anchored chrome tracks an arbitrary graph-space point (e.g. an edge label anchor)
    /// through pan and zoom, using the same screen = graph * Zoom + viewport formula as
    /// <see cref="NodeGraph.GraphToScreen"/>.
    /// </summary>
    [Fact]
    public void AnchorToPointTracksAGraphSpacePointThroughViewportChange()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(10f, 20f, 3f));
        var point = new GraphPoint(50f, 40f);
        var chrome = new Panel
        {
            Width = 40,
            Height = 20,
            IsVisualNode = true,
        };
        graph.OverlayForTests.Add(chrome);

        graph.AnchorToPoint(chrome, point, gap: 6);

        // screen = graph * Zoom + viewport: X = 50*3+10 = 160, Y = 40*3+20 = 140.
        // Centred X = 160 - chrome.Width/2 = 160 - 20 = 140 (exact, no rounding involved).
        // Y sits gap above the point: 140 - chrome.Height - gap = 140 - 20 - 6 = 114.
        Assert.Equal(140, chrome.X);
        Assert.Equal(114, chrome.Y);
    }

    /// <summary>
    /// Pins the fix for a previously inconsistent rounding rule: centring must happen in float and
    /// round once at the final pixel, the same shape <see cref="NodeGraph.AnchorToNode"/> uses. An
    /// odd chrome width is the case that exposes it — halving it in integer arithmetic always
    /// truncates toward the point instead of rounding to the nearest pixel.
    /// </summary>
    [Fact]
    public void AnchorToPointRoundsToNearestPixelOnOddWidth()
    {
        var graph = Canvas();
        graph.SetViewport(new GraphViewport(0f, 0f, 1f));
        var point = new GraphPoint(77.6f, 50f);
        var chrome = new Panel
        {
            Width = 61,
            Height = 20,
            IsVisualNode = true,
        };
        graph.OverlayForTests.Add(chrome);

        graph.AnchorToPoint(chrome, point, gap: 8);

        // screen = graph * Zoom + viewport: X = 77.6*1+0 = 77.6, Y = 50*1+0 = 50.
        // Centred X in float: 77.6 - 61/2f = 77.6 - 30.5 = 47.1, rounds once to 47.
        // (The old round-then-subtract shape would have rounded 77.6 to 78 first, then
        // truncated 61/2 to 30, giving 48 — one pixel further from the point than correct.)
        // Y: round(50) - chrome.Height - gap = 50 - 20 - 8 = 22.
        Assert.Equal(47, chrome.X);
        Assert.Equal(22, chrome.Y);
    }
}
