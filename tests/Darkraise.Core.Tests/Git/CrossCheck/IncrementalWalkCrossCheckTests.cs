using System.Buffers.Binary;
using System.Text;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;
using Darkraise.Git.Refs;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class IncrementalWalkCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    [Theory]
    [InlineData(2, 90)]
    [InlineData(4, 300)]
    [InlineData(5, 600)]
    public async Task Newer_commits_on_several_branches_outside_the_graph_match_git(int seed, int commits)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, $"dag{seed}", seed, commits);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        foreach (var branch in new[] { "n1", "n2", "n3" })
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", branch, "main");
            await _environment.CommitFileAsync(repository, $"{branch}.txt", "1", $"{branch} first");
            await _environment.CommitFileAsync(repository, $"{branch}.txt", "2", $"{branch} second");
        }
        await _environment.GitAsync(repository, "checkout", "-q", "n1");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge n2 outside the graph", "n2");

        var (shas, read) = await ReadAsync(repository);

        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.NotNull(read.WalkForTest);
    }

    [Fact]
    public async Task A_split_chain_with_newer_commits_matches_git()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "split", seed: 21, commits: 80);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        foreach (var round in new[] { "b", "c" })
        {
            await _environment.CommitFileAsync(repository, $"{round}.txt", round, $"{round} main");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        await _environment.CommitFileAsync(repository, "after.txt", "a", "after the last layer");
        Assert.Equal(3, (await GraphAsync(repository)).LayerCount);

        var (shas, read) = await ReadAsync(repository);

        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.NotNull(read.WalkForTest);
    }

    [Fact]
    public async Task A_chain_that_mixes_generation_versions_uses_levels()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "mixed", seed: 3, commits: 300);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(
            repository,
            "-c",
            "commitGraph.generationVersion=1",
            "commit-graph",
            "write",
            "--reachable",
            "--split=no-merge"
        );
        await _environment.CommitFileAsync(repository, "second.txt", "2", "in the second layer");
        await _environment.GitAsync(
            repository,
            "-c",
            "commitGraph.generationVersion=2",
            "commit-graph",
            "write",
            "--reachable",
            "--split=no-merge"
        );

        var (shas, read) = await ReadAsync(repository);

        Assert.NotNull(read.WalkForTest);
        var graph = await GraphAsync(repository);
        Assert.Equal(2, graph.LayerCount);
        Assert.False(graph.HasCorrectedCommitDates);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
        Assert.Equal(LogSource.Managed, read.Reader);
    }

    [Fact]
    public async Task A_graph_without_generation_numbers_gets_the_full_sort()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "no-generations", seed: 3, commits: 300);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        ZeroTheGenerationsInTheGraph(Path.Combine(repository, ".git", "objects", "info", "commit-graph"));
        Assert.False((await GraphAsync(repository)).HasGenerationNumbers);

        var (shas, read) = await ReadAsync(repository);

        Assert.Null(read.WalkForTest);
        Assert.Equal(LogSource.Managed, read.Reader);
        Assert.Equal(await CrossCheckHarness.OracleAsync(_environment, repository), shas);
    }

    private async Task<(List<string> Shas, HistoryRead Read)> ReadAsync(string repository)
    {
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var refs = await RefStore.ReadAsync(_environment.Runner, layout);
        var read = GitHistory.ReadAsync(_environment.Runner, layout, refs, LogQuery.AllRefs(refs));
        var shas = new List<string>();
        await foreach (var commit in read)
            shas.Add(commit.Sha);
        return (shas, read);
    }

    private async Task<CommitGraph> GraphAsync(string repository)
    {
        RepositoryLayout layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var graph = CommitGraph.Load(ObjectDatabase.Open(layout).Directories);
        Assert.NotNull(graph);
        return graph;
    }

    // Clears the topological level of every commit in a single commit-graph file, keeping the date's high bits,
    // as a graph written before generation numbers existed stores it.
    private static void ZeroTheGenerationsInTheGraph(string graphPath)
    {
        var data = File.ReadAllBytes(graphPath);
        int fanout = -1,
            commitData = -1;
        for (var i = 0; i < data[6]; i++)
        {
            var entry = 8 + i * 12;
            var offset = (int)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(entry + 4));
            switch (Encoding.ASCII.GetString(data, entry, 4))
            {
                case "OIDF":
                    fanout = offset;
                    break;
                case "CDAT":
                    commitData = offset;
                    break;
            }
        }
        var count = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout + 255 * 4));
        for (var i = 0; i < count; i++)
        {
            var field = data.AsSpan(commitData + i * 36 + 28, 4);
            BinaryPrimitives.WriteUInt32BigEndian(field, BinaryPrimitives.ReadUInt32BigEndian(field) & 0x3);
        }
        File.SetAttributes(graphPath, FileAttributes.Normal);
        File.WriteAllBytes(graphPath, data);
    }

    public void Dispose() => _environment.Dispose();
}
