namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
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
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var spy = new DetailSpy();
        graph.RegisterNodeType("card", _ => spy);
        graph.Viewport = new GraphViewport(0f, 0f, zoom);
        graph.Nodes.Add(new GraphNode
        {
            Id = "n",
            Type = "card",
            Label = "readable",
            X = 40f,
            Y = 40f,
            Width = 146f,
            Height = height,
        });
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
}
