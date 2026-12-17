using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class TopoWalkTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 90)]
    [InlineData(3, 300)]
    [InlineData(4, 300)]
    [InlineData(5, 600)]
    [InlineData(6, 90)]
    public async Task The_incremental_walk_yields_the_full_sort_s_order(int seed, int commits)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, $"dag{seed}", seed, commits);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var (layout, refs) = await SnapshotAsync(repository);
        var starts = GitHistory.StartObjects(refs, LogQuery.AllRefs(refs).Revisions);
        var database = ObjectDatabase.Open(layout);
        var graph = database.ReadCommitGraph();
        Assert.NotNull(graph);

        List<string> incremental = [];
        List<string> full;
        using (var session = database.OpenSession())
        {
            var walk = TopoWalk.TryStart(session, graph, starts);
            Assert.NotNull(walk);
            while (walk.TryNext(out var node))
                incremental.Add(node.Sha);
            full = [.. HistoryWalker.Walk(session, graph, null, starts, default).Select(node => node.Sha)];
        }

        Assert.Equal(full, incremental);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), incremental);
    }

    [Fact]
    public async Task The_first_batch_is_fixed_before_the_roots_are_reached()
    {
        var repository = await MainLineAsync("main-line", 20_000);
        var (layout, refs) = await SnapshotAsync(repository);
        var database = ObjectDatabase.Open(layout);
        var graph = database.ReadCommitGraph();
        Assert.NotNull(graph);

        using var session = database.OpenSession();
        var walk = TopoWalk.TryStart(session, graph, GitHistory.StartObjects(refs, LogQuery.AllRefs(refs).Revisions));
        Assert.NotNull(walk);
        for (var i = 0; i < GitHistory.FirstBatchSize; i++)
            Assert.True(walk.TryNext(out _));

        Assert.InRange(walk.ExploredForTest, GitHistory.FirstBatchSize, 4999);
    }

    [Fact]
    public async Task A_capped_read_stops_the_walk()
    {
        var repository = await MainLineAsync("capped", 20_000);
        var (layout, refs) = await SnapshotAsync(repository);

        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs) with { MaxCount = 10 });
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);

        var expected = await _environment.GitAsync(
            repository,
            "log",
            "--topo-order",
            "-10",
            "--format=%H",
            "--branches",
            "--remotes",
            "--tags",
            "HEAD"
        );
        Assert.Equal(expected.Split('\n', StringSplitOptions.RemoveEmptyEntries), shas);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.NotNull(read.WalkForTest);
        Assert.InRange(read.WalkForTest.ExploredForTest, 10, 4999);
    }

    [Fact]
    public async Task Hex_ids_are_made_once_per_commit()
    {
        var repository = await MainLineAsync("shared-ids", 2000);
        var (layout, refs) = await SnapshotAsync(repository);

        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs));
        var commits = new List<CommitInfo>();
        await foreach (var commit in read)
            commits.Add(commit);

        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(2000, commits.Count);
        var bySha = commits.ToDictionary(commit => commit.Sha, StringComparer.Ordinal);
        var references = 0;
        foreach (var commit in commits)
        {
            foreach (var parent in commit.Parents)
            {
                Assert.Same(bySha[parent].Sha, parent);
                references++;
            }
        }
        Assert.True(references > 2000, $"only {references} parent references were checked");
    }

    [Fact]
    public async Task A_stream_through_the_walk_falls_back_when_a_graph_commit_is_missing_from_the_store()
    {
        var layout = await GitHistoryTests.CreateVersionOneIndexRepositoryAsync(_environment, multiPackIndex: true);
        var repository = layout.CommandDirectory;
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);

        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs));
        var shas = new List<string>();
        var managed = 0;
        await foreach (var commit in read)
        {
            if (shas.Count == 0)
                Assert.Equal(LogSource.Managed, read.Reader);
            if (read.Reader == LogSource.Managed)
                managed++;
            shas.Add(commit.Sha);
        }

        Assert.NotNull(read.WalkForTest);
        Assert.InRange(managed, GitHistory.FirstBatchSize, shas.Count - 1);
        Assert.Equal(LogSource.Git, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    private async Task<string> MainLineAsync(string name, int commits)
    {
        var repository = await _environment.InitRepositoryAsync(name);
        await SyntheticHistory.ImportAsync(_environment, repository, SyntheticHistory.MainLineScript(commits));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        return repository;
    }

    private async Task<(RepositoryLayout Layout, RefSnapshot Refs)> SnapshotAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        return (layout, await RefStore.ReadAsync(_environment.Runner, layout));
    }

    public void Dispose() => _environment.Dispose();
}
