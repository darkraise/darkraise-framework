using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;
using Darkraise.Git.Stash;
using Darkraise.Git.State;

namespace Darkraise.Tests.Git;

public sealed class GitStashTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // a.txt and b.txt committed; then a.txt changed, b.txt changed and staged, u.txt untracked.
    private async Task<(string Repository, RepositoryLayout Layout)> DirtyAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "a");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "b");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a changed\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b changed\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        await File.WriteAllTextAsync(Path.Combine(repository, "u.txt"), "untracked\n");
        return (repository, await BranchingFixture.LayoutAsync(_environment, repository));
    }

    private Task<IReadOnlyList<StashInfo>> StashesAsync(RepositoryLayout layout) =>
        GitListing.StashesAsync(_environment.Runner, layout);

    [Fact]
    public async Task Everything_is_stashed_with_a_message_and_applied_back_with_the_index()
    {
        var (repository, layout) = await DirtyAsync();

        var pushed = await GitStash.PushAsync(
            _environment.Runner,
            layout,
            new StashRequest { Message = "trước khi đổi nhánh", IncludeUntracked = true }
        );
        var clean = await BranchingFixture.StatusAsync(_environment, repository);
        var applied = await GitStash.ApplyAsync(_environment.Runner, layout, 0, restoreIndex: true);

        Assert.True(pushed.Success, pushed.Run.StandardError);
        Assert.Equal("", clean);
        Assert.True(applied.Success, applied.Run.StandardError);
        Assert.Equal(" M a.txt\nM  b.txt\n?? u.txt", await BranchingFixture.StatusAsync(_environment, repository));
        var stash = Assert.Single(await StashesAsync(layout));
        Assert.Equal("On main: trước khi đổi nhánh", stash.Message);
    }

    [Fact]
    public async Task Nothing_to_stash_succeeds_and_stores_nothing()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "a");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        var result = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest());

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Contains("No local changes to save", result.Run.OutputText);
        Assert.Empty(await StashesAsync(layout));
    }

    [Fact]
    public async Task Paths_keep_index_and_staged_choose_what_is_stashed()
    {
        var (repository, layout) = await DirtyAsync();

        var paths = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Paths = ["a.txt"] });
        var afterPaths = await BranchingFixture.StatusAsync(_environment, repository);
        var keepIndex = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { KeepIndex = true });
        var afterKeepIndex = await BranchingFixture.StatusAsync(_environment, repository);
        await _environment.GitAsync(repository, "reset", "-q", "--hard");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "a again\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b again\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        var staged = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Staged = true });

        Assert.True(paths.Success, paths.Run.StandardError);
        Assert.Equal("M  b.txt\n?? u.txt", afterPaths);
        Assert.True(keepIndex.Success, keepIndex.Run.StandardError);
        Assert.Equal("M  b.txt\n?? u.txt", afterKeepIndex);
        Assert.True(staged.Success, staged.Run.StandardError);
        Assert.Equal(" M a.txt\n?? u.txt", await BranchingFixture.StatusAsync(_environment, repository));
        Assert.Equal("b.txt", await _environment.GitAsync(repository, "stash", "show", "--name-only", "stash@{0}"));
    }

    [Fact]
    public async Task More_paths_than_fit_on_a_command_line_go_through_stdin()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var paths = Enumerable.Range(0, 120).Select(i => $"file {i:D3}.txt").ToList();
        foreach (var path in paths)
            await File.WriteAllTextAsync(Path.Combine(repository, path), "1\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "keep.txt"), "1\n");
        await _environment.GitAsync(repository, "add", ".");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "files");
        foreach (var path in paths.Append("keep.txt"))
            await File.WriteAllTextAsync(Path.Combine(repository, path), "2\n");
        var layout = await BranchingFixture.LayoutAsync(_environment, repository);

        var result = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Paths = paths });

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Contains("--pathspec-from-file=-", result.Run.Arguments);
        Assert.Equal(" M keep.txt", await BranchingFixture.StatusAsync(_environment, repository));
    }

    [Fact]
    public async Task Staged_with_untracked_files_is_refused()
    {
        var (_, layout) = await DirtyAsync();

        var result = await GitStash.PushAsync(
            _environment.Runner,
            layout,
            new StashRequest { Staged = true, IncludeUntracked = true }
        );

        Assert.Equal(GitErrorKind.Unknown, result.Error);
        Assert.Contains("Can't use --staged and --include-untracked", result.Run.StandardError);
    }

    [Fact]
    public async Task Pop_drops_the_entry_but_keeps_it_on_a_conflict()
    {
        var (repository, layout) = await DirtyAsync();
        await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Message = "first" });
        var popped = await GitStash.PopAsync(_environment.Runner, layout, 0);
        var afterPop = await StashesAsync(layout);
        await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Message = "second" });
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "other\n");
        await _environment.GitAsync(repository, "commit", "-q", "-am", "other");

        var conflicted = await GitStash.PopAsync(_environment.Runner, layout, 0);

        Assert.True(popped.Success, popped.Run.StandardError);
        Assert.Empty(afterPop);
        Assert.Equal(GitErrorKind.Conflict, conflicted.Error);
        Assert.Contains("The stash entry is kept", conflicted.Run.OutputText);
        Assert.Equal("On main: second", Assert.Single(await StashesAsync(layout)).Message);
        Assert.Equal(OperationKind.None, OperationStateReader.Read(layout).Kind);
    }

    [Fact]
    public async Task Dropping_returns_the_stash_commit_so_it_can_be_restored()
    {
        var (repository, layout) = await DirtyAsync();
        await GitStash.PushAsync(_environment.Runner, layout, new StashRequest { Message = "keep me" });
        var before = Assert.Single(await StashesAsync(layout));

        var (result, dropped) = await GitStash.DropAsync(_environment.Runner, layout, 0);
        var (missing, missingSha) = await GitStash.DropAsync(_environment.Runner, layout, 0);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(before.Sha, dropped);
        Assert.Empty(await StashesAsync(layout));
        Assert.Equal(GitErrorKind.Unknown, missing.Error);
        Assert.Contains("stash@{0} is not a valid reference", missing.Run.StandardError);
        Assert.Null(missingSha);
        await _environment.GitAsync(repository, "stash", "store", "-m", "keep me", dropped!);
        Assert.Equal(before.Sha, Assert.Single(await StashesAsync(layout)).Sha);
    }

    [Fact]
    public async Task A_stash_becomes_a_branch_and_is_dropped()
    {
        var (repository, layout) = await DirtyAsync();
        var start = await BranchingFixture.HeadAsync(_environment, repository);
        await GitStash.PushAsync(_environment.Runner, layout, new StashRequest());
        await _environment.CommitFileAsync(repository, "c.txt", "c\n", "moved on");

        var result = await GitStash.BranchAsync(_environment.Runner, layout, 0, "from-stash");
        var taken = await GitStash.PushAsync(_environment.Runner, layout, new StashRequest());
        var again = await GitStash.BranchAsync(_environment.Runner, layout, 0, "from-stash");

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("from-stash", await BranchingFixture.BranchAsync(_environment, repository));
        Assert.Equal(start, await BranchingFixture.HeadAsync(_environment, repository));
        Assert.True(taken.Success, taken.Run.StandardError);
        Assert.Contains("a branch named 'from-stash' already exists", again.Run.StandardError);
    }

    [Fact]
    public async Task An_index_that_cannot_be_restored_and_a_missing_entry_are_refused()
    {
        var (repository, layout) = await DirtyAsync();
        await GitStash.PushAsync(_environment.Runner, layout, new StashRequest());
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b committed\n");
        await _environment.GitAsync(repository, "commit", "-q", "-am", "b committed");

        var withIndex = await GitStash.ApplyAsync(_environment.Runner, layout, 0, restoreIndex: true);
        var missing = await GitStash.ApplyAsync(_environment.Runner, layout, 5, restoreIndex: false);

        Assert.Contains("conflicts in index. Try without --index.", withIndex.Run.StandardError);
        Assert.Contains("log for 'stash' only has 1 entries", missing.Run.StandardError);
        Assert.All(new[] { withIndex, missing }, result => Assert.Equal(GitErrorKind.Unknown, result.Error));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => GitStash.PopAsync(_environment.Runner, layout, -1));
    }

    public void Dispose() => _environment.Dispose();
}
