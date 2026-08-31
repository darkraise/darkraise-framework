namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class GraphConnectModeOptionsTests
{
    [Fact]
    public void TheDefaultModeIsPortsSoNothingChangesUntilAConsumerAsks()
    {
        var options = new GraphOptions();

        Assert.Equal(GraphConnectMode.Ports, options.Interaction.ConnectMode);
        Assert.Equal(12f, options.Interaction.CenterGripRadius);
        Assert.Equal(8f, options.Interaction.PerimeterHoverBand);
    }

    [Fact]
    public void EachNewPropertyRaisesItsOwnNameSoTheControlCanRouteTheSideEffect()
    {
        var options = new GraphOptions();
        List<string> raised = [];
        options.Interaction.Changed = raised.Add;

        options.Interaction.ConnectMode = GraphConnectMode.Center;
        options.Interaction.CenterGripRadius = 20f;
        options.Interaction.PerimeterHoverBand = 5f;

        Assert.Equal(["ConnectMode", "CenterGripRadius", "PerimeterHoverBand"], raised);
    }

    [Fact]
    public void AWriteOfTheSameValueIsSilent()
    {
        var options = new GraphOptions();
        options.Interaction.ConnectMode = GraphConnectMode.Center;

        List<string> raised = [];
        options.Interaction.Changed = raised.Add;
        options.Interaction.ConnectMode = GraphConnectMode.Center;

        Assert.Empty(raised);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ARadiusThatCouldNotDrawADiscIsRejected(float value)
    {
        var options = new GraphOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Interaction.CenterGripRadius = value);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.Interaction.PerimeterHoverBand = value);
    }
}
