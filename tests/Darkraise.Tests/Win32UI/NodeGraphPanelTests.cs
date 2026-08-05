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
}
