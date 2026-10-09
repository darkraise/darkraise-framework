namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphNodeMetricsOptionsTests
{
    [Fact]
    public void TheDefaultsReproduceTodaysNodeSoNothingMovesUntilAConsumerAsks()
    {
        var options = new GraphOptions();

        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Equal(LabelPlacement.Inside, options.Nodes.LabelPlacement);
        Assert.False(options.Nodes.LabelInFootprint);
    }

    [Fact]
    public void EachNewPropertyRaisesItsOwnNameSoTheControlCanRouteTheSideEffect()
    {
        var options = new GraphOptions();
        List<string> raised = [];
        options.Nodes.Changed = raised.Add;

        options.Nodes.Chrome = NodeChrome.None;
        options.Nodes.LabelPlacement = LabelPlacement.Below;
        options.Nodes.LabelInFootprint = true;

        Assert.Equal(["Chrome", "LabelPlacement", "LabelInFootprint"], raised);
    }

    [Fact]
    public void AWriteOfTheSameValueIsSilent()
    {
        var options = new GraphOptions();
        options.Nodes.Chrome = NodeChrome.None;

        List<string> raised = [];
        options.Nodes.Changed = raised.Add;
        options.Nodes.Chrome = NodeChrome.None;

        Assert.Empty(raised);
    }

    [Fact]
    public void ZeroPaddingIsAValueButANegativeOrNonFiniteOneIsNot()
    {
        var node = new GraphNode { Id = "a" };

        node.Padding = 0f;
        Assert.Equal(0f, node.Padding);

        Assert.Throws<ArgumentOutOfRangeException>(() => node.Padding = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => node.Padding = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => node.Padding = float.PositiveInfinity);
    }

    [Fact]
    public void AMinimumThatCouldNotBoundAMeasurementIsRejected()
    {
        var node = new GraphNode { Id = "a" };

        Assert.Throws<ArgumentOutOfRangeException>(() => node.MinSize = new GraphSize(-1f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => node.MinSize = new GraphSize(0f, float.NaN));
    }
}
