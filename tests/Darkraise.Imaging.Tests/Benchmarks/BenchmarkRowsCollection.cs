using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

// The row tests drive real gestures and time every frame; the suite runs sixteen collections at once,
// which would put their frames in competition with everything else.
#pragma warning disable CA1711 // "Collection" is xUnit's CollectionDefinition naming idiom
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BenchmarkRowsCollection
{
    public const string Name = "Benchmark rows";
}
#pragma warning restore CA1711
