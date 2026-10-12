using Darkraise.Imaging.Benchmarks;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class ImagingBenchmarksTests
{
    // A row without a target cannot be judged, and a target without a row is an NFR nobody measures.
    [Fact]
    public void EveryRowHasATarget_AndEveryTargetHasARow()
    {
        var targets = BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath);

        Assert.Equal(
            targets.RowIds.Order(StringComparer.Ordinal),
            ImagingBenchmarks.Rows().Select(r => r.Id).Order(StringComparer.Ordinal)
        );
        Assert.Equal(20, ImagingBenchmarks.Rows().Count);
    }
}
