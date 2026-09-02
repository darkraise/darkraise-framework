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
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(2, graph.MinimapForTests!.NodeRectCountForTests);
        Assert.Equal(1, graph.MinimapForTests.ViewportRectCountForTests);
    }

    /// <summary>
    /// Spec 2 §7.3: the minimap draws nodes and the viewport rectangle, never edges, which is what
    /// keeps a repaint down to a couple of hundred rectangles. This used to assert a counter that
    /// was the literal expression `=> 0`, so adding edge painting to the minimap would not have
    /// broken it. Asserting on what was actually recorded inside the minimap's own bounds can.
    /// </summary>
    [Fact]
    public void MinimapDoesNotPaintEdges()
    {
        var graph = ThreeNodes(); // has edge "e"
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        bool Inside(RecordingDrawingContext.RecordedRect r) =>
            r.X >= minimap.X
            && r.Y >= minimap.Y
            && r.X + r.W <= minimap.X + minimap.Width
            && r.Y + r.H <= minimap.Y + minimap.Height;

        // Without this the emptiness below would also hold if the region were simply wrong, which
        // is how the counter this replaced managed to be green for the wrong reason.
        Assert.Contains(ctx.Rects, r => Inside(r) && r.Op is "FillRectangle" or "FillRoundedRect");

        Assert.DoesNotContain(ctx.Rects, r => Inside(r) && r.Op is "StrokePath" or "DrawLine");
    }

    [Fact]
    public void MinimapRoundTripsAPointThroughItsScale()
    {
        var graph = ThreeNodes();
        graph.Options.Chrome.ShowMinimap = true;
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
        graph.Options.Chrome.ShowMinimap = true;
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

    [Fact]
    public void PressingInsideTheMinimapCentresTheViewportThere()
    {
        var graph = ThreeNodes();
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;
        var target = minimap.GraphToMinimap(new GraphPoint(250f, 25f));

        minimap.OnMouseDown(MouseButton.Left, (int)target.X, (int)target.Y);

        var centre = graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);
        Assert.Equal(250f, centre.X, 0);
        Assert.Equal(25f, centre.Y, 0);
    }

    [Fact]
    public void DraggingKeepsRecentring()
    {
        var graph = ThreeNodes();
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;
        var first = minimap.GraphToMinimap(new GraphPoint(0f, 0f));
        var second = minimap.GraphToMinimap(new GraphPoint(400f, 50f));

        minimap.OnMouseDown(MouseButton.Left, (int)first.X, (int)first.Y);
        minimap.OnMouseMove((int)second.X, (int)second.Y);

        var centre = graph.ScreenToGraph(graph.Width / 2f, graph.Height / 2f);

        // The contract is that the drag centres the viewport on whatever graph point the pixel it
        // actually received maps to — not on the point the press aimed at. OnMouseMove only ever
        // gets truncated integer pixels, so aiming at graph (400, 50) delivers a pixel that maps
        // back slightly short of it. That loss is inherent to truncating mouse coordinates, so the
        // expectation is derived from the delivered pixel rather than pinned to one fixture's
        // arithmetic, which would otherwise have to be recomputed whenever the fit changes.
        var expected = minimap.MinimapToGraph((int)second.X, (int)second.Y);
        Assert.Equal(expected.X, centre.X, 2);
        Assert.Equal(expected.Y, centre.Y, 2);
        Assert.NotEqual(400f, centre.X, 2);
    }

    [Fact]
    public void ReleasingEndsTheDrag()
    {
        var graph = ThreeNodes();
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;

        minimap.OnMouseDown(MouseButton.Left, 10, 10);
        minimap.OnMouseUp(MouseButton.Left, 10, 10);
        var before = graph.Viewport;
        minimap.OnMouseMove(150, 100);

        Assert.Equal(before, graph.Viewport);
    }

    [Fact]
    public void PressingInsideTheMinimapDoesNotChangeTheZoom()
    {
        var graph = ThreeNodes();
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var minimap = graph.MinimapForTests!;
        float zoomBefore = graph.Viewport.Zoom;
        var target = minimap.GraphToMinimap(new GraphPoint(250f, 25f));

        minimap.OnMouseDown(MouseButton.Left, (int)target.X, (int)target.Y);

        Assert.Equal(zoomBefore, graph.Viewport.Zoom, 5);
    }
}
