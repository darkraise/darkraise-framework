namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphGuideTests
{
    public NodeGraphGuideTests() => ThemeManager.Initialize();

    /// <summary>Anchor node a at (100,100) 80x40; the dragged node b starts at (300,300) 80x40.</summary>
    internal static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.SetDragThresholdForTests(4, 4);
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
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

    private static void Drag(NodeGraph graph, GraphNode node, int toX, int toY)
    {
        graph.BeginNodeDragForTests(node, (int)node.X + 10, (int)node.Y + 10);
        graph.OnMouseMoveForTests(toX + 10, toY + 10);
    }

    [Fact]
    public void GuidesAreOnByDefault()
    {
        Assert.True(TwoNodes().Options.Interaction.AlignmentGuides);
    }

    [Fact]
    public void DraggingSnapsTheLeftEdgeToAnotherNodesLeft()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300); // b left 104 vs a left 100
        Assert.Equal(100f, b.X, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 100f);
    }

    [Fact]
    public void TheNearestCandidateLineWins()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 146, 300); // left 146 is 6 from a's centre 140; centre 186 is 6 from a's right 180: exact tie, both give X = 140
        Assert.Equal(140f, b.X, 3);
    }

    [Fact]
    public void DraggingSnapsACentreToAnotherNodesEdge()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 143, 300); // left 143 vs a's centre 140 and centre 183 vs a's right 180 both measure 3; the candidate line found first (140) is recorded
        Assert.Equal(140f, b.X, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 140f);
    }

    [Fact]
    public void DraggingSnapsTheRightEdgeToAnotherNodesRight()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300); // b right edge 184 vs a right edge 180 -> snaps, left = 100
        Assert.Equal(100f, b.X, 3);
    }

    [Fact]
    public void DraggingSnapsTopAndBottom()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;

        Drag(graph, b, 300, 103); // top 103 vs a top 100
        Assert.Equal(100f, b.Y, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => !g.Vertical && g.Position == 100f);
        graph.OnMouseUpForTests(MouseButton.Left, 310, 113);

        Drag(graph, b, 300, 150); // top 150, middle 170, bottom 190 vs a 100/120/140: nearest is 10 away -> no snap
        Assert.Equal(150f, b.Y, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 310, 160);

        Drag(graph, b, 300, 96); // bottom 136 vs a bottom 140 -> snaps, top = 100
        Assert.Equal(100f, b.Y, 3);
    }

    [Fact]
    public void OutsideTheToleranceNothingSnaps()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 107, 300); // 7 > 6
        Assert.Equal(107f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void ToleranceIsInScreenPixels()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 620, 620);
        graph.OnMouseMoveForTests(224, 620); // b left lands at 102 graph = 4 screen px from a's left: inside the 6 px tolerance
        Assert.Equal(100f, b.X, 3);

        graph.OnMouseMoveForTests(230, 620); // 105 graph = 10 screen px away: outside
        Assert.Equal(105f, b.X, 3);
    }

    [Fact]
    public void GuidesBeatTheGrid()
    {
        var graph = TwoNodes();
        graph.Options.Viewport.SnapToGrid = true;
        graph.Options.Viewport.SnapGrid = new Size(15, 15);
        graph.Nodes["a"]!.SetPosition(103f, 100f);
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 108, 300); // grid would give 105; a's left 103 is within tolerance -> 103
        Assert.Equal(103f, b.X, 3);
    }

    [Fact]
    public void DisabledGuidesNeverSnap()
    {
        var graph = TwoNodes();
        graph.Options.Interaction.AlignmentGuides = false;
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300);
        Assert.Equal(104f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void DraggedNodesAreNotTheirOwnCandidates()
    {
        var graph = TwoNodes();
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        graph.SelectNode(a);
        graph.SelectNode(b, additive: true);
        Drag(graph, b, 304, 300); // a moves too; must not snap b to a
        Assert.Equal(304f, b.X, 3);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void GuidesClearWhenTheDragEnds()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 300);
        Assert.NotEmpty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 114, 310);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void OffscreenNodesAreNotCandidates()
    {
        var graph = TwoNodes();
        graph.Nodes["a"]!.SetPosition(-2000f, 100f);
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 300, 103);
        Assert.Equal(103f, b.Y, 3);
    }

    private static NodeGraph ResizeFixture()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        b.Resizable = true;
        graph.SelectNode(b);
        return graph;
    }

    private static void PressGrip(NodeGraph graph, GraphNode node, GraphResizeHandle handle)
    {
        var grip = NodeGraph.ResizeHandlePosition(node, handle);
        var screen = graph.GraphToScreen(grip.X, grip.Y);
        graph.OnMouseDownForTests(MouseButton.Left, (int)MathF.Round(screen.X), (int)MathF.Round(screen.Y));
    }

    [Fact]
    public void ResizingSnapsTheMovingEdgeToACandidateEdge()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;

        // Drag b's top-left grip so its left edge lands at 104: snaps to a's left at 100.
        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(104, 300);

        Assert.Equal(100f, b.X, 3);
        Assert.Equal(280f, b.Width!.Value, 3);
        Assert.Contains(graph.ActiveGuidesForTests, g => g.Vertical && g.Position == 100f);
    }

    [Fact]
    public void ResizingDoesNotSnapTheAnchoredEdge()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;
        graph.Nodes["a"]!.SetPosition(376f, 100f); // a's left 376 is within 6 of b's right 380

        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(250, 300);

        Assert.Equal(380f, b.X + b.Width!.Value, 3); // right edge untouched
    }

    [Fact]
    public void GuidesClearWhenTheResizeEnds()
    {
        var graph = ResizeFixture();
        var b = graph.Nodes["b"]!;
        PressGrip(graph, b, GraphResizeHandle.TopLeft);
        graph.OnMouseMoveForTests(104, 300);
        Assert.NotEmpty(graph.ActiveGuidesForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 104, 300);
        Assert.Empty(graph.ActiveGuidesForTests);
    }

    [Fact]
    public void ActiveGuidesPaintAsFullHeightLines()
    {
        var graph = TwoNodes();
        var b = graph.Nodes["b"]!;
        Drag(graph, b, 104, 103);
        Assert.Equal(2, graph.ActiveGuidesForTests.Count);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var lines = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Contains(lines, l => l.X == 100f && l.W == 0f && l.H == 600f);
        Assert.Contains(lines, l => l.Y == 100f && l.H == 0f && l.W == 800f);
    }

    [Fact]
    public void GuidesPaintInScreenSpaceAtAnyZoom()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(20f, 0f, 2f));
        var b = graph.Nodes["b"]!;
        graph.BeginNodeDragForTests(b, 620, 620);
        graph.OnMouseMoveForTests(226, 620); // b left -> 103 graph = 6 screen px from a's left -> snaps to 100 graph = 220 screen
        Assert.Equal(100f, b.X, 3);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.X == 220f && r.H == 600f);
    }
}
