using System.Text;
using Darkraise.Git.Objects;
using Darkraise.Tests.Git.CrossCheck;

namespace Darkraise.Tests.Git;

public sealed class CommitGraphTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<CommitGraph?> LoadAsync(string repository) =>
        CommitGraph.Load(ObjectDatabase.Open(await CatFileOracle.LayoutAsync(_environment, repository)).Directories);

    private static string GraphDirectory(string repository) => Path.Combine(repository, ".git", "objects", "info");

    // Every commit git reaches, with the parents, committer date and tree git reports for it.
    private async Task AssertMatchesGitAsync(string repository, CommitGraph graph)
    {
        var lines = (await _environment.GitAsync(repository, "log", "--all", "--format=%H %ct %T %P")).Split('\n');
        Assert.Equal(lines.Length, graph.Count);
        var parents = new List<int>();
        foreach (var line in lines)
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(graph.TryFind(Convert.FromHexString(fields[0]), out var position), fields[0]);
            Assert.Equal(fields[0], graph.Sha(position));
            Assert.Equal(ulong.Parse(fields[1], System.Globalization.CultureInfo.InvariantCulture), graph.CommitDate(position));
            Assert.Equal(fields[2], graph.Tree(position));
            graph.GetParents(position, parents);
            Assert.Equal(fields.Skip(3), parents.Select(graph.Sha));
        }
    }

    // Corrected commit dates by definition: at least the commit's own date, and above every parent's.
    private static void AssertCorrectedCommitDates(CommitGraph graph)
    {
        var parents = new List<int>();
        for (var position = 0; position < graph.Count; position++)
        {
            graph.GetParents(position, parents);
            var expected = parents.Select(parent => graph.Generation(parent) + 1).Append(graph.CommitDate(position)).Max();
            Assert.Equal(expected, graph.Generation(position));
        }
    }

    [Fact]
    public async Task No_graph_loads_as_null()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "one");

        Assert.Null(await LoadAsync(repository));
    }

    [Fact]
    public async Task A_single_graph_file_matches_git_including_octopus_edges()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 3, commits: 300);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");

        var graph = await LoadAsync(repository);

        Assert.NotNull(graph);
        Assert.Equal(1, graph.LayerCount);
        Assert.True(graph.HasCorrectedCommitDates);
        await AssertMatchesGitAsync(repository, graph);
        AssertCorrectedCommitDates(graph);
        Assert.False(graph.TryFind(new byte[20], out _));
    }

    [Fact]
    public async Task Generation_version_one_stores_topological_levels()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "dag", seed: 4, commits: 120);
        await _environment.GitAsync(repository, "-c", "commitGraph.generationVersion=1", "commit-graph", "write", "--reachable");

        var graph = (await LoadAsync(repository))!;

        Assert.False(graph.HasCorrectedCommitDates);
        var parents = new List<int>();
        for (var position = 0; position < graph.Count; position++)
        {
            graph.GetParents(position, parents);
            Assert.Equal(
                parents.Select(parent => graph.Generation(parent) + 1).DefaultIfEmpty(1UL).Max(),
                graph.Generation(position)
            );
        }
    }

    [Fact]
    public async Task Corrected_dates_past_the_offset_range_use_the_overflow_chunk()
    {
        // A child dated 3 billion seconds before its parent needs an offset beyond 31 bits.
        var repository = await _environment.InitRepositoryAsync("skew");
        var script =
            "commit refs/heads/main\nmark :1\ncommitter A <a@x> 3000000000 +0000\ndata 1\na\n\n"
            + "commit refs/heads/main\nmark :2\ncommitter A <a@x> 100 +0000\ndata 1\nb\nfrom :1\n\n";
        await SyntheticHistory.ImportAsync(_environment, repository, Encoding.ASCII.GetBytes(script));
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var graphBytes = await File.ReadAllBytesAsync(Path.Combine(GraphDirectory(repository), "commit-graph"));
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");

        var graph = (await LoadAsync(repository))!;

        Assert.True(graphBytes.AsSpan().IndexOf("GDO2"u8) > 0);
        Assert.True(graph.TryFind(Convert.FromHexString(head), out var position));
        Assert.Equal(100UL, graph.CommitDate(position));
        Assert.Equal(3_000_000_001UL, graph.Generation(position));
    }

    [Fact]
    public async Task A_split_chain_matches_git_across_layers()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "split", seed: 5, commits: 150);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        for (var layer = 0; layer < 2; layer++)
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"one{layer}", "main");
            await _environment.CommitFileAsync(repository, $"o{layer}.txt", "o", $"one {layer}");
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"two{layer}", "main");
            await _environment.CommitFileAsync(repository, $"t{layer}.txt", "t", $"two {layer}");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
            await _environment.CommitFileAsync(repository, $"m{layer}.txt", "m", $"main {layer}");
            await _environment.GitAsync(repository, "merge", "-q", "-m", $"octopus {layer}", $"one{layer}", $"two{layer}");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }

        var graph = (await LoadAsync(repository))!;

        Assert.Equal(3, graph.LayerCount);
        Assert.True(graph.HasCorrectedCommitDates);
        await AssertMatchesGitAsync(repository, graph);
        AssertCorrectedCommitDates(graph);
    }

    [Fact]
    public async Task A_chain_stops_at_its_first_unusable_layer()
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, "broken", seed: 6, commits: 60);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        for (var layer = 0; layer < 2; layer++)
        {
            await _environment.CommitFileAsync(repository, $"l{layer}.txt", "l", $"layer {layer}");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        var chainDirectory = Path.Combine(GraphDirectory(repository), "commit-graphs");
        var layers = File.ReadAllLines(Path.Combine(chainDirectory, "commit-graph-chain"));
        Assert.Equal(3, layers.Length);
        var top = Path.Combine(chainDirectory, $"graph-{layers[2]}.graph");
        File.SetAttributes(top, FileAttributes.Normal);

        File.WriteAllBytes(top, [.. "XXXX"u8, .. File.ReadAllBytes(top).AsSpan(4)]);
        Assert.Equal(2, (await LoadAsync(repository))!.LayerCount);
        var middle = Path.Combine(chainDirectory, $"graph-{layers[1]}.graph");
        File.SetAttributes(middle, FileAttributes.Normal);
        File.Delete(middle);
        Assert.Equal(1, (await LoadAsync(repository))!.LayerCount);
    }

    [Fact]
    public async Task A_graph_in_an_alternate_is_found_and_an_unreadable_one_is_ignored()
    {
        var source = await _environment.InitRepositoryAsync("source");
        await _environment.CommitFileAsync(source, "a.txt", "a", "one");
        await _environment.GitAsync(source, "commit-graph", "write", "--reachable");
        var clone = Path.Combine(_environment.Root, "clone");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);

        Assert.Equal(1, (await LoadAsync(clone))!.Count);
        var file = Path.Combine(GraphDirectory(source), "commit-graph");
        File.SetAttributes(file, FileAttributes.Normal);
        File.WriteAllBytes(file, File.ReadAllBytes(file).AsSpan(0, 100).ToArray());
        Assert.Null(await LoadAsync(clone));
    }

    public void Dispose() => _environment.Dispose();
}
