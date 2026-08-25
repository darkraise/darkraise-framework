namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationDrawTests
{
    public NodeGraphAnnotationDrawTests() => ThemeManager.Initialize();

    private static NodeGraph Fixture()
    {
        var graph = NodeGraphDragModeTests.Canvas();
        graph.AlignmentGuides = false;
        return graph;
    }

    [Fact]
    public void ArmingThenDraggingReportsTheSweptRectangle()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;

        graph.BeginDrawAnnotation();
        Assert.True(graph.IsDrawAnnotationArmed);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.DrawingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(300, 250); // sweep up-left: normalised
        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(300f, 250f, 200f, 150f), drawn.Bounds);
        Assert.False(graph.IsDrawAnnotationArmed);
        Assert.Empty(graph.Annotations);
    }

    [Fact]
    public void AClickReportsTheDefaultSizeAtThePressPoint()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        graph.SetViewport(new GraphViewport(100f, 0f, 2f));

        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 501, 400);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(200f, 200f, NodeGraph.DefaultAnnotationWidth, NodeGraph.DefaultAnnotationHeight), drawn.Bounds);
    }

    [Fact]
    public void TheModeIsOneShot()
    {
        var graph = Fixture();
        int drawn = 0;
        graph.AnnotationDrawn += (_, _) => drawn++;
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        Assert.Equal(1, drawn);
    }

    [Fact]
    public void EscapeCancelsAnArmedModeAndAMidDraw()
    {
        var graph = Fixture();
        int drawn = 0;
        graph.AnnotationDrawn += (_, _) => drawn++;

        graph.BeginDrawAnnotation();
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.False(graph.IsDrawAnnotationArmed);

        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(300, 250);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.False(graph.IsDrawAnnotationArmed);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 250);
        Assert.Equal(0, drawn);
    }

    [Fact]
    public void APressOnANodeAlsoDraws()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        var host = graph.HostFor(graph.Nodes["a"]!)!;

        graph.BeginDrawAnnotation();
        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMoveForTests(300, 300);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 300);

        Assert.NotNull(drawn);
        Assert.Equal(new GraphBounds(110f, 110f, 190f, 190f), drawn.Bounds);
        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void ALockedGraphDisarmsInsteadOfDrawing()
    {
        var graph = Fixture();
        graph.Interactive = false;
        graph.BeginDrawAnnotation();
        Assert.False(graph.IsDrawAnnotationArmed);
    }

    [Fact]
    public void TheRightButtonDoesNotDraw()
    {
        var graph = Fixture();
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Right, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.Panning, graph.CurrentModeForTests);
        Assert.True(graph.IsDrawAnnotationArmed);
        graph.OnMouseUpForTests(MouseButton.Right, 520, 400);
    }

    [Fact]
    public void ThePendingRectanglePaintsWhileDrawing()
    {
        var graph = Fixture();
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(300, 250);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.X == 300f && r.Y == 250f && r.W == 200f && r.H == 150f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.X == 300f && r.W == 200f);
    }

    [Fact]
    public void AutoPanExtendsTheSweep()
    {
        var graph = Fixture();
        GraphAnnotationDrawnEventArgs? drawn = null;
        graph.AnnotationDrawn += (_, e) => drawn = e;
        graph.BeginDrawAnnotation();
        graph.OnMouseDownForTests(MouseButton.Left, 500, 400);
        graph.OnMouseMoveForTests(800, 400);
        graph.OnFrameTickForTests(100f);
        graph.OnMouseUpForTests(MouseButton.Left, 800, 400);

        Assert.NotNull(drawn);
        Assert.Equal(500f, drawn.Bounds.X, 1);
        Assert.Equal(graph.ScreenToGraph(800f, 400f).X - 500f, drawn.Bounds.Width, 1);
    }
}
