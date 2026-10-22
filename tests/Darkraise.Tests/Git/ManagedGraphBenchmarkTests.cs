using System.Diagnostics;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// The spec's v0.1b bars on the managed path: first screen (the app's first 500-row batch) under 500 ms and
// the full graph under 2 s for 50,000 commits, timed from reading refs to the last lane row. After the first
// commit, no gap between consecutive commits may exceed 500 ms, so delivery stays progressive.
public sealed class ManagedGraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;
    private const int ScreenRows = 500;

    private readonly GitTestEnvironment _environment = new();

    private enum Reader
    {
        ManagedOnly,
        Shipped,
        Git,
    }

    private sealed record Timing(TimeSpan FirstScreen, TimeSpan Full, TimeSpan SlowestGap, int Count);

    private async Task<Timing> MeasureAsync(RepositoryLayout layout, Reader reader)
    {
        var stopwatch = Stopwatch.StartNew();
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var builder = new LaneLayoutBuilder();
        TimeSpan? firstScreen = null;
        var count = 0;
        var last = TimeSpan.Zero;
        var slowestGap = TimeSpan.Zero;
        // ReadManagedAsync cannot fall back to git, so a ManagedOnly timing is always the managed reader's; Shipped
        // is ReadAsync preferring the managed reader, the path the app takes.
        var commits = reader switch
        {
            Reader.ManagedOnly => GitHistory.ReadManagedAsync(_environment.Runner, layout, LogQuery.AllRefs(refs)),
            Reader.Shipped => GitHistory.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs), LogSource.Managed),
            _ => GitHistory.ReadAsync(_environment.Runner, layout, LogQuery.AllRefs(refs), LogSource.Git),
        };
        await foreach (var commit in commits)
        {
            builder.Add(commit.Sha, commit.Parents);
            var now = stopwatch.Elapsed;
            // The first commit waits for the walk; after it, a long gap is a batch being read.
            if (count > 0 && now - last > slowestGap)
                slowestGap = now - last;
            last = now;
            if (++count == ScreenRows)
                firstScreen = now;
        }
        return new Timing(firstScreen ?? stopwatch.Elapsed, stopwatch.Elapsed, slowestGap, count);
    }

    private static string Line(string label, Timing timing) =>
        FormattableString.Invariant(
            $"{label}: first screen {timing.FirstScreen.TotalMilliseconds:F0} ms, full graph {timing.Full.TotalMilliseconds:F0} ms, slowest gap {timing.SlowestGap.TotalMilliseconds:F0} ms"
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
        await MeasureAsync(layout, Reader.ManagedOnly);
        var withoutGraph = await MeasureAsync(layout, Reader.ManagedOnly);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var withGraph = await MeasureAsync(layout, Reader.ManagedOnly);
        var shippedWithGraph = await MeasureAsync(layout, Reader.Shipped);
        var gitWithGraph = await MeasureAsync(layout, Reader.Git);

        string[] lines =
        [
            Line("managed, no commit-graph", withoutGraph),
            Line("managed, commit-graph", withGraph),
            Line("ReadAsync, commit-graph", shippedWithGraph),
            Line("git log, commit-graph", gitWithGraph),
        ];
        foreach (var line in lines)
            output.WriteLine(line);
        // The Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, lines);
        Assert.Equal(CommitCount, withoutGraph.Count);
        Assert.Equal(CommitCount, withGraph.Count);
        Assert.Equal(CommitCount, shippedWithGraph.Count);
        Assert.Equal(CommitCount, gitWithGraph.Count);
        Assert.True(withGraph.FirstScreen < TimeSpan.FromMilliseconds(500), $"first screen took {withGraph.FirstScreen}");
        Assert.True(withGraph.Full < TimeSpan.FromSeconds(2), $"full graph took {withGraph.Full}");
        Assert.True(
            shippedWithGraph.FirstScreen < TimeSpan.FromMilliseconds(500),
            $"ReadAsync's first screen took {shippedWithGraph.FirstScreen}"
        );
        Assert.True(withGraph.SlowestGap < TimeSpan.FromMilliseconds(500), $"a batch took {withGraph.SlowestGap}");
        Assert.True(
            shippedWithGraph.SlowestGap < TimeSpan.FromMilliseconds(500),
            $"a ReadAsync batch took {shippedWithGraph.SlowestGap}"
        );
    }

    public void Dispose() => _environment.Dispose();
}
