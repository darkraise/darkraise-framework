using Darkraise.Models.Building;

namespace Darkraise.Tests.Models.Building;

public sealed class SoftCurveTests
{
    [Fact]
    public void At_GoesThroughEveryValueWithoutSwingingOver()
    {
        double[] at = [0, 10, 20, 25, 60];
        double[] values = [0, 5, 5, 40, 41];
        var curve = new SoftCurve(at, values);

        for (int i = 0; i < at.Length; i++)
            Assert.Equal(values[i], curve.At(at[i]), 1e-9);
        double last = 0;
        for (double z = 0; z <= 60; z += 0.25)
        {
            Assert.InRange(curve.At(z), last - 1e-9, 41);
            last = curve.At(z);
        }

        Assert.Equal((0.0, 41.0), (curve.At(-5), curve.At(99)));
    }

    [Fact]
    public void At_OfARoundTrip_MeetsItsBeginningSoftly()
    {
        var curve = new SoftCurve([0, 1, 2, 3], [0, 10, 0, -10], period: 4);

        Assert.Equal(curve.At(0.5), curve.At(4.5), 1e-9);
        Assert.Equal(-curve.At(0.1), curve.At(3.9), 1e-9);
        Assert.True(curve.At(0.5) > 6);
    }
}
