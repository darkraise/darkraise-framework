namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBackgroundTests
{
    public NodeGraphBackgroundTests() => ThemeManager.Initialize();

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
    public void BackgroundDefaultsToNoneAndPaintsNothing()
    {
        var graph = Canvas();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
    }

    [Fact]
    public void DotsPaintOnAGridAcrossTheVisibleArea()
    {
        var graph = Canvas();
        graph.Background = GraphBackground.Dots;
        graph.BackgroundGap = 100f; // 800x600 canvas at zoom 1 => 9 x 7 = 63 dots
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(63, graph.BackgroundDrawCountForTests);
    }

    /// <summary>
    /// The bound is the whole point: at low zoom an unbounded loop draws tens of thousands of dots
    /// per frame. Below 4 logical units of on-screen gap the pattern is illegible anyway.
    /// </summary>
    [Fact]
    public void DotsStopPaintingOnceTheOnScreenGapIsIllegible()
    {
        var graph = Canvas();
        graph.Background = GraphBackground.Dots;
        graph.BackgroundGap = 10f;
        graph.SetZoomRange(0.05f, 4f);
        graph.SetViewport(new GraphViewport(0f, 0f, 0.3f)); // 10 * 0.3 = 3 < 4
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(0, graph.BackgroundDrawCountForTests);
    }

    [Fact]
    public void BackgroundGapDefaultsToTheSnapGrid()
    {
        var graph = Canvas();
        graph.SnapGrid = new Size(40, 40);
        graph.Background = GraphBackground.Dots;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        // 800/40 + 1 = 21 columns, 600/40 + 1 = 16 rows
        Assert.Equal(21 * 16, graph.BackgroundDrawCountForTests);
    }
}
