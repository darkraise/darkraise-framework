namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMarqueeTests
{
    public NodeGraphMarqueeTests() => ThemeManager.Initialize();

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
                X = 500f,
                Y = 400f,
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

    private static void DragMarquee(NodeGraph graph, int x1, int y1, int x2, int y2)
    {
        graph.BeginMarqueeForTests(x1, y1);
        graph.OnMouseMove(x2, y2);
        graph.OnMouseUp(MouseButton.Left, x2, y2);
    }

    [Fact]
    public void MarqueeSelectsEveryIntersectingNode()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 350, 100);

        Assert.Equal(2, graph.SelectedNodes.Count);
        Assert.Contains(graph.SelectedNodes, n => n.Id == "a");
        Assert.Contains(graph.SelectedNodes, n => n.Id == "b");
    }

    [Fact]
    public void PartialOverlapCounts_ContainmentIsNotRequired()
    {
        var graph = ThreeNodes();

        // Clips only the right sliver of node a.
        DragMarquee(graph, 90, 20, 150, 40);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("a", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void MarqueeDrawnRightToLeft_StillSelects()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 350, 100, 0, 0);

        Assert.Equal(2, graph.SelectedNodes.Count);
    }

    [Fact]
    public void EdgesAreSelectedWhenBothEndpointsAre()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 350, 100);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);
    }

    [Fact]
    public void EdgesAreNotSelectedWhenOnlyOneEndpointIs()
    {
        var graph = ThreeNodes();

        DragMarquee(graph, 0, 0, 150, 100);

        Assert.Single(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    [Fact]
    public void MarqueeRespectsTheViewportTransform()
    {
        var graph = ThreeNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 0.5f));

        // At half zoom, node b (graph X 200..300) sits at screen X 100..150. A screen drag to
        // x=110 only reaches it once correctly scaled to graph space (-> graph x=220, past b's
        // left edge at 200); read as raw graph units instead, it would stop at x=110 and miss b
        // entirely, leaving only node a selected. The two interpretations disagree, unlike a
        // drag that stays within node a's bounds under both readings.
        DragMarquee(graph, 0, 0, 110, 20);

        Assert.Equal(2, graph.SelectedNodes.Count);
        Assert.Contains(graph.SelectedNodes, n => n.Id == "a");
        Assert.Contains(graph.SelectedNodes, n => n.Id == "b");
    }

    [Fact]
    public void RepeatedEmptyMarquee_DoesNotRefireSelectionChanged()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        int fireCount = 0;
        graph.SelectionChanged += (_, _) => fireCount++;

        DragMarquee(graph, 700, 500, 780, 560); // clears the pre-existing selection: a real change
        DragMarquee(graph, 700, 500, 780, 560); // already empty: no membership change this time

        Assert.Empty(graph.SelectedNodes);
        Assert.Equal(1, fireCount);
    }

    [Fact]
    public void MarqueeEnds_OnMouseUp()
    {
        var graph = ThreeNodes();

        graph.BeginMarqueeForTests(0, 0);
        Assert.True(graph.IsMarqueeActiveForTests);

        graph.OnMouseUp(MouseButton.Left, 100, 100);

        Assert.False(graph.IsMarqueeActiveForTests);
    }

    [Fact]
    public void EmptyMarquee_ClearsTheSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        DragMarquee(graph, 700, 500, 780, 560);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void MarqueeRect_IsNormalisedRegardlessOfDragDirection()
    {
        var graph = ThreeNodes();

        graph.BeginMarqueeForTests(300, 200);
        graph.OnMouseMove(100, 50);

        var rect = graph.MarqueeRectForTests;
        Assert.Equal(100f, rect.X, 3);
        Assert.Equal(50f, rect.Y, 3);
        Assert.Equal(200f, rect.W, 3);
        Assert.Equal(150f, rect.H, 3);
    }

    [Fact]
    public void MiddlePressDuringMarquee_DoesNotHijackTheGesture()
    {
        var graph = ThreeNodes();
        var viewportBefore = graph.Viewport;

        graph.BeginMarqueeForTests(0, 0);
        graph.OnMouseDownForTests(MouseButton.Middle, 400, 400);

        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        Assert.True(graph.IsMarqueeActiveForTests);
        Assert.Equal(viewportBefore, graph.Viewport);
    }

    [Fact]
    public void WheelZoomMidMarquee_KeepsTheAnchorOnItsGraphPoint()
    {
        var graph = ThreeNodes();
        graph.BeginMarqueeForTests(100, 100);
        graph.OnMouseMove(200, 200);
        var anchorBefore = graph.ScreenToGraph(100f, 100f);

        graph.OnMouseWheelForTests(delta: 120, x: 200, y: 200);

        var rect = graph.MarqueeRectForTests;
        var expected = graph.GraphToScreen(anchorBefore.X, anchorBefore.Y);
        Assert.Equal(expected.X, rect.X, 0);
        Assert.Equal(expected.Y, rect.Y, 0);
    }

    [Fact]
    public void MarqueeOverlay_PaintsUnderACanvasClip()
    {
        var graph = ThreeNodes();
        graph.BeginMarqueeForTests(700, 500);
        graph.OnMouseMove(900, 700); // sweeps past the 800 x 600 canvas edge

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var fill = ctx.Rects.Single(r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.SelectionFill);
        var clip = ctx.Clips.Last(c => c.Sequence < fill.Sequence);
        Assert.DoesNotContain(ctx.ResetClipSequences, s => s > clip.Sequence && s < fill.Sequence);
        Assert.Equal(800f, clip.W, 3);
        Assert.Equal(600f, clip.H, 3);
    }

    [Fact]
    public void ReleasingADifferentButton_DoesNotCommitTheMarquee()
    {
        var graph = ThreeNodes();

        graph.BeginMarqueeForTests(0, 0);
        graph.OnMouseMove(350, 100);
        graph.OnMouseUp(MouseButton.Right, 350, 100);

        Assert.True(graph.IsMarqueeActiveForTests);
        Assert.Empty(graph.SelectedNodes);

        graph.OnMouseUp(MouseButton.Left, 350, 100);

        Assert.False(graph.IsMarqueeActiveForTests);
        Assert.Equal(2, graph.SelectedNodes.Count);
    }

    private static NodeGraph Fixture()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 300f,
                Width = 80f,
                Height = 40f,
            }
        );
        return graph;
    }

    [Fact]
    public void ShiftMarqueeAddsToTheSelection()
    {
        var graph = Fixture();
        var a = graph.Nodes["a"]!;
        graph.SelectNode(a);

        var b = graph.Nodes["b"]!;
        var tl = graph.GraphToScreen(b.X - 10f, b.Y - 10f);
        var br = graph.GraphToScreen(b.X + 10f, b.Y + 10f);
        graph.OnMouseDownForTests(MouseButton.Left, (int)tl.X, (int)tl.Y, shift: true);
        graph.OnMouseMoveForTests((int)br.X, (int)br.Y);
        graph.OnMouseUpForTests(MouseButton.Left, (int)br.X, (int)br.Y);

        Assert.Contains(a, graph.SelectedNodes);
        Assert.Contains(b, graph.SelectedNodes);
    }

    [Fact]
    public void CtrlMarqueeTogglesMembership()
    {
        var graph = Fixture();
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        graph.SelectNode(a);
        graph.SelectNode(b, additive: true);

        var tl = graph.GraphToScreen(b.X - 10f, b.Y - 10f);
        var br = graph.GraphToScreen(b.X + 10f, b.Y + 10f);
        graph.OnMouseDownForTests(MouseButton.Left, (int)tl.X, (int)tl.Y, control: true);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests((int)br.X, (int)br.Y);
        graph.OnMouseUpForTests(MouseButton.Left, (int)br.X, (int)br.Y);

        Assert.Contains(a, graph.SelectedNodes);
        Assert.DoesNotContain(b, graph.SelectedNodes);
    }

    [Fact]
    public void AClickOnBlankCanvasClearsTheSelection()
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590);
        graph.OnMouseUpForTests(MouseButton.Left, 791, 590);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void AShiftClickOnBlankCanvasKeepsTheSelection()
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590, shift: true);
        graph.OnMouseUpForTests(MouseButton.Left, 790, 590);
        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void TheMarqueePaintsOnlyOnceItHasMoved()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590);
        Assert.False(graph.IsMarqueeActiveForTests);
        graph.OnMouseMoveForTests(700, 500);
        Assert.True(graph.IsMarqueeActiveForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 700, 500);
        Assert.False(graph.IsMarqueeActiveForTests);
    }

    /// <summary>
    /// Spec 3 section 10: every (mode, button, modifier) cell, each run once moved and once as a
    /// click, with node a pre-selected. Rows: mode, button, modifier, expected gesture, selected
    /// count after a sweep over empty canvas, selected count after a click. The sweep from
    /// (790,590) to (700,590) intersects no node, so a plain marquee replaces the selection with
    /// nothing, an additive or toggle marquee leaves it alone, and a pan never touches it.
    /// </summary>
    public static IEnumerable<object[]> MatrixCells()
    {
        var rows = new (
            CanvasDragMode Mode,
            MouseButton Button,
            string Modifier,
            string Gesture,
            int AfterSweep,
            int AfterClick
        )[]
        {
            (CanvasDragMode.Marquee, MouseButton.Left, "", "Marquee", 0, 0),
            (CanvasDragMode.Marquee, MouseButton.Left, "shift", "Marquee", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Left, "control", "Marquee", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Left, "space", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Middle, "", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Middle, "shift", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Middle, "control", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Middle, "space", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Right, "", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Right, "shift", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Right, "control", "Panning", 1, 1),
            (CanvasDragMode.Marquee, MouseButton.Right, "space", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Left, "", "Panning", 1, 0),
            (CanvasDragMode.Pan, MouseButton.Left, "shift", "Marquee", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Left, "control", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Left, "space", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Middle, "", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Middle, "shift", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Middle, "control", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Middle, "space", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Right, "", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Right, "shift", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Right, "control", "Panning", 1, 1),
            (CanvasDragMode.Pan, MouseButton.Right, "space", "Panning", 1, 1),
        };
        foreach (var row in rows)
        {
            yield return [row.Mode, row.Button, row.Modifier, true, row.Gesture, row.AfterSweep];
            yield return [row.Mode, row.Button, row.Modifier, false, row.Gesture, row.AfterClick];
        }
    }

    [Theory]
    [MemberData(nameof(MatrixCells))]
    public void InteractionMatrix(
        CanvasDragMode mode,
        MouseButton button,
        string modifier,
        bool moved,
        string expectedGesture,
        int expectedSelected
    )
    {
        var graph = Fixture();
        graph.Options.Interaction.CanvasDragMode = mode;
        graph.SelectNode(graph.Nodes["a"]!);
        int raised = 0;
        graph.ContextRequested += (_, _) => raised++;

        graph.OnMouseDownForTests(
            button,
            790,
            590,
            shift: modifier == "shift",
            control: modifier == "control",
            space: modifier == "space"
        );
        Assert.Equal(expectedGesture, graph.CurrentModeForTests.ToString());

        int end = moved ? 700 : 790;
        graph.OnMouseMoveForTests(end, 590);
        graph.OnMouseUpForTests(button, end, 590);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(button == MouseButton.Right && !moved ? 1 : 0, raised);
        Assert.Equal(expectedSelected, graph.SelectedNodes.Count);
        Assert.Equal(expectedGesture == "Panning" && moved ? -90f : 0f, graph.Viewport.X, 3);
    }

    /// <summary>A locked graph pans on every left press: Shift has nothing to add to, and a click must not clear.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData("", false)]
    [InlineData("shift", true)]
    [InlineData("control", false)]
    public void ALockedGraphAlwaysPansAndKeepsItsSelection(string modifier, bool moved)
    {
        var graph = Fixture();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.Options.Interaction.Interactive = false;

        graph.OnMouseDownForTests(MouseButton.Left, 790, 590, shift: modifier == "shift", control: modifier == "control");
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        int end = moved ? 700 : 790;
        graph.OnMouseMoveForTests(end, 590);
        graph.OnMouseUpForTests(MouseButton.Left, end, 590);

        Assert.Single(graph.SelectedNodes);
    }

    [Fact]
    public void ThePendingMarqueePaintsNothingUntilItMoves()
    {
        var graph = Fixture();
        graph.OnMouseDownForTests(MouseButton.Left, 790, 590);
        var pending = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, pending, 800, 600);
        Assert.DoesNotContain(pending.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.SelectionFill);

        graph.OnMouseMoveForTests(700, 500);
        var active = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, active, 800, 600);
        Assert.Contains(active.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.SelectionFill);
        graph.OnMouseUpForTests(MouseButton.Left, 700, 500);
    }
}
