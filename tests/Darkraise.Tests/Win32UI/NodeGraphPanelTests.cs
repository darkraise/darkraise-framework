namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphPanelTests
{
    public NodeGraphPanelTests() => ThemeManager.Initialize();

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

    [Theory]
    [InlineData(GraphPanelPosition.TopLeft, 10, 10)]
    [InlineData(GraphPanelPosition.TopRight, 690, 10)]
    [InlineData(GraphPanelPosition.BottomLeft, 10, 540)]
    [InlineData(GraphPanelPosition.BottomRight, 690, 540)]
    [InlineData(GraphPanelPosition.TopCenter, 350, 10)]
    [InlineData(GraphPanelPosition.BottomCenter, 350, 540)]
    public void PanelAnchorsToItsCorner(GraphPanelPosition position, int expectedX, int expectedY)
    {
        var graph = Canvas(); // 800 x 600
        var content = new Panel { Width = 100, Height = 50 };
        var panel = graph.AddPanel(position, content);
        panel.Inset = 10; // pin the inset so this test exercises the positioning math, not the themed default

        graph.PerformLayout();

        Assert.Equal(expectedX, panel.X);
        Assert.Equal(expectedY, panel.Y);
    }

    /// <summary>Chrome is anchored to the viewport, so panning and zooming must not move it.</summary>
    [Fact]
    public void PanelIgnoresPanAndZoom()
    {
        var graph = Canvas();
        var panel = graph.AddPanel(GraphPanelPosition.TopLeft, new Panel { Width = 100, Height = 50 });
        panel.Inset = 10;
        graph.PerformLayout();

        graph.SetViewport(new GraphViewport(250f, 175f, 3f));

        Assert.Equal(10, panel.X);
        Assert.Equal(10, panel.Y);
    }

    /// <summary>A null <see cref="GraphPanel.Inset"/> tracks the theme's medium spacing step.</summary>
    [Fact]
    public void PanelUsesThemedInsetByDefault()
    {
        var graph = Canvas();
        var panel = graph.AddPanel(GraphPanelPosition.TopLeft, new Panel { Width = 100, Height = 50 });

        graph.PerformLayout();

        var expectedInset = ThemeManager.Current.SpacingMd;
        Assert.Equal(expectedInset, panel.X);
        Assert.Equal(expectedInset, panel.Y);
    }

    /// <summary>
    /// The corner was read only while the chrome was being created, so writing it on a graph
    /// already showing that chrome did nothing until the feature was toggled off and on — while
    /// GraphPanel.Position, the same setting one level down, has always applied on the next layout.
    /// </summary>
    [Fact]
    public void MovingTheMinimapWhileItIsShowing_RepositionsItImmediately()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowMinimap = true;
        graph.PerformLayout();
        var panel = graph.OverlayForTests!.Children.OfType<GraphPanel>().Single();
        int before = panel.X;

        graph.Options.Chrome.MinimapPosition = GraphPanelPosition.TopLeft;

        Assert.NotEqual(before, panel.X);
        Assert.Equal(GraphPanelPosition.TopLeft, panel.Position);
    }

    private sealed class AdaptiveContent : Panel, IGraphPanelContent
    {
        public int OfferedWidth { get; private set; } = -1;
        public int OfferedHeight { get; private set; } = -1;

        public void SetAvailableSize(int width, int height)
        {
            OfferedWidth = width;
            OfferedHeight = height;
        }
    }

    /// <summary>A panel measures its content against an unbounded space, so content that wants more
    /// room than the canvas has would hang off the edge. Consumer content can ask what it may use.</summary>
    [Fact]
    public void PanelContent_IsToldTheRoomInsideTheInset()
    {
        var graph = Canvas(); // 800 x 600
        var content = new AdaptiveContent { Width = 100, Height = 50 };
        var panel = graph.AddPanel(GraphPanelPosition.TopLeft, content);
        panel.Inset = 10;

        graph.PerformLayout();

        Assert.Equal(780, content.OfferedWidth);
        Assert.Equal(580, content.OfferedHeight);
    }

    /// <summary>AddPanel handed back a panel with no way to retire it, so consumer chrome lived for
    /// the graph's lifetime.</summary>
    [Fact]
    public void RemovePanel_RetiresAConsumerPanel()
    {
        var graph = Canvas();
        var panel = graph.AddPanel(GraphPanelPosition.TopRight, new Button { Text = "Go" });
        graph.PerformLayout();

        graph.RemovePanel(panel);

        Assert.DoesNotContain(panel, graph.OverlayForTests!.Children);
    }
}
