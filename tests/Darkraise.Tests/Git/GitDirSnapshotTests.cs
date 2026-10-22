using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Watching;

namespace Darkraise.Tests.Git;

public sealed class GitDirSnapshotTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> RepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        return repository;
    }

    // Runs a change and returns the kinds whose fingerprint moved.
    private static async Task<RepositoryChangeKind> ChangedByAsync(RepositoryLayout layout, Func<Task> change)
    {
        var before = GitDirSnapshot.Capture(layout);
        await change();
        return before.Compare(GitDirSnapshot.Capture(layout));
    }

    [Fact]
    public async Task Reftable_head_move_moves_the_head_fingerprint()
    {
        var repository = await _environment.InitRepositoryAsync("repo", "--ref-format=reftable");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        await _environment.GitAsync(repository, "branch", "feature");
        var layout = await LayoutAsync(repository);

        var checkout = await ChangedByAsync(
            layout,
            () => _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/feature")
        );

        Assert.True(checkout.HasFlag(RepositoryChangeKind.Head), checkout.ToString());
    }

    [Fact]
    public async Task Nothing_changes_between_two_captures_of_an_idle_repository()
    {
        var layout = await LayoutAsync(await RepositoryAsync());

        Assert.Equal(RepositoryChangeKind.None, await ChangedByAsync(layout, () => Task.CompletedTask));
    }

    [Fact]
    public async Task Each_kind_of_git_write_moves_its_fingerprint()
    {
        var repository = await RepositoryAsync();
        var layout = await LayoutAsync(repository);

        var branch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "feature"));
        var checkout = await ChangedByAsync(
            layout,
            () => _environment.GitAsync(repository, "symbolic-ref", "HEAD", "refs/heads/feature")
        );
        var config = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "config", "user.name", "Someone"));
        var stage = await ChangedByAsync(
            layout,
            async () =>
            {
                await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
                await _environment.GitAsync(repository, "add", "b.txt");
            }
        );
        var repack = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "repack", "-adq"));

        Assert.Equal(RepositoryChangeKind.Refs, branch);
        Assert.True(checkout.HasFlag(RepositoryChangeKind.Head), checkout.ToString());
        Assert.Equal(RepositoryChangeKind.Config, config);
        Assert.Equal(RepositoryChangeKind.Index, stage);
        Assert.True(repack.HasFlag(RepositoryChangeKind.Objects), repack.ToString());
    }

    [Fact]
    public async Task Reflog_only_and_worktree_administration_changes_move_the_refs()
    {
        var repository = await RepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "one\n");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "two\n");
        await _environment.GitAsync(repository, "stash", "push", "-q");
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "--detach", linked);
        var layout = await LayoutAsync(repository);

        var olderStash = await ChangedByAsync(
            layout,
            () => _environment.GitAsync(repository, "stash", "drop", "-q", "stash@{1}")
        );
        var tmpBranch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "tmp_feature"));
        var locked = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "worktree", "lock", linked));

        Assert.Equal(RepositoryChangeKind.Refs, olderStash);
        Assert.Equal(RepositoryChangeKind.Refs, tmpBranch);
        Assert.Equal(RepositoryChangeKind.Refs, locked);
    }

    [Fact]
    public async Task A_conflicted_merge_moves_the_operation_state()
    {
        var repository = await RepositoryAsync();
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        var layout = await LayoutAsync(repository);

        var merge = await ChangedByAsync(
            layout,
            async () =>
            {
                var result = await _environment.Runner.RunAsync(
                    new GitInvocation(repository, ["merge", "main"]) { IsRead = false }
                );
                Assert.NotEqual(0, result.ExitCode);
            }
        );

        Assert.True(merge.HasFlag(RepositoryChangeKind.OperationState), merge.ToString());
    }

    [Fact]
    public async Task A_linked_worktree_sees_shared_refs_and_its_own_head()
    {
        var repository = await RepositoryAsync();
        var linked = Path.Combine(_environment.Root, "linked");
        await _environment.GitAsync(repository, "worktree", "add", "-q", "-b", "side", linked);
        var layout = await LayoutAsync(linked);

        var sharedBranch = await ChangedByAsync(layout, () => _environment.GitAsync(repository, "branch", "from-main"));
        var ownHead = await ChangedByAsync(layout, () => _environment.GitAsync(linked, "checkout", "-q", "-b", "other"));

        Assert.Equal(RepositoryChangeKind.Refs, sharedBranch);
        Assert.True(ownHead.HasFlag(RepositoryChangeKind.Head), ownHead.ToString());
    }

    public void Dispose() => _environment.Dispose();
}
