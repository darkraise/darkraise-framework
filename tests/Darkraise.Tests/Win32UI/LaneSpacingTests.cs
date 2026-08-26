namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class LaneSpacingTests
{
    private static LaneSpacing.Lane Free(float lo = 0f, float hi = 100f, float? preferred = null) => new(null, preferred, lo, hi);

    private static LaneSpacing.Lane Fixed(float at) => new(at, null, at, at);

    [Fact]
    public void Spread_MatchesTheStepChannelFormula()
    {
        Assert.Equal(25f, LaneSpacing.Spread(0f, 100f, 0, 3));
        Assert.Equal(50f, LaneSpacing.Spread(0f, 100f, 1, 3));
        Assert.Equal(75f, LaneSpacing.Spread(0f, 100f, 2, 3));
        Assert.Equal(50f, LaneSpacing.Spread(0f, 100f, 0, 1));
    }

    [Fact]
    public void FreeLanesAreSpreadEvenlyInInputOrder()
    {
        var positions = LaneSpacing.Assign([Free(), Free(), Free()], 0f, 100f, 6f);
        Assert.Equal(new[] { 25f, 50f, 75f }, positions);
    }

    [Fact]
    public void ALoneFreeLaneKeepsItsPreferredCoordinateWhenUsable()
    {
        Assert.Equal(new[] { 37f }, LaneSpacing.Assign([Free(preferred: 37f)], 0f, 100f, 6f));
        Assert.Equal(new[] { 50f }, LaneSpacing.Assign([Free(lo: 40f, hi: 60f, preferred: 37f)], 0f, 100f, 6f));
    }

    [Fact]
    public void AFixedLaneKeepsItsCoordinateAndPushesFreeLanesAway()
    {
        var positions = LaneSpacing.Assign([Free(), Fixed(50f), Free()], 0f, 100f, 6f);
        Assert.Equal(50f, positions[1]);
        Assert.True(positions[0] <= 44f);
        Assert.True(positions[2] >= 56f);
    }

    [Fact]
    public void ANarrowCorridorCompressesTheSpacingButKeepsLanesDistinct()
    {
        var lanes = Enumerable.Range(0, 8).Select(_ => Free(0f, 20f)).ToList();
        var positions = LaneSpacing.Assign(lanes, 0f, 20f, 6f);
        Assert.Equal(8, positions.Distinct().Count());
        Assert.All(positions, p => Assert.InRange(p, 0f, 20f));
        for (int i = 1; i < positions.Length; i++)
            Assert.True(positions[i] > positions[i - 1]);
    }

    [Fact]
    public void UsableRangesAreHonoured()
    {
        var positions = LaneSpacing.Assign([Free(0f, 30f), Free(60f, 100f)], 0f, 100f, 6f);
        Assert.InRange(positions[0], 0f, 30f);
        Assert.InRange(positions[1], 60f, 100f);
    }
}
