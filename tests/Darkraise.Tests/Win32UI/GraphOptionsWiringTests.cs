namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class GraphOptionsWiringTests
{
    public GraphOptionsWiringTests() => ThemeManager.Initialize();

    private static NodeGraph Canvas(int w = 800, int h = 600)
    {
        var graph = new NodeGraph { Width = w, Height = h, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, w, h));
        return graph;
    }

    [Fact]
    public void OptionsIsNeverNull()
    {
        Assert.NotNull(Canvas().Options);
    }

    [Fact]
    public void AssigningOptionsRebindsNotifications()
    {
        var graph = Canvas();
        var replacement = new GraphOptions();

        graph.Options = replacement;
        replacement.Nodes.HandleVisibility = GraphHandleVisibility.Always;

        Assert.Same(replacement, graph.Options);
        Assert.Equal(GraphHandleVisibility.Always, graph.Options.Nodes.HandleVisibility);

        // Storage alone would pass the assertions above even with the subscription dropped, so
        // prove the rebind through a side effect only the control can perform: locking disarms
        // a pending draw.
        graph.BeginDrawAnnotation();
        Assert.True(graph.IsDrawAnnotationArmed);

        replacement.Interaction.Interactive = false;

        Assert.False(graph.IsDrawAnnotationArmed);
    }

    [Fact]
    public void AssigningNullOptionsThrows()
    {
        Assert.Throws<ArgumentNullException>(() => Canvas().Options = null!);
    }

    [Fact]
    public void AssigningOptionsWithTheMinimapOnBuildsThePanel()
    {
        var graph = Canvas();

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true } };

        Assert.NotNull(graph.MinimapForTests);
    }

    [Fact]
    public void AssigningOptionsWithTheMinimapOffTearsThePanelDown()
    {
        var graph = Canvas();
        graph.Options.Chrome.ShowMinimap = true;
        Assert.NotNull(graph.MinimapForTests);

        graph.Options = new GraphOptions();

        Assert.Null(graph.MinimapForTests);
    }

    [Fact]
    public void AssigningTwiceDoesNotBuildADuplicatePanel()
    {
        var graph = Canvas();

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true, ShowZoomControls = true } };
        var minimap = graph.MinimapForTests;
        var zoom = graph.ZoomControlsForTests;

        graph.Options = new GraphOptions { Chrome = { ShowMinimap = true, ShowZoomControls = true } };

        Assert.Same(minimap, graph.MinimapForTests);
        Assert.Same(zoom, graph.ZoomControlsForTests);
    }
}
