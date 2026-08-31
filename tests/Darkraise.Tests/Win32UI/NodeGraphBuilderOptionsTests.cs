namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderOptionsTests
{
    public NodeGraphBuilderOptionsTests() => ThemeManager.Initialize();

    [Fact]
    public void ABuilderWithNoOptionsKeepsTheGraphsOwnDefaults()
    {
        var graph = View.NodeGraph().Build();

        Assert.Equal(new GraphOptions().Interaction.ConnectMode, graph.Options.Interaction.ConnectMode);
    }

    [Fact]
    public void ABuilderGivenAPresetCarriesItOntoTheGraph()
    {
        var graph = View.NodeGraph(GraphOptions.DrawIo()).Build();

        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
        Assert.Equal(GraphEdgeRouting.Step, graph.Options.Edges.Routing);
    }

    /// <summary>
    /// The reason the preset is a constructor argument rather than a fluent step: taken up front, a
    /// later fluent call refines it instead of being thrown away by it.
    /// </summary>
    [Fact]
    public void AFluentCallAfterThePresetOverridesThePresetRatherThanTheOtherWayRound()
    {
        var graph = View.NodeGraph(GraphOptions.DrawIo()).ConnectionLine(GraphEdgeRouting.Straight).Build();

        Assert.Equal(GraphEdgeRouting.Straight, graph.Options.Edges.Routing);
        Assert.Equal(GraphConnectMode.PerimeterHover, graph.Options.Interaction.ConnectMode);
    }

    [Fact]
    public void TwoBuildersCannotShareOneOptionsInstance()
    {
        var shared = GraphOptions.Uml();
        View.NodeGraph(shared).Build();

        Assert.Throws<InvalidOperationException>(() => View.NodeGraph(shared).Build());
    }
}
