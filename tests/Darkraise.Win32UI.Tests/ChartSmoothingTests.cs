namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Charting;

public class ChartSmoothingTests
{
    [Fact]
    public void MonotoneTangents_FlatSegmentsGetZeroTangent()
    {
        var t = ChartSmoothing.MonotoneTangents([1, 1, 1, 1]);
        Assert.All(t, v => Assert.Equal(0, v, 6));
    }

    [Fact]
    public void MonotoneTangents_LocalExtremaGetZeroTangent()
    {
        // peak at index 1 → tangent there must be 0 so the curve can't overshoot
        var t = ChartSmoothing.MonotoneTangents([0, 10, 0]);
        Assert.Equal(0, t[1], 6);
    }

    [Fact]
    public void MonotoneTangents_MonotoneRunKeepsSign()
    {
        var t = ChartSmoothing.MonotoneTangents([0, 5, 9, 12]);
        Assert.All(t, v => Assert.True(v >= 0));
    }
}
