using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

// The row tests drive real gestures and time every frame; parallel collections would put their frames in
// competition with everything else.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchmarkRowsCollectionDefinition
{
    public const string Name = "Benchmark rows";
}
