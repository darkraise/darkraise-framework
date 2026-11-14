using System.Diagnostics;
using Darkraise.Git.Graph;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// The spec's bars on the managed path, on the pack as fast-import writes it and after a full repack: first screen
// (the app's first 500-row batch) under 500 ms and the full graph under 2 s for 50,000 commits, timed from reading
// refs to the last lane row, and after the first commit no gap between consecutive commits over 500 ms. It also
// reports F9's gate: with a commit-graph the managed full graph is no slower than without one, within a noise band.
// The readers run interleaved in rotating order, so drift in machine load falls on all of them alike.
public sealed class ManagedGraphBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;
    private const int ScreenRows = 500;
    private const int Passes = 5;

    private static readonly Reader[] Readers = [Reader.ManagedNoGraph, Reader.ManagedGraph, Reader.Shipped, Reader.Git];

    private readonly GitTestEnvironment _environment = new();
    private readonly List<string> _lines = [];

    private enum Reader
    {
        ManagedNoGraph,
        ManagedGraph,
        Shipped,
        Git,
    }

    // Prepare is refs, settings and the walk; zero for the readers that cannot be split.
    private sealed record Timing(
        TimeSpan Prepare,
        TimeSpan FirstScreen,
        TimeSpan Full,
        TimeSpan SlowestGap,
        int Count,
        int Gen0,
        int Gen1,
        int Gen2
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
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var imported = await MeasureShapeAsync(repository, "imported");
        await _environment.GitAsync(repository, "repack", "-adfq");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var repacked = await MeasureShapeAsync(repository, "repacked");

        foreach (var line in _lines)
            output.WriteLine(line);
        // The Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, _lines);

        foreach (var (shape, timings) in new[] { ("imported", imported), ("repacked", repacked) })
        {
            foreach (var reader in Readers)
                Assert.All(timings[reader], timing => Assert.Equal(CommitCount, timing.Count));
            foreach (var reader in new[] { Reader.ManagedGraph, Reader.Shipped })
            {
                var firstScreen = Median(timings[reader], timing => timing.FirstScreen);
                var full = Median(timings[reader], timing => timing.Full);
                var gap = timings[reader].Max(timing => timing.SlowestGap).TotalMilliseconds;
                Assert.True(firstScreen < 500, $"{shape} {reader}: first screen median {firstScreen} ms");
                Assert.True(full < 2000, $"{shape} {reader}: full graph median {full} ms");
                Assert.True(gap < 500, $"{shape} {reader}: a batch took {gap} ms");
            }
        }
    }

    private async Task<Dictionary<Reader, List<Timing>>> MeasureShapeAsync(string repository, string shape)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var timings = Readers.ToDictionary(reader => reader, _ => new List<Timing>());
        // One untimed pass of each reader first: JIT and the file cache, as the AOT-compiled app's warm state.
        foreach (var reader in Readers)
            await MeasureAsync(repository, layout, reader);
        for (var pass = 0; pass < Passes; pass++)
        {
            for (var i = 0; i < Readers.Length; i++)
            {
                var reader = Readers[(i + pass) % Readers.Length];
                timings[reader].Add(await MeasureAsync(repository, layout, reader));
            }
        }

        foreach (var reader in Readers)
            _lines.Add(Line(shape, reader, timings[reader]));
        var graph = Median(timings[Reader.ManagedGraph], timing => timing.Full);
        var noGraph = Median(timings[Reader.ManagedNoGraph], timing => timing.Full);
        var band = Math.Max(0.03 * noGraph, 25);
        _lines.Add(
            FormattableString.Invariant(
                $"{shape}: gate: commit-graph median {graph:F0} ms, no commit-graph median {noGraph:F0} ms, band {band:F0} ms: {(graph <= noGraph + band ? "met" : "not met")}"
            )
        );
        return timings;
    }

    private async Task<Timing> MeasureAsync(string repository, RepositoryLayout layout, Reader reader)
    {
        // core.commitGraph=false makes the walk read every commit object, as a repository without a graph does.
        await _environment.GitAsync(repository, "config", "core.commitGraph", reader == Reader.ManagedNoGraph ? "false" : "true");
        // Each pass starts from the same heap, so no pass pays for the garbage of the one before it.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var (gen0, gen1, gen2) = (GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));

        var stopwatch = Stopwatch.StartNew();
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var query = LogQuery.AllRefs(refs);
        var prepare = TimeSpan.Zero;
        IAsyncEnumerable<CommitInfo> commits;
        if (reader is Reader.ManagedNoGraph or Reader.ManagedGraph)
        {
            // ReadManagedAsync in its two phases, so the walk and the batch reads are timed apart.
            var history = await Task.Run(() =>
                GitHistory.PrepareAsync(_environment.Runner, layout, query, CancellationToken.None)
            );
            prepare = stopwatch.Elapsed;
            commits = history.ReadAsync(CancellationToken.None);
        }
        else
        {
            commits = GitHistory.ReadAsync(
                _environment.Runner,
                layout,
                query,
                reader == Reader.Shipped ? LogSource.Managed : LogSource.Git
            );
        }

        var builder = new LaneLayoutBuilder();
        TimeSpan? firstScreen = null;
        var count = 0;
        var last = TimeSpan.Zero;
        var slowestGap = TimeSpan.Zero;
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
        var full = stopwatch.Elapsed;
        // ReadAsync falls back to git log without saying so, which would pass every bar.
        if (reader == Reader.Shipped)
            Assert.Equal(LogSource.Managed, GitHistory.Resolve(layout, query, LogSource.Managed));
        return new Timing(
            prepare,
            firstScreen ?? full,
            full,
            slowestGap,
            count,
            GC.CollectionCount(0) - gen0,
            GC.CollectionCount(1) - gen1,
            GC.CollectionCount(2) - gen2
        );
    }

    private static string Line(string shape, Reader reader, List<Timing> timings)
    {
        var label = reader switch
        {
            Reader.ManagedNoGraph => "managed, no commit-graph",
            Reader.ManagedGraph => "managed, commit-graph",
            Reader.Shipped => "ReadAsync, commit-graph",
            _ => "git log, commit-graph",
        };
        var full = timings.Select(timing => timing.Full.TotalMilliseconds).ToArray();
        var phases = reader is Reader.ManagedNoGraph or Reader.ManagedGraph
            ? FormattableString.Invariant(
                $", prepare median {Median(timings, timing => timing.Prepare):F0} ms, batches median {Median(timings, timing => timing.Full - timing.Prepare):F0} ms"
            )
            : string.Empty;
        return FormattableString.Invariant(
            $"{shape}: {label}: full graph median {Median(timings, timing => timing.Full):F0} ms (min {full.Min():F0}, max {full.Max():F0}){phases}, first screen median {Median(timings, timing => timing.FirstScreen):F0} ms, slowest gap max {timings.Max(timing => timing.SlowestGap).TotalMilliseconds:F0} ms, GC gen0/gen1/gen2 median {MedianCount(timings, timing => timing.Gen0)}/{MedianCount(timings, timing => timing.Gen1)}/{MedianCount(timings, timing => timing.Gen2)}"
        );
    }

    private static double Median(List<Timing> timings, Func<Timing, TimeSpan> select)
    {
        var sorted = timings.Select(timing => select(timing).TotalMilliseconds).Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static int MedianCount(List<Timing> timings, Func<Timing, int> select)
    {
        var sorted = timings.Select(select).Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    public void Dispose() => _environment.Dispose();
}
