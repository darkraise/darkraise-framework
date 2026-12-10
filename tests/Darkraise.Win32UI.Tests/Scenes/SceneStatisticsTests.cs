namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Scenes;

public class SceneStatisticsTests
{
    [Theory]
    [InlineData(new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, 5.5, 1, 9)]
    [InlineData(new double[] { 1, 2, 3, 4, 5 }, 3, 1, 5)]
    [InlineData(new double[] { 5, 1, 4, 2, 3 }, 3, 1, 5)]
    [InlineData(new double[] { 7 }, 7, 7, 7)]
    public void MedianAndPercentiles(double[] values, double median, double p10, double p90)
    {
        double[] given = [.. values];

        Assert.Equal(median, SceneStatistics.Median(values));
        Assert.Equal(p10, SceneStatistics.Percentile(values, 10));
        Assert.Equal(p90, SceneStatistics.Percentile(values, 90));
        Assert.Equal(given, values);
    }
}
