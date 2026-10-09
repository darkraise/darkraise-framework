namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Positioning the hosts must not be able to re-enter itself.
/// <para/>
/// A host's <c>SyncBounds</c> writes <c>Visible</c> and tells its content whether the card still
/// clears the detail floor. Both reach <see cref="Control.Visible"/>, whose setter calls
/// <c>RequestHostLayout</c>; that walks to the nearest non-visual ancestor — the graph — and calls
/// <see cref="NodeGraph.PerformLayout"/> synchronously. Unguarded, that restarts the host loop from
/// the top, the next host to flip restarts it again, and the nesting is one level per flipping
/// node. A 241-node script crossing the floor on a single zoom step recursed 241 deep and overflowed
/// the stack, which is what these tests exist to keep from coming back.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphHostBoundsReentryTests
{
    public NodeGraphHostBoundsReentryTests() => ThemeManager.Initialize();

    private const int Nodes = 24;

    private const float CardHeight = 39f;

    /// <summary>Content that reacts to the detail floor the way a real card does: by flipping a
    /// child's visibility, which is what asks the graph to lay out again.</summary>
    private sealed class FlippingContent : ContainerControl, IGraphNodeDetail
    {
        private readonly Control _glyph = new Panel();

        internal FlippingContent() => Add(_glyph);

        internal bool DetailVisible { get; private set; } = true;

        public void SetDetailVisible(bool visible)
        {
            DetailVisible = visible;

            // The setter, not the field: routing through the property is the whole point, because
            // that is what calls back into the graph.
            _glyph.Visible = visible;
        }
    }

    private static (NodeGraph Graph, List<FlippingContent> Content) Graph(float zoom = 1f)
    {
        var content = new List<FlippingContent>(Nodes);
        var graph = new NodeGraph { Width = 800, Height = 600 };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.RegisterNodeType(
            "card",
            _ =>
            {
                var made = new FlippingContent();
                content.Add(made);
                return made;
            }
        );
        graph.Viewport = new GraphViewport(0f, 0f, zoom);
        for (int i = 0; i < Nodes; i++)
        {
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"n{i}",
                    Type = "card",
                    Label = "readable",
                    X = 40f + (i * 10f),
                    Y = 40f,
                    Width = 146f,
                    Height = CardHeight,
                }
            );
        }

        return (graph, content);
    }

    /// <summary>
    /// The regression itself. Every node crosses the floor on one zoom step; unguarded this ran one
    /// nested pass per node, so the pass count tracked the node count instead of staying flat.
    /// </summary>
    [Fact]
    public void AFloorCrossingOnEveryNodeCostsAFixedNumberOfPasses()
    {
        var (graph, _) = Graph();
        graph.ResetHostBoundsSyncPassCountForTests();

        graph.Viewport = new GraphViewport(0f, 0f, 0.25f);

        Assert.InRange(graph.HostBoundsSyncPassCountForTests, 1, 3);
    }

    /// <summary>Coalescing must not cost correctness: every node still ends up told where it stands.</summary>
    [Fact]
    public void EveryNodeStillLearnsItLostItsDetail()
    {
        var (graph, content) = Graph();

        graph.Viewport = new GraphViewport(0f, 0f, 0.25f);

        Assert.Equal(Nodes, content.Count);
        Assert.All(content, value => Assert.False(value.DetailVisible));
    }

    /// <summary>And the way back, since the guard runs on the return trip too.</summary>
    [Fact]
    public void EveryNodeLearnsItGotItsDetailBack()
    {
        var (graph, content) = Graph(zoom: 0.25f);

        graph.Viewport = new GraphViewport(0f, 0f, 1f);

        Assert.All(content, value => Assert.True(value.DetailVisible));
    }

    /// <summary>A pan crosses nothing, so it settles in the single pass it asked for.</summary>
    [Fact]
    public void APanThatCrossesNothingTakesOnePass()
    {
        var (graph, _) = Graph();
        graph.ResetHostBoundsSyncPassCountForTests();

        graph.Viewport = new GraphViewport(30f, 30f, 1f);

        Assert.Equal(1, graph.HostBoundsSyncPassCountForTests);
    }
}
