using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Refs;
using Darkraise.Git.Undo;

namespace Darkraise.Tests.Git;

public sealed class GitUndoTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string repository)
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return open.Layout;
    }

    private Task<string> ShaAsync(string repository, string revision = "HEAD") =>
        _environment.GitAsync(repository, "rev-parse", revision);

    private async Task<UndoEntry> LatestAsync(RepositoryLayout layout, UndoKind kind) =>
        (await GitUndo.ReadAsync(_environment.Runner, layout)).First(entry => entry.Kind == kind);

    private async Task<GitOperationResult> UndoLatestAsync(RepositoryLayout layout, UndoKind kind) =>
        await GitUndo.UndoAsync(_environment.Runner, layout, await LatestAsync(layout, kind));

    // main: one (a.txt, k.txt) - two (a.txt changed, b.txt added), then reset back to one.
    private async Task<(string Repository, string Two)> ResetRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await File.WriteAllTextAsync(Path.Combine(repository, "k.txt"), "k\n");
        await _environment.GitAsync(repository, "add", "k.txt");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "b\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        var two = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        return (repository, two);
    }

    [Fact]
    public async Task Undoing_a_reset_brings_the_commit_back_and_keeps_unrelated_local_changes()
    {
        var (repository, two) = await ResetRepositoryAsync();
        await File.WriteAllTextAsync(Path.Combine(repository, "k.txt"), "k edited\n");
        await File.WriteAllTextAsync(Path.Combine(repository, "c.txt"), "untracked and unrelated\n");
        var layout = await LayoutAsync(repository);

        var result = await UndoLatestAsync(layout, UndoKind.Reset);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(two, await ShaAsync(repository));
        Assert.Equal("2\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.txt")));
        Assert.Equal("k edited\n", await File.ReadAllTextAsync(Path.Combine(repository, "k.txt")));
        Assert.Equal("untracked and unrelated\n", await File.ReadAllTextAsync(Path.Combine(repository, "c.txt")));
    }

    [Fact]
    public async Task Undoing_an_amend_or_a_merge_restores_the_commit_before_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var original = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "one amended");
        var layout = await LayoutAsync(repository);

        var amend = await UndoLatestAsync(layout, UndoKind.Amend);
        var beforeMerge = await ShaAsync(repository);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.GitAsync(repository, "merge", "-q", "--no-ff", "-m", "merge topic", "topic");
        var merge = await UndoLatestAsync(layout, UndoKind.Merge);

        Assert.True(amend.Success, amend.Run.StandardError);
        Assert.Equal(original, beforeMerge);
        Assert.True(merge.Success, merge.Run.StandardError);
        Assert.Equal(original, await ShaAsync(repository));
        Assert.False(File.Exists(Path.Combine(repository, "t.txt")));
    }

    [Fact]
    public async Task Undoing_a_rebase_puts_the_branch_back_where_it_was()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topic = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "main work");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        await _environment.GitAsync(repository, "rebase", "-q", "main");
        var layout = await LayoutAsync(repository);

        var result = await UndoLatestAsync(layout, UndoKind.Rebase);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(topic, await ShaAsync(repository, "topic"));
        Assert.Equal("topic", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.False(File.Exists(Path.Combine(repository, "m.txt")));
    }

    [Fact]
    public async Task Undoing_a_checkout_switches_back()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var layout = await LayoutAsync(repository);

        var back = await UndoLatestAsync(layout, UndoKind.Checkout);
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        await _environment.GitAsync(repository, "checkout", "-q", "topic");
        var detachedAgain = await UndoLatestAsync(layout, UndoKind.Checkout);

        Assert.True(back.Success, back.Run.StandardError);
        Assert.True(detachedAgain.Success, detachedAgain.Run.StandardError);
        Assert.Equal("", await _environment.GitAsync(repository, "branch", "--show-current"));
        Assert.Equal(first, await ShaAsync(repository));
    }

    [Fact]
    public async Task A_local_change_the_undo_would_overwrite_stops_it_and_nothing_changes()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        var head = await ShaAsync(repository);

        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "local edit\n");
        var modified = await GitUndo.UndoAsync(_environment.Runner, layout, entry);
        await _environment.GitAsync(repository, "checkout", "--", "a.txt");
        await File.WriteAllTextAsync(Path.Combine(repository, "b.txt"), "untracked in the way\n");
        var untracked = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(modified.Success);
        Assert.Contains("not uptodate", modified.Run.StandardError);
        Assert.False(untracked.Success);
        Assert.Contains("would be overwritten", untracked.Run.StandardError);
        Assert.Equal(head, await ShaAsync(repository));
        Assert.Equal("untracked in the way\n", await File.ReadAllTextAsync(Path.Combine(repository, "b.txt")));
    }

    [Fact]
    public async Task An_operation_in_progress_is_refused_without_running_git()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.Runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("A merge is in progress; finish or abort it before undoing.", result.Run.StandardError);
    }

    [Fact]
    public async Task A_branch_that_is_not_checked_out_moves_without_touching_the_work_tree()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        var topic = await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var main = await ShaAsync(repository);
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("refs/heads/topic", entry.Reference);
        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal(topic, await ShaAsync(repository, "topic"));
        Assert.Equal(main, await ShaAsync(repository));
        Assert.Equal("main", await _environment.GitAsync(repository, "branch", "--show-current"));
    }

    [Fact]
    public async Task A_detached_head_entry_is_refused_once_head_is_on_a_branch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "--detach");
        await _environment.GitAsync(repository, "commit", "-q", "--amend", "-m", "amended while detached");
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Amend);
        await _environment.GitAsync(repository, "checkout", "-q", "main");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("HEAD", entry.Reference);
        Assert.False(result.Success);
        Assert.Contains("HEAD is on branch 'main' now", result.Run.StandardError);
    }

    [Fact]
    public async Task Entries_from_the_hosts_backup_log_are_not_undone_here()
    {
        var (repository, two) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitUndo.UndoAsync(
                _environment.Runner,
                layout,
                new UndoEntry(UndoKind.BranchDelete, "deleted topic", "refs/heads/topic", two, two, DateTimeOffset.Now)
            )
        );
    }

    [Fact]
    public async Task A_branch_that_moved_on_since_the_step_is_refused_without_running_git()
    {
        var (repository, _) = await ResetRepositoryAsync();
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        var later = await _environment.CommitFileAsync(repository, "later.txt", "later\n", "later work");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("refs/heads/main has moved since this step; undo the later steps first.", result.Run.StandardError);
        Assert.Equal(later, await ShaAsync(repository));
    }

    [Fact]
    public async Task A_branch_that_no_longer_exists_is_refused_without_running_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "t.txt", "t\n", "topic work");
        await _environment.GitAsync(repository, "reset", "-q", "--hard", "HEAD~1");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        var layout = await LayoutAsync(repository);
        var entry = await LatestAsync(layout, UndoKind.Reset);
        await _environment.GitAsync(repository, "branch", "-m", "topic", "renamed");

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.Equal("refs/heads/topic", entry.Reference);
        Assert.False(result.Success);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal("refs/heads/topic no longer exists.", result.Run.StandardError);
        Assert.Equal("", await _environment.GitAsync(repository, "branch", "--list", "topic"));
    }

    [Fact]
    public void Arguments_choose_the_command_for_where_HEAD_is()
    {
        var sha = new string('a', 40);
        var onMain = new HeadState(sha, "main", IsDetached: false);
        var detached = new HeadState(sha, null, IsDetached: true);
        UndoEntry Entry(UndoKind kind, string reference, string target) =>
            new(kind, "message", reference, target, sha, DateTimeOffset.UnixEpoch);

        Assert.Equal(
            new[] { "switch", "--detach", "--end-of-options", sha },
            GitUndo.Arguments(Entry(UndoKind.Checkout, "HEAD", sha), onMain)
        );
        Assert.Equal(
            new[] { "switch", "--no-guess", "--end-of-options", "topic" },
            GitUndo.Arguments(Entry(UndoKind.Checkout, "HEAD", "topic"), detached)
        );
        Assert.Equal(
            new[] { "reset", "--keep", "--end-of-options", sha },
            GitUndo.Arguments(Entry(UndoKind.Reset, "HEAD", sha), detached)
        );
        Assert.Equal(
            new[] { "reset", "--keep", "--end-of-options", sha },
            GitUndo.Arguments(Entry(UndoKind.Amend, "refs/heads/main", sha), onMain)
        );
        Assert.Equal(
            new[] { "branch", "--force", "--end-of-options", "topic", sha },
            GitUndo.Arguments(Entry(UndoKind.Merge, "refs/heads/topic", sha), onMain)
        );
        Assert.Equal(
            new[] { "branch", "--force", "--end-of-options", "main", sha },
            GitUndo.Arguments(Entry(UndoKind.Rebase, "refs/heads/main", sha), detached)
        );
        Assert.Throws<ArgumentException>(() => GitUndo.Arguments(Entry(UndoKind.Reset, "refs/tags/v1", sha), onMain));
        Assert.Throws<ArgumentException>(() => GitUndo.Arguments(Entry(UndoKind.Reset, "refs/heads/", sha), onMain));
        foreach (var kind in new[] { UndoKind.BranchDelete, UndoKind.Discard, UndoKind.StashDrop })
            Assert.Throws<ArgumentException>(() => GitUndo.Arguments(Entry(kind, "refs/heads/main", sha), onMain));
    }

    [Theory]
    [InlineData(40, 'a', true)]
    [InlineData(64, 'b', true)]
    [InlineData(40, 'A', false)]
    [InlineData(64, 'F', false)]
    [InlineData(41, 'a', false)]
    [InlineData(63, 'a', false)]
    public void A_checkout_target_detaches_only_when_it_is_a_lowercase_object_id(int length, char digit, bool detaches)
    {
        var target = new string(digit, length);
        var head = new HeadState(new string('c', 40), "main", IsDetached: false);
        var entry = new UndoEntry(UndoKind.Checkout, "message", "HEAD", target, new string('c', 40), DateTimeOffset.UnixEpoch);

        Assert.Equal(
            new[] { "switch", detaches ? "--detach" : "--no-guess", "--end-of-options", target },
            GitUndo.Arguments(entry, head)
        );
    }

    [Fact]
    public async Task A_rebase_stopped_on_a_conflict_lists_the_steps_before_it_and_every_undo_is_refused()
    {
        var (repository, baseSha, topicWork, amended) = await GitUndoReadTests.StoppedRebaseAsync(_environment);
        var layout = await LayoutAsync(repository);
        var head = await ShaAsync(repository);

        var entries = await GitUndo.ReadAsync(_environment.Runner, layout);

        Assert.DoesNotContain(entries, entry => entry.Kind == UndoKind.Rebase);
        Assert.Equal(
            new[]
            {
                (UndoKind.Amend, topicWork, amended),
                (UndoKind.Checkout, "main", topicWork),
                (UndoKind.Checkout, "topic", baseSha),
                (UndoKind.Checkout, "main", baseSha),
            },
            entries.Select(entry => (entry.Kind, entry.RestoreTarget, entry.ResultSha))
        );
        foreach (var entry in entries)
        {
            var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

            Assert.False(result.Success);
            Assert.Empty(result.Run.Arguments);
            Assert.Equal("A rebase is in progress; finish or abort it before undoing.", result.Run.StandardError);
        }
        Assert.Equal(head, await ShaAsync(repository));
    }

    [Fact]
    public async Task An_unborn_head_is_named_as_having_nothing_to_undo()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var entry = new UndoEntry(
            UndoKind.Checkout,
            "checkout: x",
            "HEAD",
            new string('a', 40),
            new string('b', 40),
            DateTimeOffset.UnixEpoch
        );

        var result = await GitUndo.UndoAsync(_environment.Runner, layout, entry);

        Assert.False(result.Success);
        Assert.Equal("HEAD is unborn; there is nothing to undo.", result.Run.StandardError);
    }

    public void Dispose() => _environment.Dispose();
}
