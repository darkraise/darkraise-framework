using System.Diagnostics;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// The spec's v0.1b bars on the managed path: first screen (the app's first 500-row batch) under 500 ms and
// the full graph under 2 s for 50,000 commits, timed from reading refs to the last lane row.
public sealed class ManagedGraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;
    private const int ScreenRows = 500;

    private readonly GitTestEnvironment _environment = new();

    private async Task<(TimeSpan FirstScreen, TimeSpan Full, int Count)> MeasureAsync(RepositoryLayout layout, LogSource source)
    {
        var stopwatch = Stopwatch.StartNew();
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var builder = new LaneLayoutBuilder();
        TimeSpan? firstScreen = null;
        var count = 0;
        // ReadManagedAsync cannot fall back to git, so a managed timing is always the managed reader's.
        var commits =
            source == LogSource.Managed
                ? GitHistory.ReadManagedAsync(_environment.Runner, layout, LogQuery.AllRefs(refs))
                : GitHistory.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs), LogSource.Git);
        await foreach (var commit in commits)
        {
            builder.Add(commit.Sha, commit.Parents);
            if (++count == ScreenRows)
                firstScreen = stopwatch.Elapsed;
        }
        return (firstScreen ?? stopwatch.Elapsed, stopwatch.Elapsed, count);
    }

    private static string Line(string label, (TimeSpan FirstScreen, TimeSpan Full, int Count) timing) =>
        FormattableString.Invariant(
            $"{label}: first screen {timing.FirstScreen.TotalMilliseconds:F0} ms, full graph {timing.Full.TotalMilliseconds:F0} ms"
        );

    // Wall-clock timings are meaningless under the full suite's parallel load, so this runs only on request, like
    // F0's GraphBenchmarkTests.
    [Fact]
    [Trait("Category", "Timing")]
    public async Task Fifty_thousand_commits_meet_the_managed_reader_bars()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH") == "1",
            "Set DARKRAISE_GIT_BENCH=1 to run the managed graph benchmark."
        );
        var repository = await _environment.InitRepositoryAsync("big");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(CommitCount));
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        // Warm up once so the timings reflect steady state; the AOT-compiled app has no JIT on first open.
        await MeasureAsync(layout, LogSource.Managed);
        var withoutGraph = await MeasureAsync(layout, LogSource.Managed);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var withGraph = await MeasureAsync(layout, LogSource.Managed);
        var gitWithGraph = await MeasureAsync(layout, LogSource.Git);

        string[] lines =
        [
            Line("managed, no commit-graph", withoutGraph),
            Line("managed, commit-graph   ", withGraph),
            Line("git log, commit-graph   ", gitWithGraph),
        ];
        foreach (var line in lines)
            output.WriteLine(line);
        // The Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, lines);
        Assert.Equal(CommitCount, withoutGraph.Count);
        Assert.Equal(CommitCount, withGraph.Count);
        Assert.True(withGraph.FirstScreen < TimeSpan.FromMilliseconds(500), $"first screen took {withGraph.FirstScreen}");
        Assert.True(withGraph.Full < TimeSpan.FromSeconds(2), $"full graph took {withGraph.Full}");
    }

    public void Dispose() => _environment.Dispose();
}
