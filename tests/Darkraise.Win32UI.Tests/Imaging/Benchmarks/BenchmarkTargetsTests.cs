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

    private static string WriteTargets(string cpuBrandRegex, params string[] rowIds)
    {
        var path = Path.Combine(Path.GetTempPath(), $"bt_{Guid.NewGuid():N}.json");
        var rows = string.Join(",", rowIds.Select(id => $$"""{ "id": "{{id}}", "target": 1.0, "unit": "ms", "gated": false }"""));
        File.WriteAllText(
            path,
            $$"""
            { "schemaVersion": 1,
              "reference": { "cpuBrandRegex": "{{cpuBrandRegex}}", "minRamBytes": 0, "minOsBuild": 0 },
              "rows": [ {{rows}} ] }
            """
        );
        return path;
    }

    [Fact]
    public void Load_SeveralFiles_ServesRowsFromEvery()
    {
        var a = WriteTargets(".*", "blend.tile");
        var b = WriteTargets(".*", "tab.switch", "develop.scrub");
        try
        {
            var targets = BenchmarkTargets.Load(a, b);

            Assert.Equal(new[] { "blend.tile", "develop.scrub", "tab.switch" }, targets.RowIds.Order(StringComparer.Ordinal));
            Assert.Equal(1.0, targets.For("develop.scrub").Target);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_ARowInTwoFiles_Throws()
    {
        var a = WriteTargets(".*", "blend.tile");
        var b = WriteTargets(".*", "blend.tile");
        try
        {
            var ex = Assert.Throws<InvalidDataException>(() => BenchmarkTargets.Load(a, b));
            Assert.Contains("blend.tile", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_FilesNamingDifferentReferenceMachines_Throws()
    {
        var a = WriteTargets("Ryzen", "blend.tile");
        var b = WriteTargets("Core", "tab.switch");
        try
        {
            Assert.Throws<InvalidDataException>(() => BenchmarkTargets.Load(a, b));
        }
        finally
        {
            File.Delete(a);
            File.Delete(b);
        }
    }

    [Fact]
    public void Load_NoPath_Throws()
    {
        Assert.Throws<ArgumentException>(() => BenchmarkTargets.Load());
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

    [Fact]
    public void TheShippedTargets_NameTheReferenceMachine()
    {
        Assert.Equal(ReferenceMachine.Fingerprint, BenchmarkTargets.Load(ImagingBenchmarks.TargetsPath).Reference);
    }
}
