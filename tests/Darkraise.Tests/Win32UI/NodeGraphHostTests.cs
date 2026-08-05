namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphHostTests
{
    public NodeGraphHostTests() => ThemeManager.Initialize();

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
    public void HostBounds_TrackTheNodeScreenRectangle()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 20f,
            Y = 30f,
            Width = 120f,
            Height = 60f,
        };
        graph.Nodes.Add(node);

        var host = graph.HostFor(node);
        Assert.NotNull(host);
        Assert.Equal(20, host!.X);
        Assert.Equal(30, host.Y);
        Assert.Equal(120, host.Width);
        Assert.Equal(60, host.Height);
    }

    [Fact]
    public void HostBounds_ScaleAndTranslateWithTheViewport()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 20f,
            Y = 30f,
            Width = 120f,
            Height = 60f,
        };
        graph.Nodes.Add(node);

        graph.SetViewport(new GraphViewport(10f, -5f, 2f));

        var host = graph.HostFor(node)!;
        Assert.Equal(50, host.X); // 20 * 2 + 10
        Assert.Equal(55, host.Y); // 30 * 2 - 5
        Assert.Equal(240, host.Width);
        Assert.Equal(120, host.Height);
    }

    [Fact]
    public void HostBounds_RoundOnceSoFractionalPositionsDoNotDrift()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 10.4f,
            Y = 10.4f,
            Width = 100f,
            Height = 100f,
        };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 4f));

        // 10.4 * 4 = 41.6, which rounds to 42. Quantising the position first would give 40.
        Assert.Equal(42, graph.HostFor(node)!.X);
    }

    [Fact]
    public void Host_ExposesTheZoomAsItsChildRenderTransform()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));

        var xf = graph.HostFor(node)!.GetChildRenderTransform();

        Assert.NotNull(xf);
        Assert.Equal(2f, xf!.Value.ScaleX, 3);
        Assert.Equal(2f, xf.Value.ScaleY, 3);
        Assert.Equal(0f, xf.Value.OffsetX, 3);
        Assert.Equal(0f, xf.Value.OffsetY, 3);
    }

    [Fact]
    public void HostChildren_StayArrangedAtLogicalSizeUnderZoom()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            X = 0f,
            Y = 0f,
            Width = 100f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        var host = graph.HostFor(node)!;
        var content = new Panel { IsVisualNode = true };
        host.Add(content);

        graph.SetViewport(new GraphViewport(0f, 0f, 3f));
        host.PerformLayout();

        // The host is 300 x 150 on screen, but its content is still laid out at 100 x 50.
        Assert.Equal(300, host.Width);
        Assert.Equal(100, content.Width);
        Assert.Equal(50, content.Height);
    }

    [Fact]
    public void RemovingANode_DetachesItsHost()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            Width = 50f,
            Height = 50f,
        };
        graph.Nodes.Add(node);
        Assert.NotNull(graph.HostFor(node));

        graph.Nodes.Remove(node);

        Assert.Null(graph.HostFor(node));
        Assert.Same(graph.OverlayForTests, Assert.Single(graph.Children));
    }

    [Fact]
    public void HiddenNode_HasAnInvisibleHost()
    {
        var graph = Canvas();
        var node = new GraphNode
        {
            Id = "a",
            Width = 50f,
            Height = 50f,
            Visible = false,
        };
        graph.Nodes.Add(node);

        Assert.False(graph.HostFor(node)!.Visible);
    }
}
