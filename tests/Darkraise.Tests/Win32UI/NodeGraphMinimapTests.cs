namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMinimapTests
{
    public NodeGraphMinimapTests() => ThemeManager.Initialize();

    // Copied from NodeGraphSelectionTests.cs — the assertions below depend on these exact coordinates.
    private static NodeGraph ThreeNodes()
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
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 200f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 400f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void MinimapPaintsOneRectanglePerVisibleNodePlusTheViewport()
    {
        var graph = ThreeNodes();
        graph.Nodes["c"]!.Visible = false;
        graph.ShowMinimap = true;
        graph.PerformLayout();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(2, graph.MinimapForTests!.NodeRectCountForTests);
        Assert.Equal(1, graph.MinimapForTests.ViewportRectCountForTests);
    }

    [Fact]
    public void MinimapDoesNotPaintEdges()
    {
        var graph = ThreeNodes(); // has edge "e"
        graph.ShowMinimap = true;
        graph.PerformLayout();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.MinimapForTests!.EdgeDrawCountForTests);
    }

    [Fact]
    public void MinimapRoundTripsAPointThroughItsScale()
    {
        var graph = ThreeNodes();
        graph.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;

        var mapped = minimap.GraphToMinimap(new GraphPoint(200f, 25f));
        var back = minimap.MinimapToGraph(mapped.X, mapped.Y);

        Assert.Equal(200f, back.X, 1);
        Assert.Equal(25f, back.Y, 1);
    }

    /// <summary>
    /// Pins the fix for the brief's O(n²) defect: OnPaintContent recomputed the scale once at the
    /// top AND again inside GraphToMinimap for every node, so a repaint of N nodes redid the O(N)
    /// bounds scan N times over. There is no production counter to observe call counts directly, and
    /// adding one purely for this test would be a production change made only to satisfy a test, so
    /// this instead pins the strongest behavioural contract observable from outside: every node
    /// painted in the SAME frame is placed under one consistent scale/offset pair, matched against
    /// the graph's own current fit via <see cref="GraphMinimap.GraphToMinimap"/>. This does not by
    /// itself distinguish "recomputed once" from "recomputed three times with an identical result" —
    /// with static node positions those are the same pure-function output — which is exactly why the
    /// defect was a performance regression rather than a correctness one and could slip through
    /// review unnoticed; the fix is verified structurally by inspecting OnPaintContent's source
    /// (a single RecomputeScale call before the loop) rather than by this test alone.
    /// </summary>
    [Fact]
    public void MinimapPaintsEveryNodeUnderOneConsistentScale()
    {
        var graph = ThreeNodes();
        graph.ShowMinimap = true;
        graph.PerformLayout();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var minimap = graph.MinimapForTests!;
        // Filter to the unselected-node fill color specifically: OnPaintContent's own FillRectangle
        // calls for the 3 nodes share the recorded "FillRectangle" op with the minimap's OWN
        // box-model background fill (painted before OnPaintContent runs), so filtering on Op alone
        // would over-count.
        var nodeColor = ThemeManager.Current.Border;
        var nodeRects = ctx.Rects.Where(r => r.Op == "FillRectangle" && r.Color == nodeColor).OrderBy(r => r.Sequence).ToList();
        Assert.Equal(3, nodeRects.Count);

        // Nodes "a", "b", "c" sit 200 graph units apart along X. Recorded pixel spacing between
        // consecutive rects must match the SAME scale GraphToMinimap derives from the graph's
        // current fit — if the per-node loop used a drifted or differently-derived scale for any
        // one node, the spacings below would stop lining up.
        float recordedSpacingAB = nodeRects[1].X - nodeRects[0].X;
        float recordedSpacingBC = nodeRects[2].X - nodeRects[1].X;

        var a = minimap.GraphToMinimap(new GraphPoint(graph.Nodes["a"]!.X, 0f));
        var b = minimap.GraphToMinimap(new GraphPoint(graph.Nodes["b"]!.X, 0f));
        var c = minimap.GraphToMinimap(new GraphPoint(graph.Nodes["c"]!.X, 0f));

        Assert.Equal(b.X - a.X, recordedSpacingAB, 2);
        Assert.Equal(c.X - b.X, recordedSpacingBC, 2);
    }
}
