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
    }

    [Fact]
    public void AssigningNullOptionsThrows()
    {
        Assert.Throws<ArgumentNullException>(() => Canvas().Options = null!);
    }
}
