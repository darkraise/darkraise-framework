using System.Text;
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

    // Stands in for two writes inside one coarse timestamp tick (FAT, many network shares): same length, same
    // last write time, different content.
    private static async Task RewriteKeepingTimestampAsync(string path, string content)
    {
        var stamp = File.GetLastWriteTimeUtc(path);
        var length = new FileInfo(path).Length;
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.Equal(length, new FileInfo(path).Length);
    }

    [Fact]
    public async Task A_same_length_rewrite_with_an_unchanged_timestamp_still_moves_the_fingerprint()
    {
        var repository = await RepositoryAsync();
        await _environment.GitAsync(repository, "branch", "feature");
        var second = await _environment.CommitFileAsync(repository, "a.txt", "second\n", "second");
        var layout = await LayoutAsync(repository);
        var head = Path.Combine(layout.GitDir, "HEAD");
        var current = (await File.ReadAllTextAsync(head)).TrimEnd('\n')["ref: refs/heads/".Length..];
        var sameLength = new string('z', current.Length);
        await _environment.GitAsync(repository, "branch", sameLength);

        var refMove = await ChangedByAsync(
            layout,
            () => RewriteKeepingTimestampAsync(Path.Combine(layout.CommonDir, "refs", "heads", "feature"), second + "\n")
        );
        var headMove = await ChangedByAsync(layout, () => RewriteKeepingTimestampAsync(head, $"ref: refs/heads/{sameLength}\n"));

        Assert.Equal(RepositoryChangeKind.Refs, refMove);
        Assert.Equal(RepositoryChangeKind.Head, headMove);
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

    [Fact]
    public async Task A_lock_file_among_the_refs_does_not_move_the_fingerprint()
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var heads = Path.Combine(layout.CommonDir, "refs", "heads");

        var lockFile = await ChangedByAsync(layout, () => File.WriteAllTextAsync(Path.Combine(heads, "x.lock"), "locked\n"));
        var branchFile = await ChangedByAsync(layout, () => File.WriteAllTextAsync(Path.Combine(heads, "x"), "ref\n"));

        Assert.Equal(RepositoryChangeKind.None, lockFile);
        Assert.Equal(RepositoryChangeKind.Refs, branchFile);
    }

    [Fact]
    public async Task A_temporary_pack_file_does_not_move_the_fingerprint()
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var packs = Path.Combine(layout.CommonDir, "objects", "pack");
        Directory.CreateDirectory(packs);

        var temporary = await ChangedByAsync(layout, () => File.WriteAllTextAsync(Path.Combine(packs, "tmp_pack_1"), "partial"));
        var complete = await ChangedByAsync(layout, () => File.WriteAllTextAsync(Path.Combine(packs, "pack-1.pack"), "complete"));

        Assert.Equal(RepositoryChangeKind.None, temporary);
        Assert.Equal(RepositoryChangeKind.Objects, complete);
    }

    [Theory]
    [InlineData("packed-refs")]
    [InlineData("FETCH_HEAD")]
    [InlineData("ORIG_HEAD")]
    public async Task A_new_packed_refs_fetch_head_or_orig_head_file_moves_the_refs(string name)
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var directory = name == "packed-refs" ? layout.CommonDir : layout.GitDir;

        var changed = await ChangedByAsync(layout, () => File.WriteAllTextAsync(Path.Combine(directory, name), "written\n"));

        Assert.Equal(RepositoryChangeKind.Refs, changed);
    }

    private static string FilledContent(int length, char fill) => "#" + new string(fill, length - 2) + "\n";

    [Theory]
    [InlineData(4096, RepositoryChangeKind.Config)]
    [InlineData(4097, RepositoryChangeKind.None)]
    public async Task Content_is_compared_only_for_files_up_to_four_kibibytes(int length, RepositoryChangeKind expected)
    {
        var layout = await LayoutAsync(await RepositoryAsync());
        var config = Path.Combine(layout.CommonDir, "config");
        await File.WriteAllTextAsync(config, FilledContent(length, 'a'), new UTF8Encoding(false));

        var changed = await ChangedByAsync(layout, () => RewriteKeepingTimestampAsync(config, FilledContent(length, 'b')));

        Assert.Equal(expected, changed);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_during_a_capture_is_skipped_without_an_error()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "Only Windows sharing modes stop a read of a file another program holds open."
        );
        var layout = await LayoutAsync(await RepositoryAsync());
        var unlocked = GitDirSnapshot.Capture(layout);
        GitDirSnapshot locked;

        using (new FileStream(Path.Combine(layout.GitDir, "HEAD"), FileMode.Open, FileAccess.Read, FileShare.None))
            locked = GitDirSnapshot.Capture(layout);

        Assert.Equal(RepositoryChangeKind.Head, unlocked.Compare(locked));
    }

    public void Dispose() => _environment.Dispose();
}
