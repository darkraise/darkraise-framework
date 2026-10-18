using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using Darkraise.Git.Log;
using Darkraise.Git.Objects;

namespace Darkraise.Tests.Git.CrossCheck;

public sealed class StorageCrossCheckTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<string> CreateSourceAsync(string name)
    {
        var repository = await SyntheticHistory.CreateRandomDagAsync(_environment, name, seed: 21, commits: 80);
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        return repository;
    }

    [Fact]
    public async Task A_shallow_clone_cuts_parents_like_git()
    {
        var source = await CreateSourceAsync("source");
        var clone = Path.Combine(_environment.Root, "shallow");
        await _environment.GitAsync(
            _environment.Root,
            "clone",
            "-q",
            "--depth",
            "3",
            "--no-single-branch",
            new Uri(source).AbsoluteUri,
            clone
        );
        Assert.True(File.Exists(Path.Combine(clone, ".git", "shallow")));

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
        await _environment.GitAsync(clone, "commit-graph", "write", "--reachable");
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
    }

    [Fact]
    public async Task A_repository_made_shallow_ignores_its_full_commit_graph()
    {
        // The graph still records the parents the shallow file cuts; git ignores the graph, so must the reader.
        var repository = await CreateSourceAsync("made-shallow");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        var boundary = await _environment.GitAsync(repository, "rev-parse", "main~2");
        var full = int.Parse(
            await _environment.GitAsync(repository, "rev-list", "--count", "main"),
            CultureInfo.InvariantCulture
        );
        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "shallow"), boundary + "\n");

        var records = await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository, ["refs/heads/main"]);

        Assert.InRange(records.Count, 3, full - 1);
    }

    [Fact]
    public async Task Alternates_and_a_graph_in_the_alternate_match_git()
    {
        var source = await CreateSourceAsync("source");
        await _environment.GitAsync(source, "commit-graph", "write", "--reachable");
        var clone = Path.Combine(_environment.Root, "shared");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", source, clone);
        await _environment.CommitFileAsync(clone, "new.txt", "n", "commit only the clone has");

        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, clone);
    }

    [Fact]
    public async Task Replace_refs_fall_back_to_git()
    {
        var repository = await _environment.InitRepositoryAsync("replaced");
        var one = await _environment.CommitFileAsync(repository, "a.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2", "two");
        var three = await _environment.CommitFileAsync(repository, "a.txt", "3", "three");
        await _environment.GitAsync(repository, "replace", one, three);
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);
        var query = await CrossCheckHarness.QueryAsync(_environment.Runner, layout, null, null);

        Assert.Equal(LogSource.Git, GitHistory.Resolve(layout, query, LogSource.Managed));
        await Assert.ThrowsAsync<ManagedHistoryUnavailableException>(() =>
            CrossCheckHarness.ManagedRecordsAsync(_environment.Runner, layout, query)
        );
        var records = new List<string>();
        await foreach (var commit in GitHistory.ReadAsync(_environment.Runner, layout, query))
            records.Add(CrossCheckHarness.FormatRecord(commit));
        CrossCheckHarness.AssertSameRecords(await CrossCheckHarness.GitRecordsAsync(_environment.Runner, layout, query), records);
    }

    [Fact]
    public async Task A_split_commit_graph_chain_matches_git()
    {
        var repository = await CreateSourceAsync("split");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        foreach (var round in new[] { "b", "c" })
        {
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"{round}-one", "main");
            await _environment.CommitFileAsync(repository, $"{round}1.txt", round, $"{round} side 1");
            await _environment.GitAsync(repository, "checkout", "-q", "-b", $"{round}-two", "main");
            await _environment.CommitFileAsync(repository, $"{round}2.txt", round, $"{round} side 2");
            await _environment.GitAsync(repository, "checkout", "-q", "main");
            await _environment.CommitFileAsync(repository, $"{round}.txt", round, $"{round} main");
            await _environment.GitAsync(repository, "merge", "-q", "-m", $"octopus {round}", $"{round}-one", $"{round}-two");
            await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split=no-merge");
        }
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        Assert.Equal(3, CommitGraph.Load(ObjectDatabase.Open(layout).Directories)!.LayerCount);
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task Commits_newer_than_a_stale_commit_graph_match_git()
    {
        var repository = await CreateSourceAsync("stale");
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "after-graph", "main~2");
        await _environment.CommitFileAsync(repository, "late.txt", "1", "after the graph 1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge after the graph", "after-graph");
        var head = await _environment.GitAsync(repository, "rev-parse", "HEAD");
        var layout = await CrossCheckHarness.LayoutAsync(_environment, repository);

        Assert.False(CommitGraph.Load(ObjectDatabase.Open(layout).Directories)!.TryFind(Convert.FromHexString(head), out _));
        await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository);
    }

    [Fact]
    public async Task A_commit_graph_is_ignored_when_core_commit_graph_is_false()
    {
        var repository = await _environment.InitRepositoryAsync("graph-off");
        foreach (var message in new[] { "first", "second", "third" })
            await _environment.CommitFileAsync(repository, "file.txt", message, message);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable");
        SkipAParentInTheGraph(
            Path.Combine(repository, ".git", "objects", "info", "commit-graph"),
            child: await _environment.GitAsync(repository, "rev-parse", "HEAD"),
            parent: await _environment.GitAsync(repository, "rev-parse", "HEAD~2")
        );

        // The graph now claims the newest commit's parent is the oldest: only a reader that skips it matches git.
        await _environment.GitAsync(repository, "config", "core.commitGraph", "false");

        Assert.Equal(3, (await CrossCheckHarness.AssertManagedMatchesGitAsync(_environment, repository)).Count);
    }

    // Points the first parent of `child` at `parent` in a single commit-graph file.
    private static void SkipAParentInTheGraph(string graphPath, string child, string parent)
    {
        var data = File.ReadAllBytes(graphPath);
        int fanout = -1,
            lookup = -1,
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
                case "OIDL":
                    lookup = offset;
                    break;
                case "CDAT":
                    commitData = offset;
                    break;
            }
        }
        var count = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(fanout + 255 * 4));
        int PositionOf(string sha)
        {
            var id = Convert.FromHexString(sha);
            for (var i = 0; i < count; i++)
            {
                if (data.AsSpan(lookup + i * 20, 20).SequenceEqual(id))
                    return i;
            }
            throw new InvalidOperationException($"{sha} is not in the commit-graph.");
        }
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(commitData + PositionOf(child) * 36 + 20), (uint)PositionOf(parent));
        File.SetAttributes(graphPath, FileAttributes.Normal);
        File.WriteAllBytes(graphPath, data);
    }

    public void Dispose() => _environment.Dispose();
}
