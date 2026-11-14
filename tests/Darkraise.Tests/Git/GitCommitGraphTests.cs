using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Maintenance;

namespace Darkraise.Tests.Git;

public sealed class GitCommitGraphTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryWithCommitsAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "one\n", "first");
        await _environment.CommitFileAsync(repository, "a.txt", "two\n", "second");
        return repository;
    }

    private static string InfoPath(string repository, params string[] parts) =>
        Path.Combine([repository, ".git", "objects", "info", .. parts]);

    [Fact]
    public async Task A_written_commit_graph_exists_and_verifies()
    {
        var repository = await RepositoryWithCommitsAsync();
        var layout = await LayoutAsync(repository);
        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));

        var result = await GitCommitGraph.WriteAsync(_environment.Runner, layout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
        Assert.True(File.Exists(InfoPath(repository, "commit-graph")));
        Assert.Contains("gc.auto=0", result.Run.Arguments);
        Assert.Equal(["commit-graph", "write", "--reachable", "--changed-paths"], result.Run.Arguments.TakeLast(4));
        await _environment.GitAsync(repository, "commit-graph", "verify");
    }

    [Fact]
    public async Task A_split_chain_counts_as_a_commit_graph_and_a_write_replaces_it_with_one_file()
    {
        var repository = await RepositoryWithCommitsAsync();
        var layout = await LayoutAsync(repository);
        await _environment.GitAsync(repository, "commit-graph", "write", "--reachable", "--split");
        Assert.True(File.Exists(InfoPath(repository, "commit-graphs", "commit-graph-chain")));
        Assert.False(File.Exists(InfoPath(repository, "commit-graph")));

        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
        var result = await GitCommitGraph.WriteAsync(_environment.Runner, layout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.True(File.Exists(InfoPath(repository, "commit-graph")));
        Assert.False(File.Exists(InfoPath(repository, "commit-graphs", "commit-graph-chain")));
    }

    [Fact]
    public async Task A_progress_observer_asks_git_for_progress()
    {
        var repository = await RepositoryWithCommitsAsync();
        var layout = await LayoutAsync(repository);

        var result = await GitCommitGraph.WriteAsync(_environment.Runner, layout, new Progress<GitProgress>());

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(["commit-graph", "write", "--reachable", "--changed-paths", "--progress"], result.Run.Arguments.TakeLast(5));
    }

    [Fact]
    public async Task An_empty_repository_writes_nothing_and_still_has_no_commit_graph()
    {
        var repository = await _environment.InitRepositoryAsync("empty");
        var layout = await LayoutAsync(repository);

        var result = await GitCommitGraph.WriteAsync(_environment.Runner, layout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task A_linked_worktree_writes_and_finds_the_graph_in_the_common_directory()
    {
        var repository = await RepositoryWithCommitsAsync();
        var worktree = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "--detach", worktree);
        var layout = await LayoutAsync(worktree);
        Assert.True(layout.IsLinkedWorktree);

        var result = await GitCommitGraph.WriteAsync(_environment.Runner, layout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.True(File.Exists(InfoPath(repository, "commit-graph")));
        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task A_commit_graph_in_an_alternate_object_directory_counts()
    {
        var repository = await RepositoryWithCommitsAsync();
        var shared = Path.Combine(_environment.Root, "shared");
        await _environment.GitAsync(_environment.Root, "clone", "-q", "--shared", repository, shared);
        var sharedLayout = await LayoutAsync(shared);
        Assert.True(File.Exists(Path.Combine(shared, ".git", "objects", "info", "alternates")));
        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, sharedLayout));

        var result = await GitCommitGraph.WriteAsync(_environment.Runner, await LayoutAsync(repository));

        Assert.True(result.Success, result.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(shared, ".git", "objects", "info", "commit-graph")));
        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, sharedLayout));
    }

    [Fact]
    public async Task Write_on_fetch_is_enabled_in_the_repositorys_own_config()
    {
        var repository = await RepositoryWithCommitsAsync();
        var worktree = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "--detach", worktree);
        var layout = await LayoutAsync(worktree);

        var result = await GitCommitGraph.EnableWriteOnFetchAsync(_environment.Runner, layout);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("true", await _environment.GitAsync(repository, "config", "--local", "--get", "fetch.writecommitgraph"));
        Assert.Contains("writeCommitGraph = true", await File.ReadAllTextAsync(Path.Combine(repository, ".git", "config")));
    }

    private static void WriteStandInGraph(string objects)
    {
        var info = Path.Combine(objects, "info");
        Directory.CreateDirectory(info);
        File.WriteAllText(Path.Combine(info, "commit-graph"), "");
    }

    private static void WriteAlternates(string objects, params string[] lines)
    {
        var info = Path.Combine(objects, "info");
        Directory.CreateDirectory(info);
        File.WriteAllLines(Path.Combine(info, "alternates"), lines);
    }

    [Fact]
    public async Task A_relative_c_quoted_alternate_entry_is_followed()
    {
        var repository = await _environment.InitRepositoryAsync("quoted");
        var layout = await LayoutAsync(repository);
        WriteAlternates(Path.Combine(repository, ".git", "objects"), "\"../../../q\\164\"");
        WriteStandInGraph(Path.Combine(_environment.Root, "qt"));

        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task A_comment_line_in_the_alternates_file_is_not_an_object_directory()
    {
        var repository = await _environment.InitRepositoryAsync("commented");
        var layout = await LayoutAsync(repository);
        var objects = Path.Combine(repository, ".git", "objects");
        WriteAlternates(objects, "#c", "");
        WriteStandInGraph(Path.Combine(objects, "#c"));

        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task Alternates_are_followed_six_levels_deep_and_no_further()
    {
        var repository = await _environment.InitRepositoryAsync("deep");
        var layout = await LayoutAsync(repository);
        var levels = Enumerable.Range(1, 7).Select(i => Path.Combine(_environment.Root, $"a{i}")).ToArray();
        WriteAlternates(Path.Combine(repository, ".git", "objects"), levels[0]);
        for (var i = 0; i < 6; i++)
            WriteAlternates(levels[i], levels[i + 1]);
        WriteStandInGraph(levels[6]);

        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));

        WriteStandInGraph(levels[5]);

        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    public void Dispose() => _environment.Dispose();

    [Fact]
    public async Task A_commit_graph_git_is_told_not_to_use_does_not_count()
    {
        var repository = await RepositoryWithCommitsAsync();
        var layout = await LayoutAsync(repository);
        Assert.True((await GitCommitGraph.WriteAsync(_environment.Runner, layout)).Success);

        await _environment.GitAsync(repository, "config", "core.commitGraph", "false");
        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
        await _environment.GitAsync(repository, "config", "core.commitGraph", "true");
        Assert.True(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task A_core_commit_graph_value_git_cannot_read_is_an_error()
    {
        var repository = await RepositoryWithCommitsAsync();
        var layout = await LayoutAsync(repository);
        await _environment.GitAsync(repository, "config", "core.commitGraph", "sometimes");

        await Assert.ThrowsAsync<GitCommandException>(() => GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Theory]
    [InlineData("\"unterminated")]
    [InlineData("\"bad\\q\"")]
    [InlineData("\"nul\\000here\"")]
    public async Task An_alternates_entry_git_cannot_use_is_skipped(string entry)
    {
        var repository = await _environment.InitRepositoryAsync("odd");
        var layout = await LayoutAsync(repository);
        WriteAlternates(Path.Combine(repository, ".git", "objects"), entry);

        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }

    [Fact]
    public async Task An_alternates_file_that_cannot_be_read_is_skipped()
    {
        var repository = await _environment.InitRepositoryAsync("held");
        var layout = await LayoutAsync(repository);
        var objects = Path.Combine(repository, ".git", "objects");
        WriteAlternates(objects, "../../elsewhere");
        using var held = new FileStream(
            Path.Combine(objects, "info", "alternates"),
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None
        );

        Assert.False(await GitCommitGraph.ExistsAsync(_environment.Runner, layout));
    }
}
