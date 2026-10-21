using Darkraise.Imaging.Benchmarks;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Benchmarks;

file sealed class FixedRow(string id, double value) : BenchRow
{
    public override string Id => id;

    public override BenchSample Measure() => new(value, null, null, Samples: 1);
}

public sealed class BenchmarkHarnessTests
{
    private static BenchmarkTargets Targets()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bh_{Guid.NewGuid():N}.json");
        File.WriteAllText(
            path,
            """
            { "schemaVersion": 1,
              "reference": { "cpuBrandRegex": ".*", "minRamBytes": 0, "minOsBuild": 0 },
              "rows": [ { "id": "blend.tile", "target": 2.0, "unit": "ms", "gated": true } ] }
            """
        );
        var t = BenchmarkTargets.Load(path);
        File.Delete(path);
        return t;
    }

    [Fact]
    public void Run_OnReferenceHardware_GatesRegression()
    {
        // reference matches everything (regex .*, ram floor 0), so rows gate.
        var harness = new BenchmarkHarness(Targets(), [new FixedRow("blend.tile", 5.0)], HardwareFingerprint.Current());
        var report = harness.Run(new HarnessOptions(null, ForceGate: false));
        Assert.True(report.OnReferenceHardware);
        Assert.False(report.Results.Single().Pass);
        Assert.Equal(1, report.ExitCode);
    }

    [Fact]
    public void Run_PassingRow_ExitsZero()
    {
        var harness = new BenchmarkHarness(Targets(), [new FixedRow("blend.tile", 1.0)], HardwareFingerprint.Current());
        var report = harness.Run(new HarnessOptions(null, ForceGate: false));
        Assert.True(report.Results.Single().Pass);
        Assert.Equal(0, report.ExitCode);
    }
}
