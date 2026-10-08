using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

public sealed class BenchmarkTargetsTests
{
    private static BenchmarkTargets Load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bt_{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 1,
              "reference": { "cpuBrandRegex": "Ryzen 7 5800X|i7-12700", "minRamBytes": 34359738368, "minOsBuild": 22631 },
              "rows": [ { "id": "blend.tile", "target": 2.0, "unit": "ms", "gated": true } ]
            }
            """
        );
        var t = BenchmarkTargets.Load(path);
        File.Delete(path);
        return t;
    }

    [Fact]
    public void For_ReturnsRowTarget()
    {
        var row = Load().For("blend.tile");
        Assert.Equal(2.0, row.Target);
        Assert.True(row.Gated);
    }

    [Fact]
    public void For_MissingRow_Throws()
    {
        Assert.Throws<MissingAssetException>(() => Load().For("nope"));
    }

    [Fact]
    public void CurrentFingerprint_Describes_AndMatchIsDeterministic()
    {
        var fp = HardwareFingerprint.Current();
        Assert.NotEmpty(fp.Describe());
        // A never-matching reference (impossible RAM floor) must not match this machine.
        Assert.False(fp.Matches(new ReferenceFingerprint(".*", long.MaxValue, 0)));
    }
}
