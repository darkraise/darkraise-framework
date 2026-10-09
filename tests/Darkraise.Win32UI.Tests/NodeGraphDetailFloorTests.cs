namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A card drawn ten pixels tall renders its label and glyph as noise over the outline that still
/// carries meaning — a 241-node script sits near a quarter zoom at fit-to-view. The graph tells its
/// content when it has crossed that floor; what to drop is the content's own decision, because only
/// it knows which of what it paints is the silhouette.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphDetailFloorTests
{
    public NodeGraphDetailFloorTests() => ThemeManager.Initialize();

    private const float CardHeight = 39f;

    private sealed class DetailSpy : ContainerControl, IGraphNodeDetail
    {
        internal bool DetailVisible { get; private set; } = true;

        internal int Changes { get; private set; }

        public void SetDetailVisible(bool visible)
        {
            DetailVisible = visible;
            Changes++;
        }
    }

    private static (NodeGraph Graph, DetailSpy Spy) Graph(float height = CardHeight, float zoom = 1f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var spy = new DetailSpy();
        graph.RegisterNodeType("card", _ => spy);
        graph.Viewport = new GraphViewport(0f, 0f, zoom);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "n",
                Type = "card",
                Label = "readable",
                X = 40f,
                Y = 40f,
                Width = 146f,
                Height = height,
            }
        );
        return (graph, spy);
    }

    [Fact]
    public void ContentKeepsItsDetailWhileTheCardClearsTheFloor()
    {
        var (_, spy) = Graph();

        Assert.True(spy.DetailVisible);
    }

    [Fact]
    public void ContentLosesItsDetailOnceTheCardFallsUnderTheFloor()
    {
        var (graph, spy) = Graph();
        // A quarter zoom draws the 39-tall card at ten pixels, the height begin.svr fits to.
        graph.Viewport = new GraphViewport(0f, 0f, 0.25f);

        Assert.False(spy.DetailVisible);
    }

    /// <summary>A node added while the graph is already zoomed out never sees a change event.</summary>
    [Fact]
    public void ContentArrivingBelowTheFloorIsToldWhereItStands()
    {
        var (_, spy) = Graph(zoom: 0.25f);

        Assert.False(spy.DetailVisible);
    }

    [Fact]
    public void TheFloorIsMeasuredInDrawnPixelsSoATallerCardKeepsItsDetailLonger()
    {
        // 160 * 0.25 = 40 px clears the 20 px floor where 39 * 0.25 = 10 px does not.
        var (_, spy) = Graph(height: 160f, zoom: 0.25f);

        Assert.True(spy.DetailVisible);
    }

    [Fact]
    public void AZeroFloorKeepsEveryCardsDetailAtEveryZoom()
    {
        var (graph, spy) = Graph();
        graph.Options.Viewport.DetailFloor = 0f;
        graph.Viewport = new GraphViewport(0f, 0f, 0.25f);

        Assert.True(spy.DetailVisible);
    }

    /// <summary>A pan moves every host every frame; re-announcing would redraw the whole graph.</summary>
    [Fact]
    public void CrossingNothingAnnouncesNothing()
    {
        var (graph, spy) = Graph();
        int before = spy.Changes;

        graph.Viewport = new GraphViewport(30f, 30f, 1f);
        graph.Viewport = new GraphViewport(60f, 90f, 1f);

        Assert.Equal(before, spy.Changes);
    }

    [Fact]
    public void TheFloorRefusesANegativeOrNonFiniteHeight()
    {
        var (graph, _) = Graph();

        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Options.Viewport.DetailFloor = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => graph.Options.Viewport.DetailFloor = float.NaN);
    }

    /// <summary>
    /// The Graph helper's "card" type registers no default handles, so the port is added by hand
    /// before the node joins the graph. Ports mode with Always visibility: the one combination in
    /// which the aiming floor never hides a port, so only the detail floor can.
    /// </summary>
    private static (NodeGraph Graph, GraphNodeHost Host) GraphWithPort(float zoom, float detailFloor = 20f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.RegisterNodeType("card", _ => new DetailSpy());
        graph.Options.Nodes.HandleVisibility = GraphHandleVisibility.Always;
        graph.Options.Viewport.DetailFloor = detailFloor;
        graph.Viewport = new GraphViewport(0f, 0f, zoom);
        var node = new GraphNode
        {
            Id = "n",
            Type = "card",
            X = 40f,
            Y = 40f,
            Width = 146f,
            Height = CardHeight,
        };
        node.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
            }
        );
        graph.Nodes.Add(node);
        return (graph, graph.HostFor(node)!);
    }

    [Fact]
    public void AHostBelowTheFloorPaintsNoHandles()
    {
        var (graph, host) = GraphWithPort(zoom: 0.25f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.False(host.IsDetailVisible);
        Assert.Equal(0, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AHostAboveTheFloorPaintsItsHandles()
    {
        var (graph, host) = GraphWithPort(zoom: 1f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.True(host.IsDetailVisible);
        Assert.Equal(1, host.HandlePaintCountForTests);
    }

    [Fact]
    public void AZeroFloorKeepsTheHandlesAtEveryZoom()
    {
        var (graph, host) = GraphWithPort(zoom: 0.25f, detailFloor: 0f);

        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(1, host.HandlePaintCountForTests);
    }
}
