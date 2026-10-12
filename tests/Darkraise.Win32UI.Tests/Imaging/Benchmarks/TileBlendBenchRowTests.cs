using Darkraise.Imaging.Benchmarks.Rows;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

[Collection(BenchmarkRowsCollectionDefinition.Name)]
public sealed class TileBlendBenchRowTests
{
    [Fact]
    public void Measure_ReturnsPositiveMsPerMegapixel()
    {
        var row = new TileBlendBenchRow(megapixels: 4, warmup: 1, iterations: 3);
        Assert.Equal("blend.tile", row.Id);
        var sample = row.Measure();
        Assert.True(sample.Value > 0, "ms-per-megapixel must be measured, not zero");
        Assert.True(sample.Samples >= 1);
    }
}
