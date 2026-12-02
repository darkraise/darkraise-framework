using Darkraise.Git.Errors;
using Darkraise.Git.Layout;
using Darkraise.Git.Listing;
using Darkraise.Git.Worktrees;

namespace Darkraise.Tests.Git;

public sealed class GitWorktreesTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<WorktreeInfo> WorktreeAsync(RepositoryLayout layout, string path)
    {
        var worktrees = await GitListing.WorktreesAsync(_environment.Runner, layout);
        return Assert.Single(
            worktrees,
            worktree =>
                string.Equals(
                    worktree.Path,
                    Path.GetFullPath(path),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
                )
        );
    }

    // Built from the work tree git resolved, as the worktree paths git reports are: the temporary folder can be an 8.3
    // short name on Windows or reached through a symlink (/var -> /private/var) on macOS.
    private static string Sibling(RepositoryLayout layout, string name) =>
        Path.Combine(Path.GetDirectoryName(layout.WorkTree)!, name);

    // git names the administrative directory after the worktree, adjusted to a valid ref component; the worktree's
    // .git file points at it.
    private static string LockFile(string worktree)
    {
        var gitFile = File.ReadAllText(Path.Combine(worktree, ".git")).Trim();
        return Path.Combine(gitFile["gitdir: ".Length..], "locked");
    }

    [Fact]
    public async Task Worktrees_are_added_on_a_new_branch_an_existing_branch_and_detached()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "2\n", "second");
        await _environment.GitAsync(repository, "branch", "existing", first);
        var layout = await LayoutAsync(repository);

        var created = await GitWorktrees.AddAsync(_environment.Runner, layout, Sibling(layout, "wt new"), "topic", first, true);
        var checkedOut = await GitWorktrees.AddAsync(
            _environment.Runner,
            layout,
            Sibling(layout, "wt existing"),
            "existing",
            null,
            false
        );
        var detached = await GitWorktrees.AddAsync(
            _environment.Runner,
            layout,
            Sibling(layout, "wt detached"),
            null,
            null,
            false
        );
        var newAtHead = await GitWorktrees.AddAsync(
            _environment.Runner,
            layout,
            Sibling(layout, "wt head"),
            "at-head",
            null,
            true
        );

        Assert.All(
            new[] { created, checkedOut, detached, newAtHead },
            result => Assert.True(result.Success, result.Run.StandardError)
        );
        var topic = await WorktreeAsync(layout, Sibling(layout, "wt new"));
        Assert.Equal(("topic", first, false), (topic.Branch, topic.Head, topic.IsDetached));
        var existing = await WorktreeAsync(layout, Sibling(layout, "wt existing"));
        Assert.Equal(("existing", first), (existing.Branch, existing.Head));
        var loose = await WorktreeAsync(layout, Sibling(layout, "wt detached"));
        Assert.Equal(((string?)null, second, true), (loose.Branch, loose.Head, loose.IsDetached));
        var atHead = await WorktreeAsync(layout, Sibling(layout, "wt head"));
        Assert.Equal(("at-head", second), (atHead.Branch, atHead.Head));
    }

    [Fact]
    public async Task A_branch_checked_out_elsewhere_or_an_existing_name_for_a_new_branch_is_refused()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);

        var busy = await GitWorktrees.AddAsync(_environment.Runner, layout, Sibling(layout, "wt main"), "main", null, false);
        var taken = await GitWorktrees.AddAsync(_environment.Runner, layout, Sibling(layout, "wt taken"), "main", null, true);

        Assert.False(busy.Success);
        Assert.Contains("is already used by worktree", busy.Run.StandardError);
        Assert.False(taken.Success);
        Assert.Contains("a branch named 'main' already exists", taken.Run.StandardError);
        Assert.False(Directory.Exists(Sibling(layout, "wt main")));
    }

    [Fact]
    public async Task Arguments_that_cannot_describe_a_worktree_are_rejected()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitWorktrees.AddAsync(_environment.Runner, layout, Sibling(layout, "x"), null, null, true)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitWorktrees.AddAsync(_environment.Runner, layout, Sibling(layout, "x"), "main", "HEAD", false)
        );
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitWorktrees.AddAsync(_environment.Runner, layout, "", "topic", null, true)
        );
    }

    [Fact]
    public async Task A_dirty_worktree_is_removed_only_with_force()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var modified = Sibling(layout, "wt modified");
        var untracked = Sibling(layout, "wt untracked");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, modified, null, null, false)).Success);
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, untracked, null, null, false)).Success);
        await File.WriteAllTextAsync(Path.Combine(modified, "a.txt"), "changed\n");
        await File.WriteAllTextAsync(Path.Combine(untracked, "new.txt"), "new\n");

        var refusedModified = await GitWorktrees.RemoveAsync(_environment.Runner, layout, modified, false);
        var refusedUntracked = await GitWorktrees.RemoveAsync(_environment.Runner, layout, untracked, false);

        Assert.Equal(GitErrorKind.Unknown, refusedModified.Error);
        Assert.Contains("contains modified or untracked files, use --force", refusedModified.Run.StandardError);
        Assert.False(refusedUntracked.Success);
        Assert.True(File.Exists(Path.Combine(modified, "a.txt")));

        var forced = await GitWorktrees.RemoveAsync(_environment.Runner, layout, modified, true);

        Assert.True(forced.Success, forced.Run.StandardError);
        Assert.False(Directory.Exists(modified));
        Assert.Equal(2, (await GitListing.WorktreesAsync(_environment.Runner, layout)).Count);
    }

    [Fact]
    public async Task A_locked_worktree_keeps_its_reason_and_is_removed_only_after_unlocking()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var path = Sibling(layout, "wt locked");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, path, null, null, false)).Success);

        var locked = await GitWorktrees.LockAsync(_environment.Runner, layout, path, "on a usb drive");
        var again = await GitWorktrees.LockAsync(_environment.Runner, layout, path, null);
        var forced = await GitWorktrees.RemoveAsync(_environment.Runner, layout, path, true);

        Assert.True(locked.Success, locked.Run.StandardError);
        Assert.True((await WorktreeAsync(layout, path)).IsLocked);
        Assert.Equal("on a usb drive\n", await File.ReadAllTextAsync(LockFile(path)));
        Assert.Contains("is already locked", again.Run.StandardError);
        Assert.False(forced.Success);
        Assert.Contains("cannot remove a locked working tree", forced.Run.StandardError);
        Assert.True(Directory.Exists(path));

        var unlocked = await GitWorktrees.UnlockAsync(_environment.Runner, layout, path);
        var removed = await GitWorktrees.RemoveAsync(_environment.Runner, layout, path, false);
        var unlockedTwice = await GitWorktrees.UnlockAsync(_environment.Runner, layout, path);

        Assert.True(unlocked.Success, unlocked.Run.StandardError);
        Assert.True(removed.Success, removed.Run.StandardError);
        Assert.False(Directory.Exists(path));
        Assert.False(unlockedTwice.Success);
    }

    [Fact]
    public async Task Prune_drops_missing_worktrees_but_keeps_locked_ones()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var gone = Sibling(layout, "wt gone");
        var lockedGone = Sibling(layout, "wt locked gone");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, gone, null, null, false)).Success);
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, lockedGone, null, null, false)).Success);
        Assert.True((await GitWorktrees.LockAsync(_environment.Runner, layout, lockedGone, "")).Success);
        var lockFile = LockFile(lockedGone);
        GitTestEnvironment.DeleteDirectory(gone);
        GitTestEnvironment.DeleteDirectory(lockedGone);

        var pruned = await GitWorktrees.PruneAsync(_environment.Runner, layout);

        Assert.True(pruned.Success, pruned.Run.StandardError);
        var remaining = await GitListing.WorktreesAsync(_environment.Runner, layout);
        Assert.Equal(2, remaining.Count);
        Assert.True((await WorktreeAsync(layout, lockedGone)).IsLocked);
        Assert.Equal("", await File.ReadAllTextAsync(lockFile));
    }

    [Fact]
    public async Task Detached_work_that_remove_or_prune_would_orphan_is_reported_first()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt work");
        var clean = Sibling(layout, "wt clean");
        var onBranch = Sibling(layout, "wt branch");
        var gone = Sibling(layout, "wt gone");
        foreach (var (path, branch) in new[] { (work, (string?)null), (clean, null), (onBranch, "topic"), (gone, null) })
            Assert.True(
                (await GitWorktrees.AddAsync(_environment.Runner, layout, path, branch, null, branch is not null)).Success
            );
        var orphan = await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        await _environment.CommitFileAsync(onBranch, "t.txt", "t\n", "topic work");
        var rescued = await _environment.CommitFileAsync(gone, "g.txt", "g\n", "work in a deleted worktree");
        GitTestEnvironment.DeleteDirectory(gone);

        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));
        Assert.False(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, clean));
        Assert.False(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, onBranch));
        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, gone));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, Sibling(layout, "nowhere"))
        );

        // Removing a clean detached worktree needs no force and drops the only name of its commit.
        Assert.Contains(orphan, await _environment.GitAsync(repository, "rev-list", "--all", "--reflog"));
        Assert.True((await GitWorktrees.RemoveAsync(_environment.Runner, layout, work, false)).Success);
        Assert.DoesNotContain(orphan, await _environment.GitAsync(repository, "rev-list", "--all", "--reflog"));

        // A branch at the HEAD of the deleted worktree keeps its work through the prune.
        await _environment.GitAsync(repository, "branch", "rescue", rescued);
        Assert.False(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, gone));
        Assert.True((await GitWorktrees.PruneAsync(_environment.Runner, layout)).Success);
        Assert.Contains(rescued, await _environment.GitAsync(repository, "rev-list", "--all", "--reflog"));
    }

    [Fact]
    public async Task Work_only_a_detached_worktrees_reflog_names_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt reflog");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        var orphan = await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        await _environment.GitAsync(work, "switch", "-q", "--detach", first);

        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));
        await _environment.GitAsync(repository, "branch", "keep", orphan);
        Assert.False(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));

        // The main worktree's reflog is read the same way, as main-worktree/HEAD.
        await _environment.GitAsync(repository, "switch", "-q", "--detach");
        await _environment.CommitFileAsync(repository, "m.txt", "m\n", "detached main work");
        await _environment.GitAsync(repository, "switch", "-q", "--detach", first);
        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, layout.WorkTree!));
    }

    [Fact]
    public async Task A_worktree_folder_with_an_at_sign_still_has_its_reflog_name()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "repo@v1");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        Assert.True(Directory.Exists(Path.Combine(layout.CommonDir, "worktrees", "repo@v1")));
        await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        await _environment.GitAsync(work, "switch", "-q", "--detach", first);

        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));
    }

    [Fact]
    public async Task A_reflog_commit_gc_already_removed_is_ignored()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt pruned");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        var orphan = await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        await _environment.GitAsync(work, "switch", "-q", "--detach", first);
        var objectFile = Path.Combine(repository, ".git", "objects", orphan[..2], orphan[2..]);
        File.SetAttributes(objectFile, FileAttributes.Normal);
        File.Delete(objectFile);

        Assert.False(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));
    }

    [Fact]
    public async Task A_worktree_whose_gitdir_file_is_relative_is_found()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        await _environment.GitAsync(repository, "config", "worktree.useRelativePaths", "true");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt relative");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        await _environment.GitAsync(work, "switch", "-q", "--detach", first);

        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work));
    }

    [Fact]
    public async Task A_detached_worktree_whose_reflog_cannot_be_located_is_an_error_rather_than_clean()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt odd");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        var administrative = Path.Combine(layout.CommonDir, "worktrees");
        var directory = Assert.Single(Directory.GetDirectories(administrative));
        // '~' could not appear in a ref name, so the directory is not trusted as a reflog name.
        Directory.Move(directory, Path.Combine(administrative, "odd~name"));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work)
        );
    }

    [Fact]
    public async Task A_relative_worktree_path_resolves_against_the_command_directory()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        const string relative = "../wt rel";
        var absolute = Path.GetFullPath(relative, layout.CommandDirectory);

        var added = await GitWorktrees.AddAsync(_environment.Runner, layout, relative, null, null, false);
        Assert.True(added.Success, added.Run.StandardError);
        await _environment.CommitFileAsync(absolute, "w.txt", "w\n", "detached work");

        Assert.True((await WorktreeAsync(layout, absolute)).IsDetached);
        Assert.True(await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, relative));
    }

    [Fact]
    public async Task A_detached_worktree_with_an_empty_head_reflog_is_judged_by_its_head_alone()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt empty log");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        var orphan = await _environment.CommitFileAsync(work, "w.txt", "w\n", "detached work");
        var reflog = Path.Combine(
            Assert.Single(Directory.GetDirectories(Path.Combine(layout.CommonDir, "worktrees"))),
            "logs",
            "HEAD"
        );
        Assert.True(File.Exists(reflog));
        await File.WriteAllTextAsync(reflog, "");

        var unreachable = await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work);
        await _environment.GitAsync(repository, "branch", "keep", orphan);
        var reachable = await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work);

        Assert.True(unreachable);
        Assert.False(reachable);
    }

    [Fact]
    public async Task Work_that_only_another_worktrees_head_names_is_not_reported()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var moved = Sibling(layout, "wt moved");
        var holder = Sibling(layout, "wt holder");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, moved, null, null, false)).Success);
        var orphan = await _environment.CommitFileAsync(moved, "w.txt", "w\n", "detached work");
        await _environment.GitAsync(moved, "switch", "-q", "--detach", first);

        var namedByReflogOnly = await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, moved);
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, holder, null, orphan, false)).Success);
        var namedByAnotherHead = await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, moved);
        var holderItself = await GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, holder);

        Assert.True(namedByReflogOnly);
        Assert.False(namedByAnotherHead);
        Assert.True(holderItself);
    }

    [Theory]
    [InlineData("@")]
    [InlineData("a@{b")]
    [InlineData("a\u007fb")]
    public async Task An_administrative_directory_that_cannot_be_a_ref_component_is_not_used_as_a_reflog_name(string name)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "first");
        var layout = await LayoutAsync(repository);
        var work = Sibling(layout, "wt odd");
        Assert.True((await GitWorktrees.AddAsync(_environment.Runner, layout, work, null, null, false)).Success);
        var administrative = Path.Combine(layout.CommonDir, "worktrees");
        var directory = Assert.Single(Directory.GetDirectories(administrative));
        Directory.Move(directory, Path.Combine(administrative, name));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitWorktrees.HasUnreachableHeadAsync(_environment.Runner, layout, work)
        );
    }

    public void Dispose() => _environment.Dispose();
}
