using Darkraise.Imaging.Testing;

namespace Darkraise.Imaging.Benchmarks;

public readonly record struct BenchSample(double Value, double? P99, double? SustainedFps, int Samples)
{
    /// <summary>
    /// The maximum of the run, for rows that keep one. Init-only rather than positional so a row that has
    /// no meaningful maximum (a single-sample row) can leave it unset without every call site changing.
    /// </summary>
    public double? Worst { get; init; }
}

public abstract class BenchRow
{
    public abstract string Id { get; }
    public abstract BenchSample Measure();
}

// Value is the number the row is judged on and the ONLY one the pass/fail comparison reads. P99, Worst and
// SustainedFps are carried purely so a run's output shows the spread behind that number: an operator facing
// a failure on reference CI otherwise gets a single figure and cannot tell one outlier from a real shift.
public sealed record BenchRowResult(
    string Id,
    double Value,
    double Target,
    bool Gated,
    bool Pass,
    bool Informational,
    double? P99 = null,
    double? Worst = null,
    double? SustainedFps = null
);

public sealed record HarnessOptions(IReadOnlyList<string>? RowFilter, bool ForceGate);

public sealed record BenchmarkReport(bool OnReferenceHardware, IReadOnlyList<BenchRowResult> Results, int ExitCode);

public sealed class BenchmarkHarness
{
    private readonly BenchmarkTargets _targets;
    private readonly IReadOnlyList<BenchRow> _rows;
    private readonly HardwareFingerprint _hardware;

    public BenchmarkHarness(BenchmarkTargets targets, IReadOnlyList<BenchRow> rows, HardwareFingerprint hardware)
    {
        _targets = targets;
        _rows = rows;
        _hardware = hardware;
    }

    public BenchmarkReport Run(HarnessOptions options)
    {
        bool onRef = _hardware.Matches(_targets.Reference);
        bool informational = !onRef && !options.ForceGate;
        var results = new List<BenchRowResult>();
        int exit = 0;
        foreach (var row in _rows)
        {
            if (options.RowFilter is { Count: > 0 } f && !f.Contains(row.Id))
                continue;
            var target = _targets.For(row.Id);
            var sample = row.Measure();
            bool pass = sample.Value <= target.Target;
            results.Add(
                new BenchRowResult(
                    row.Id,
                    sample.Value,
                    target.Target,
                    target.Gated,
                    pass,
                    informational,
                    sample.P99,
                    sample.Worst,
                    sample.SustainedFps
                )
            );
            if (!pass && target.Gated && !informational)
                exit = 1;
        }
        return new BenchmarkReport(onRef, results, exit);
    }
}
