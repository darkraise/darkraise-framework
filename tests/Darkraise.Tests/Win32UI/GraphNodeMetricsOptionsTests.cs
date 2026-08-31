namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class GraphNodeMetricsOptionsTests
{
    [Fact]
    public void TheDefaultsReproduceTodaysNodeSoNothingMovesUntilAConsumerAsks()
    {
        var options = new GraphOptions();

        Assert.Equal(NodeChrome.Box, options.Nodes.Chrome);
        Assert.Null(options.Nodes.Padding);
        Assert.Equal(new GraphSize(0f, 0f), options.Nodes.MinSize);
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
        options.Nodes.Padding = 4f;
        options.Nodes.MinSize = new GraphSize(80f, 40f);
        options.Nodes.LabelPlacement = LabelPlacement.Below;
        options.Nodes.LabelInFootprint = true;

        Assert.Equal(["Chrome", "Padding", "MinSize", "LabelPlacement", "LabelInFootprint"], raised);
    }

    [Fact]
    public void AWriteOfTheSameValueIsSilent()
    {
        var options = new GraphOptions();
        options.Nodes.Chrome = NodeChrome.None;

        List<string> raised = [];
        options.Nodes.Changed = raised.Add;
        options.Nodes.Chrome = NodeChrome.None;
        options.Nodes.Padding = null;

        Assert.Empty(raised);
    }

    [Fact]
    public void ZeroPaddingIsAValueButANegativeOrNonFiniteOneIsNot()
    {
        var options = new GraphOptions();

        options.Nodes.Padding = 0f;
        Assert.Equal(0f, options.Nodes.Padding);

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = float.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.Padding = float.PositiveInfinity);
    }

    [Fact]
    public void AMinimumThatCouldNotBoundAMeasurementIsRejected()
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.MinSize = new GraphSize(-1f, 0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Nodes.MinSize = new GraphSize(0f, float.NaN));
    }
}
