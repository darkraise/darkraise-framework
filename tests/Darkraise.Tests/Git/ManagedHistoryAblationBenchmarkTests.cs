using System.Diagnostics;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

// Times the managed reader's batch phase under alternative session and cache arrangements, on the pack as
// fast-import writes it and after a full repack, so the fix for a slow commit-graph read is chosen from data.
// Arms B to D read one object at a time with TryRead and predate the pack-ordered TryReadMany that arm A (the
// shipped reader) uses per batch, so A minus D includes that read and is not only iterator overhead.
public sealed class ManagedHistoryAblationBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private const int CommitCount = 50_000;
    private const int Runs = 3;
    private static readonly int[] BatchSizes = [5000, 10_000, 25_000];

    private readonly GitTestEnvironment _environment = new();
    private readonly List<string> _lines = [];

    private enum Arrangement
    {
        FreshSessions,
        SharedCache,
        OneSession,
    }

    private sealed record Timing(TimeSpan Total, TimeSpan SlowestBatch);

    [Fact]
    [Trait("Category", "Timing")]
    public async Task Batch_read_arrangements_are_timed_on_both_pack_shapes()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH") == "1",
            "Set DARKRAISE_GIT_BENCH=1 to run the ablation benchmark."
        );
        var repository = await _environment.InitRepositoryAsync("big");
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(CommitCount));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await MeasureShapeAsync(repository, "imported");
        await _environment.GitAsync(repository, "repack", "-adfq");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await MeasureShapeAsync(repository, "repacked");

        foreach (var line in _lines)
            output.WriteLine(line);
        // The Testing Platform does not print a passing test's output, so the timings also go to DARKRAISE_GIT_BENCH_OUT.
        if (Environment.GetEnvironmentVariable("DARKRAISE_GIT_BENCH_OUT") is { Length: > 0 } outFile)
            await File.AppendAllLinesAsync(outFile, _lines);
    }

    private async Task MeasureShapeAsync(string repository, string shape)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var query = LogQuery.AllRefs(refs);
        _lines.Add(FormattableString.Invariant($"{shape}: {await CommitDeltasAsync(repository)} commit deltas"));

        // core.commitGraph=false makes the walk read every commit object, as a repository without a graph does.
        await _environment.GitAsync(repository, "config", "core.commitGraph", "false");
        var (noGraphWalk, noGraph) = await PrepareTimedAsync(layout, query);
        await _environment.GitAsync(repository, "config", "core.commitGraph", "true");
        var (graphWalk, graph) = await PrepareTimedAsync(layout, query);
        Assert.Equal(CommitCount, noGraph.Count);
        Assert.Equal(CommitCount, graph.Count);

        Add(shape, "walk, no commit-graph", new Timing(noGraphWalk, TimeSpan.Zero));
        Add(shape, "walk, commit-graph", new Timing(graphWalk, TimeSpan.Zero));
        Add(shape, "A shipped, no commit-graph", await MedianAsync(() => ShippedAsync(noGraph)));
        Add(shape, "A shipped, commit-graph", await MedianAsync(() => ShippedAsync(graph)));
        Add(shape, "B one session", Median(() => Batches(graph, 5000, Arrangement.OneSession)));
        foreach (var size in BatchSizes)
            Add(shape, $"C shared cache, batch {size}", Median(() => Batches(graph, size, Arrangement.SharedCache)));
        foreach (var size in BatchSizes)
            Add(shape, $"D fresh cache, batch {size}", Median(() => Batches(graph, size, Arrangement.FreshSessions)));
        Add(shape, "E parse and mailmap only", Median(() => ParseOnly(graph)));
    }

    private void Add(string shape, string label, Timing timing) =>
        _lines.Add(
            FormattableString.Invariant(
                $"{shape}: {label}: total {timing.Total.TotalMilliseconds:F0} ms, slowest batch {timing.SlowestBatch.TotalMilliseconds:F0} ms"
            )
        );

    // git verify-pack -v prints seven fields for a deltified object (depth and base) and five otherwise.
    private async Task<int> CommitDeltasAsync(string repository)
    {
        var count = 0;
        foreach (var index in ObjectFixtures.IndexPaths(repository))
        {
            var listing = await _environment.GitAsync(repository, "verify-pack", "-v", index);
            foreach (var line in listing.Split('\n'))
            {
                var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 7 && fields[1] == "commit")
                    count++;
            }
        }
        return count;
    }

    private async Task<(TimeSpan Walk, ManagedHistory History)> PrepareTimedAsync(RepositoryLayout layout, LogQuery query)
    {
        ManagedHistory? history = null;
        var times = new List<TimeSpan>();
        // Run 0 is the warm-up.
        for (var run = 0; run <= Runs; run++)
        {
            var stopwatch = Stopwatch.StartNew();
            history = await GitHistory.PrepareAsync(_environment.Runner, layout, query, CancellationToken.None);
            if (run > 0)
                times.Add(stopwatch.Elapsed);
        }
        times.Sort();
        return (times[Runs / 2], history!);
    }

    private static async Task<Timing> MedianAsync(Func<Task<Timing>> run)
    {
        _ = await run();
        var results = new List<Timing>();
        for (var i = 0; i < Runs; i++)
            results.Add(await run());
        return results.OrderBy(timing => timing.Total).ElementAt(Runs / 2);
    }

    private static Timing Median(Func<Timing> run)
    {
        _ = run();
        return Enumerable.Range(0, Runs).Select(_ => run()).OrderBy(timing => timing.Total).ElementAt(Runs / 2);
    }

    // The slowest batch includes the wait for the first commit (the first batch), so walk plus slowest batch
    // bounds the first screen from above.
    private static async Task<Timing> ShippedAsync(ManagedHistory history)
    {
        var stopwatch = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        var slowest = TimeSpan.Zero;
        await foreach (var _ in history.ReadAsync(CancellationToken.None))
        {
            var now = stopwatch.Elapsed;
            if (now - last > slowest)
                slowest = now - last;
            last = now;
        }
        return new Timing(stopwatch.Elapsed, slowest);
    }

    private static Timing Batches(ManagedHistory history, int batchSize, Arrangement arrangement)
    {
        var cache = arrangement == Arrangement.SharedCache ? new DeltaBaseCache(ObjectDatabase.DefaultDeltaBaseCacheLimit) : null;
        var whole = arrangement == Arrangement.OneSession ? history.Database.OpenSession() : null;
        try
        {
            var total = Stopwatch.StartNew();
            var slowest = TimeSpan.Zero;
            var position = 0;
            var size = GitHistory.FirstBatchSize;
            while (position < history.Order.Count)
            {
                var count = Math.Min(size, history.Order.Count - position);
                var batch = Stopwatch.StartNew();
                var session = whole ?? (cache is null ? history.Database.OpenSession() : history.Database.OpenSession(cache));
                try
                {
                    for (var i = position; i < position + count; i++)
                        _ = Consume(history, session, history.Order[i]);
                }
                finally
                {
                    if (whole is null)
                        session.Dispose();
                }
                if (batch.Elapsed > slowest)
                    slowest = batch.Elapsed;
                position += count;
                size = batchSize;
            }
            return new Timing(total.Elapsed, slowest);
        }
        finally
        {
            whole?.Dispose();
        }
    }

    private static CommitInfo Consume(ManagedHistory history, ObjectReadSession session, HistoryNode node)
    {
        var info = node.Info ?? ManagedHistory.ReadInfo(session, node);
        return info with { Author = history.Mailmap.Apply(info.Author), Committer = history.Mailmap.Apply(info.Committer) };
    }

    private static Timing ParseOnly(ManagedHistory history)
    {
        var contents = new List<(HistoryNode Node, byte[] Content)>(history.Order.Count);
        using (var session = history.Database.OpenSession())
        {
            foreach (var node in history.Order)
            {
                Assert.True(session.TryRead(node.Sha, out var obj));
                contents.Add((node, obj.Content.ToArray()));
            }
        }

        var stopwatch = Stopwatch.StartNew();
        foreach (var (node, content) in contents)
        {
            var parsed = CommitObjectParser.Parse(node.Sha, content);
            var info = new CommitInfo(
                node.Sha,
                node.Parents,
                parsed.Author,
                parsed.Committer,
                CommitObjectParser.ExtractSubject(parsed.Message)
            );
            _ = info with { Author = history.Mailmap.Apply(info.Author), Committer = history.Mailmap.Apply(info.Committer) };
        }
        return new Timing(stopwatch.Elapsed, TimeSpan.Zero);
    }

    public void Dispose() => _environment.Dispose();
}
