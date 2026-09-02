namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeRenderingTests
{
    public NodeGraphEdgeRenderingTests() => ThemeManager.Initialize();

    private static NodeGraph TwoConnectedNodes()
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
                X = 300f,
                Y = 200f,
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
            }
        );
        return graph;
    }

    [Fact]
    public void RightHandle_AnchorsAtTheRightEdgeMidHeight()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        var handle = node.Handles.First(h => h.Side == HandleSide.Right);

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(100f, p.X, 3);
        Assert.Equal(25f, p.Y, 3);
    }

    [Fact]
    public void LeftHandle_AnchorsAtTheLeftEdgeMidHeight()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["b"]!;
        var handle = node.Handles.First(h => h.Side == HandleSide.Left);

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(300f, p.X, 3);
        Assert.Equal(225f, p.Y, 3);
    }

    [Fact]
    public void AlignmentAndOffset_ShiftTheAnchor()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        var handle = new GraphHandle
        {
            Side = HandleSide.Top,
            Alignment = 0.25f,
            Offset = new GraphPoint(3f, -2f),
        };

        var p = graph.HandlePosition(node, handle);

        Assert.Equal(0f + 100f * 0.25f + 3f, p.X, 3);
        Assert.Equal(0f - 2f, p.Y, 3);
    }

    [Fact]
    public void PathFor_ConnectsTheResolvedHandles()
    {
        var graph = TwoConnectedNodes();

        var path = graph.PathFor(graph.Edges["e"]!);

        Assert.NotNull(path);
        Assert.Equal(new GraphPoint(100f, 25f), path!.Segments[0].To);
        Assert.Equal(new GraphPoint(300f, 225f), path.Segments[^1].To);
    }

    [Fact]
    public void PathFor_IsCachedAcrossRepeatedCalls()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;

        graph.PathFor(edge);
        int after = graph.EdgeGeometryRebuildCountForTests;
        graph.PathFor(edge);

        Assert.Equal(after, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void PanningAndZooming_DoNotRebuildEdgeGeometry()
    {
        var graph = TwoConnectedNodes();
        graph.PathFor(graph.Edges["e"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        graph.SetViewport(new GraphViewport(50f, 60f, 2.5f));
        graph.PathFor(graph.Edges["e"]!);

        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void MovingANode_RebuildsOnlyItsIncidentEdges()
    {
        var graph = TwoConnectedNodes();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 600f,
                Y = 400f,
                Width = 50f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "d",
                X = 700f,
                Y = 500f,
                Width = 50f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "c",
                TargetId = "d",
            }
        );
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["a"]!.SetPosition(10f, 10f);
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);

        Assert.Equal(before + 1, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void DanglingEdge_IsSkippedRatherThanThrowing()
    {
        var graph = TwoConnectedNodes();
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "dangling",
                SourceId = "a",
                TargetId = "nope",
            }
        );

        Assert.Null(graph.PathFor(graph.Edges["dangling"]!));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
    }

    [Fact]
    public void Polyline_IsFlattenedAndStartsAndEndsAtTheHandles()
    {
        var graph = TwoConnectedNodes();

        var polyline = graph.PolylineFor(graph.Edges["e"]!);

        Assert.True(polyline.Count > 2);
        Assert.Equal(new GraphPoint(100f, 25f), polyline[0]);
        Assert.Equal(new GraphPoint(300f, 225f), polyline[^1]);
    }

    [Fact]
    public void CustomRouter_OverridesTheRoutingEnum()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Bezier;
        edge.CustomRouter = StraightEdgeRouter.Instance;

        var path = graph.PathFor(edge)!;

        Assert.Equal(2, path.Segments.Count);
        Assert.Equal(EdgeSegmentKind.LineTo, path.Segments[1].Kind);
    }

    [Fact]
    public void Rendering_DrawsTheEdgeLayer()
    {
        var graph = TwoConnectedNodes();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.True(graph.EdgePaintCountForTests > 0);
    }

    /// <summary>
    /// The edge layer has to land on its node hosts wherever the canvas sits in its window. A
    /// viewport transform composed about the WINDOW origin instead of the canvas origin displaces
    /// the edges by <c>origin * (Zoom - 1)</c> — identically zero at the (0, 0) every other render
    /// test mounts at, and zero again at zoom 1, so only an offset canvas at a zoom other than 1
    /// discriminates. The pre-translate reproduces exactly what an ancestor chain contributes to
    /// the matrix before OnPaintContent runs. A straight router is used so the stroke's recorded
    /// bounds are precisely its two endpoints, with no curve bulge to account for.
    /// </summary>
    [Fact]
    public void EdgeLayer_LandsOnItsHandles_WhenTheCanvasIsNotAtTheWindowOrigin()
    {
        const float originX = 200f;
        const float originY = 100f;

        var graph = new NodeGraph
        {
            Width = 400,
            Height = 300,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 10f,
                Y = 10f,
                Width = 20f,
                Height = 10f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 60f,
                Y = 40f,
                Width = 20f,
                Height = 10f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                CustomRouter = StraightEdgeRouter.Instance,
            }
        );
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        var ctx = new RecordingDrawingContext();
        ctx.Translate(originX, originY);
        VisualTreeRenderer.Render(graph, ctx, 400, 300);

        var source = graph.GraphToScreen(30f, 15f);
        var target = graph.GraphToScreen(60f, 45f);
        var stroke = Assert.Single(ctx.Rects, r => r.Op == "StrokePath");

        Assert.Equal(originX + source.X, stroke.X, 2);
        Assert.Equal(originY + source.Y, stroke.Y, 2);
        Assert.Equal(target.X - source.X, stroke.W, 2);
        Assert.Equal(target.Y - source.Y, stroke.H, 2);
    }

    /// <summary>
    /// Discriminates the OnEdgeChanged eviction from a test that would pass even if it were
    /// broken: the cache is populated with the OLD shape BEFORE the routing changes, so a stale
    /// serve would fail this on geometry, not just on the rebuild counter.
    /// </summary>
    [Fact]
    public void ChangingRouting_AfterCaching_ReturnsFreshPath()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        var straightPath = graph.PathFor(edge)!;
        Assert.Equal(EdgeSegmentKind.LineTo, straightPath.Segments[1].Kind);

        edge.Routing = GraphEdgeRouting.Bezier;
        var bezierPath = graph.PathFor(edge)!;

        Assert.Equal(EdgeSegmentKind.CubicTo, bezierPath.Segments[1].Kind);
    }

    [Fact]
    public void HidingANode_HidesItsHostImmediately()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        Assert.True(graph.HostFor(node)!.Visible);

        node.Visible = false;

        Assert.False(graph.HostFor(node)!.Visible);
    }

    [Fact]
    public void EdgesWithAHiddenEndpoint_AreNotPainted()
    {
        var graph = TwoConnectedNodes();
        graph.Nodes["b"]!.Visible = false;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.EdgePaintCountForTests);
    }

    [Fact]
    public void SettingNodeWidth_ResyncsTheHostBounds()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;

        node.Width = 200f;

        Assert.Equal(200, graph.HostFor(node)!.Width);
    }

    [Fact]
    public void SettingNodeWidth_InvalidatesOnlyIncidentEdges()
    {
        var graph = TwoConnectedNodes();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 600f,
                Y = 400f,
                Width = 50f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "d",
                X = 700f,
                Y = 500f,
                Width = 50f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "c",
                TargetId = "d",
            }
        );
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        graph.Nodes["a"]!.Width = 150f;
        graph.PathFor(graph.Edges["e"]!);
        graph.PathFor(graph.Edges["e2"]!);

        Assert.Equal(before + 1, graph.EdgeGeometryRebuildCountForTests);
    }

    [Fact]
    public void SettingNodeWidthToSameValue_IsANoOp()
    {
        var graph = TwoConnectedNodes();
        var node = graph.Nodes["a"]!;
        graph.PathFor(graph.Edges["e"]!);
        int before = graph.EdgeGeometryRebuildCountForTests;

        node.Width = 100f; // TwoConnectedNodes already constructs node "a" with Width = 100f.

        graph.PathFor(graph.Edges["e"]!);
        Assert.Equal(before, graph.EdgeGeometryRebuildCountForTests);
    }

    /// <summary>
    /// An edge with no explicit SourceHandleId leaves from the node's FIRST source handle, so
    /// inserting one ahead of it moves where the edge starts. Geometry cached against the old
    /// handle must not survive the insert.
    /// </summary>
    [Fact]
    public void AddingAHandle_EvictsTheCachedEdgeGeometry()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        var before = graph.PathFor(edge)!.Segments[0].To;

        graph.Nodes["a"]!.Handles.Insert(
            0,
            new GraphHandle
            {
                Id = "bottom-out",
                Kind = HandleKind.Source,
                Side = HandleSide.Bottom,
            }
        );

        Assert.NotEqual(before, graph.PathFor(edge)!.Segments[0].To);
    }

    /// <summary>
    /// Hit-testing follows the painted fillet instead of chording it. For this graph the first
    /// fillet runs from (195, 25) to (200, 30) around the corner at (200, 25); a chord would leave
    /// every polyline point on that straight line, where the real 5-unit arc bulges off it by its
    /// sagitta, 5 * (1 - 1/sqrt(2)) = 1.46. Counting points would not discriminate — a chorded arc
    /// already contributes one.
    /// </summary>
    [Fact]
    public void SmoothStepPolyline_FollowsTheFilletRatherThanChordingIt()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.SmoothStep;
        var chordStart = new GraphPoint(195f, 25f);
        var chordEnd = new GraphPoint(200f, 30f);

        float bulge = graph
            .PolylineFor(edge)
            .Where(p => p.X is >= 195f and <= 200f && p.Y is >= 25f and <= 30f)
            .Max(p => DistanceToLine(p, chordStart, chordEnd));

        Assert.InRange(bulge, 1.3f, 1.5f);
    }

    private static float DistanceToLine(GraphPoint p, GraphPoint a, GraphPoint b)
    {
        float dx = b.X - a.X;
        float dy = b.Y - a.Y;
        return MathF.Abs(dx * (a.Y - p.Y) - dy * (a.X - p.X)) / MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// One stroked geometry per edge, not a run of separate lines — that is what gives the curves
    /// their real shape and the corners a proper join at any zoom.
    /// </summary>
    [Fact]
    public void Rendering_StrokesEachEdgeAsASingleGeometry()
    {
        var graph = TwoConnectedNodes();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Single(ctx.Rects, r => r.Op == "StrokePath" && r.Color == ThemeManager.Current.Border && r.Thickness == 2f);
    }

    /// <summary>
    /// When a middle run is exactly consumed by the two radii clamped to it, the second fillet's
    /// lead-in lands precisely on the first one's arc end. That left a zero-length segment with no
    /// direction to read, and the corner reconstruction gave up and chorded the fillet — painting a
    /// visible diagonal where an arc belonged, in exactly the regime the radius clamp exists for.
    /// The handles here are 4 graph units apart vertically, so the clamp gives r = 2 and the run is
    /// consumed exactly.
    /// </summary>
    [Fact]
    public void AFilletWhoseRunIsExactlyConsumedByItsRadii_StaysCurved()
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
                Y = 4f,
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
                Routing = GraphEdgeRouting.SmoothStep,
            }
        );

        var polyline = graph.PolylineFor(graph.Edges["e"]!);

        // The second fillet runs between these two points; a quarter arc of radius 2 bulges about
        // 0.58 units off the chord at its midpoint, a chord bulges by nothing at all.
        var arcStart = new GraphPoint(150f, 27f);
        var arcEnd = new GraphPoint(152f, 29f);
        float deviation = polyline
            .Where(p =>
                p.X >= arcStart.X - 0.01f && p.X <= arcEnd.X + 0.01f && p.Y >= arcStart.Y - 0.01f && p.Y <= arcEnd.Y + 0.01f
            )
            .Select(p => DistanceToLine(p, arcStart, arcEnd))
            .DefaultIfEmpty(0f)
            .Max();

        Assert.True(deviation > 0.2f, $"the fillet flattened to a chord (max deviation {deviation:0.###})");
    }

    /// <summary>
    /// A bridge is paint, and paint alone. Turning it off must remove the overlay strokes and leave
    /// the marks — and therefore what ValidateGeometry reports — exactly as they were, so a consumer
    /// that measures how many crossings are marked is unaffected by how they are drawn.
    /// </summary>
    [Fact]
    public void ShowBridgesOffDropsTheOverlayAndKeepsTheMarks()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new BridgeTestRouter(new GraphPoint(0f, 100f), new GraphPoint(400f, 100f));
        edge.BridgeMarks = [new GraphBridge(edge.Id, edge.Id, new GraphPoint(200f, 100f), 6f)];

        Assert.True(graph.Options.Edges.ShowBridges, "bridges are on by default");

        var on = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, on, 800, 600);

        graph.Options.Edges.ShowBridges = false;
        var off = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, off, 800, 600);

        int onStrokes = on.Rects.Count(r => r.Op == "StrokePath");
        int offStrokes = off.Rects.Count(r => r.Op == "StrokePath");
        Assert.True(onStrokes > offStrokes, $"the overlay still painted ({onStrokes} vs {offStrokes})");
        Assert.Single(edge.BridgeMarks);
    }

    private sealed class BridgeTestRouter(GraphPoint start, GraphPoint end) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, start));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, end));
            return path;
        }
    }
}
