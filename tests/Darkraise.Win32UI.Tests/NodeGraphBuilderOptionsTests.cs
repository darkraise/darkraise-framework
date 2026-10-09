namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderOptionsTests
{
    public NodeGraphBuilderOptionsTests() => ThemeManager.Initialize();

    // The no-arguments path and a freshly-constructed GraphOptions() are equal by value, so
    // comparing a value between them proves nothing — there is nothing for it to discriminate. What
    // can actually go wrong here is a shared or static default: GraphOptions refuses to be bound to
    // two graphs at once, so a second builder taking the first one's instance would start throwing
    // rather than silently drifting.
    [Fact]
    public void EachBuilderWithNoOptionsGetsADistinctGraphOptionsInstance()
    {
        var first = View.NodeGraph().Build();
        var second = View.NodeGraph().Build();

        Assert.NotSame(first.Options, second.Options);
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
