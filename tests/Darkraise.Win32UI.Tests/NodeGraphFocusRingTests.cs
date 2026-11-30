namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The canvas implements the design-system §6 Focus-visible state: keyboard focus shows the two-part ring, drawn inside
/// the canvas's own edge because the pane it fills clips anything outside it; a click into the canvas shows none.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphFocusRingTests
{
    public NodeGraphFocusRingTests() => ThemeManager.Initialize();

    private const int W = 800;
    private const int H = 600;

    private static (NodeGraph Graph, InputRouter Router) Arrange()
    {
        var window = new Window { Width = W, Height = H };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var graph = new NodeGraph
        {
            Width = W,
            Height = H,
            IsVisualNode = true,
        };
        window.Add(graph);
        graph.ArrangeOverride(new Rectangle(0, 0, W, H));
        return (graph, router);
    }

    [Fact]
    public void KeyboardFocus_RingsTheCanvas_InsideItsEdge()
    {
        var (graph, router) = Arrange();

        router.SetFocus(graph, focusVisible: true);

        var ring = graph.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(ThemeManager.Current.BorderFocus, ring.Value.InnerColor);
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.PaintFocusRing(ctx, W, H, graph.CurrentBoxStyle);
        Assert.Equal(2, ctx.Rects.Count);
        // The backend rasterises a stroke inside its rectangle, so a rectangle within the bounds paints within them.
        Assert.All(
            ctx.Rects,
            rect => Assert.True(rect.X >= 0 && rect.Y >= 0 && rect.X + rect.W <= W && rect.Y + rect.H <= H, $"{rect}")
        );
    }

    [Fact]
    public void AClickIntoTheCanvas_ShowsNoRing()
    {
        var (graph, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 400, 300);
        router.HandleMouseUp(MouseButton.Left, 400, 300);

        Assert.Same(graph, router.FocusedControl);
        Assert.Null(graph.CurrentBoxStyle.FocusRing);
    }

    [Fact]
    public void LosingFocus_DropsTheRing()
    {
        var (graph, router) = Arrange();
        router.SetFocus(graph, focusVisible: true);

        router.SetFocus(null);

        Assert.Null(graph.CurrentBoxStyle.FocusRing);
    }
}
