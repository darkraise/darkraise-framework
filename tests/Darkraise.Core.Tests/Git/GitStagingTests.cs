using Darkraise.Git.Diff;
using Darkraise.Git.Errors;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;
using Darkraise.Git.Status;

namespace Darkraise.Tests.Git;

public sealed class GitStagingTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, content);
    }

    private async Task<Dictionary<string, StatusEntry>> StatusAsync(RepositoryLayout layout) =>
        (await GitStatus.ReadAsync(_environment.Runner, layout)).Entries.ToDictionary(entry => entry.Path);

    // base: a.txt, b.txt, gone.txt committed; then a.txt edited, gone.txt deleted, three new files.
    private async Task<(string Repository, RepositoryLayout Layout)> ChangedRepositoryAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "a.txt", "a\n");
        await WriteAsync(repository, "b.txt", "b\n");
        await WriteAsync(repository, "gone.txt", "gone\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await WriteAsync(repository, "a.txt", "a changed\n");
        File.Delete(Path.Combine(repository, "gone.txt"));
        await WriteAsync(repository, "tài liệu/new file.txt", "new\n");
        await WriteAsync(repository, "a[1].txt", "glob\n");
        await WriteAsync(repository, "a1.txt", "not a glob match\n");
        return (repository, await LayoutAsync(repository));
    }

    [Fact]
    public async Task Staging_records_edits_deletions_and_new_files_and_unstaging_reverts_it()
    {
        var (_, layout) = await ChangedRepositoryAsync();
        string[] paths = ["a.txt", "gone.txt", "tài liệu/new file.txt", "a[1].txt"];

        var staged = await GitStaging.StageAsync(_environment.Runner, layout, paths);
        var afterStage = await StatusAsync(layout);
        var unstaged = await GitStaging.UnstageAsync(_environment.Runner, layout, paths);
        var afterUnstage = await StatusAsync(layout);

        Assert.True(staged.Success, staged.Run.StandardError);
        Assert.Equal(FileState.Modified, afterStage["a.txt"].Index);
        Assert.Equal(FileState.Deleted, afterStage["gone.txt"].Index);
        Assert.Equal(FileState.Added, afterStage["tài liệu/new file.txt"].Index);
        Assert.Equal(FileState.Added, afterStage["a[1].txt"].Index);
        Assert.True(afterStage["a1.txt"].IsUntracked);
        Assert.True(unstaged.Success, unstaged.Run.StandardError);
        Assert.Equal(FileState.Modified, afterUnstage["a.txt"].WorkTree);
        Assert.Equal(FileState.Deleted, afterUnstage["gone.txt"].WorkTree);
        Assert.True(afterUnstage["tài liệu/new file.txt"].IsUntracked);
        Assert.True(afterUnstage["a[1].txt"].IsUntracked);
    }

    [Fact]
    public async Task Unstaging_works_on_an_unborn_branch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "first.txt", "first\n");
        var layout = await LayoutAsync(repository);
        await GitStaging.StageAsync(_environment.Runner, layout, ["first.txt"]);

        var result = await GitStaging.UnstageAsync(_environment.Runner, layout, ["first.txt"]);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.True((await StatusAsync(layout))["first.txt"].IsUntracked);
    }

    [Fact]
    public async Task More_paths_than_fit_inline_are_staged_through_stdin()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        var names = Enumerable.Range(0, 150).Select(i => $"files/f{i}.txt").ToArray();
        foreach (var name in names)
            await WriteAsync(repository, name, name);
        var layout = await LayoutAsync(repository);

        var result = await GitStaging.StageAsync(_environment.Runner, layout, names);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Contains("--pathspec-from-file=-", result.Run.Arguments);
        Assert.All((await StatusAsync(layout)).Values, entry => Assert.Equal(FileState.Added, entry.Index));
    }

    [Fact]
    public async Task Discarding_restores_the_index_version_and_keeps_new_files_unless_asked()
    {
        var (repository, layout) = await ChangedRepositoryAsync();
        await WriteAsync(repository, "b.txt", "b staged\n");
        await GitStaging.StageAsync(_environment.Runner, layout, ["b.txt"]);
        await WriteAsync(repository, "b.txt", "b staged and edited\n");

        var result = await GitStaging.DiscardAsync(
            _environment.Runner,
            layout,
            ["a.txt", "b.txt", "gone.txt", "tài liệu/new file.txt", "not-there.txt"],
            includeUntracked: false
        );

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(repository, "a.txt")));
        Assert.Equal("b staged\n", await File.ReadAllTextAsync(Path.Combine(repository, "b.txt")));
        Assert.Equal("gone\n", await File.ReadAllTextAsync(Path.Combine(repository, "gone.txt")));
        Assert.True(File.Exists(Path.Combine(repository, "tài liệu", "new file.txt")));
        var status = await StatusAsync(layout);
        Assert.Equal((FileState.Modified, FileState.None), (status["b.txt"].Index, status["b.txt"].WorkTree));
        Assert.False(status.ContainsKey("a.txt"));
    }

    [Fact]
    public async Task Discarding_with_untracked_files_deletes_them_and_intent_to_add_files()
    {
        var (repository, layout) = await ChangedRepositoryAsync();
        await WriteAsync(repository, "ita.txt", "keep me unless asked\n");
        await _environment.GitAsync(repository, "add", "-N", "ita.txt");

        var kept = await GitStaging.DiscardAsync(_environment.Runner, layout, ["ita.txt"], includeUntracked: false);
        var keptContent = await File.ReadAllTextAsync(Path.Combine(repository, "ita.txt"));
        var deleted = await GitStaging.DiscardAsync(
            _environment.Runner,
            layout,
            ["ita.txt", "tài liệu/new file.txt", "a[1].txt"],
            includeUntracked: true
        );

        Assert.True(kept.Success, kept.Run.StandardError);
        Assert.Empty(kept.Run.Arguments);
        Assert.Equal("keep me unless asked\n", keptContent);
        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "ita.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "tài liệu", "new file.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "a[1].txt")));
        Assert.True(File.Exists(Path.Combine(repository, "a1.txt")));
        var status = await StatusAsync(layout);
        Assert.False(status.ContainsKey("ita.txt"));
        Assert.True(status["a1.txt"].IsUntracked);
    }

    [Fact]
    public async Task Discarding_an_intent_to_add_file_paired_with_a_deleted_file_never_empties_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        const string committed = "one\ntwo\nthree\nfour\nfive\nsix\nseven\neight\nnine\nten\n";
        const string edited = "one\ntwo\nthree\nfour\nFIVE EDITED\nsix\nseven\neight\nnine\nten\n";
        await _environment.CommitFileAsync(repository, "old.txt", committed, "base");
        File.Delete(Path.Combine(repository, "old.txt"));
        await WriteAsync(repository, "new.txt", edited);
        await _environment.GitAsync(repository, "add", "-N", "new.txt");
        var layout = await LayoutAsync(repository);
        var before = (await StatusAsync(layout))["new.txt"];

        var kept = await GitStaging.DiscardAsync(_environment.Runner, layout, ["new.txt"], includeUntracked: false);
        var keptContent = await File.ReadAllTextAsync(Path.Combine(repository, "new.txt"));
        var restoredContent = await File.ReadAllTextAsync(Path.Combine(repository, "old.txt"));
        var deleted = await GitStaging.DiscardAsync(_environment.Runner, layout, ["new.txt"], includeUntracked: true);

        Assert.Equal((FileState.None, FileState.Renamed, "old.txt"), (before.Index, before.WorkTree, before.OriginalPath));
        Assert.True(kept.Success, kept.Run.StandardError);
        Assert.Equal(edited, keptContent);
        Assert.Equal(committed, restoredContent);
        Assert.DoesNotContain(":(literal)new.txt", kept.Run.Arguments);
        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "new.txt")));
        var status = await StatusAsync(layout);
        Assert.False(status.ContainsKey("new.txt"));
        Assert.False(status.ContainsKey("old.txt"));
    }

    [Fact]
    public async Task Discarding_a_deleted_intent_to_add_file_does_not_recreate_it()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        await WriteAsync(repository, "ita.txt", "intent to add\n");
        await _environment.GitAsync(repository, "add", "-N", "ita.txt");
        File.Delete(Path.Combine(repository, "ita.txt"));
        var layout = await LayoutAsync(repository);
        var before = (await StatusAsync(layout))["ita.txt"];

        var kept = await GitStaging.DiscardAsync(_environment.Runner, layout, ["ita.txt"], includeUntracked: false);
        var existsAfterKept = File.Exists(Path.Combine(repository, "ita.txt"));
        var deleted = await GitStaging.DiscardAsync(_environment.Runner, layout, ["ita.txt"], includeUntracked: true);

        Assert.Equal((FileState.None, FileState.Deleted), (before.Index, before.WorkTree));
        Assert.True(kept.Success, kept.Run.StandardError);
        Assert.False(existsAfterKept);
        Assert.Empty(kept.Run.Arguments);
        Assert.True(deleted.Success, deleted.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "ita.txt")));
        Assert.False((await StatusAsync(layout)).ContainsKey("ita.txt"));
    }

    [Fact]
    public async Task Discarding_more_untracked_files_than_fit_inline_deletes_them_all()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "base.txt", "base\n", "base");
        var names = Enumerable.Range(0, 230).Select(i => $"junk/j{i}.txt").ToArray();
        foreach (var name in names)
            await WriteAsync(repository, name, "x");
        var layout = await LayoutAsync(repository);

        var result = await GitStaging.DiscardAsync(_environment.Runner, layout, names, includeUntracked: true);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(repository, "junk")));
    }

    [Fact]
    public async Task A_file_held_open_cannot_be_discarded()
    {
        Assert.SkipUnless(
            OperatingSystem.IsWindows(),
            "Only Windows sharing modes stop git from replacing a file another program holds open."
        );
        var (repository, layout) = await ChangedRepositoryAsync();

        GitOperationResult result;
        using (new FileStream(Path.Combine(repository, "a.txt"), FileMode.Open, FileAccess.Read, FileShare.None))
            result = await GitStaging.DiscardAsync(_environment.Runner, layout, ["a.txt"], includeUntracked: false);

        Assert.Equal(GitErrorKind.FileLocked, result.Error);
    }

    [Fact]
    public async Task A_hunk_is_staged_unstaged_and_discarded_through_apply()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n2\n3\n", "base");
        await WriteAsync(repository, "f.txt", "1\ntwo\n3\n");
        var layout = await LayoutAsync(repository);

        var unstagedDiff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", false, new DiffOptions());
        var stage = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(unstagedDiff!, 0, ApplyMode.Stage),
            ApplyMode.Stage
        );
        var stagedText = await _environment.GitAsync(repository, "show", ":f.txt");
        var stagedDiff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", true, new DiffOptions());
        var unstage = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(stagedDiff!, 0, ApplyMode.Unstage),
            ApplyMode.Unstage
        );
        var unstagedText = await _environment.GitAsync(repository, "show", ":f.txt");
        var discard = await GitStaging.ApplyPatchAsync(
            _environment.Runner,
            layout,
            PartialPatchBuilder.BuildHunk(unstagedDiff!, 0, ApplyMode.DiscardWorkTree),
            ApplyMode.DiscardWorkTree
        );

        Assert.True(stage.Success, stage.Run.StandardError);
        Assert.Equal("1\ntwo\n3", stagedText);
        Assert.True(unstage.Success, unstage.Run.StandardError);
        Assert.Equal("1\n2\n3", unstagedText);
        Assert.True(discard.Success, discard.Run.StandardError);
        Assert.Equal("1\n2\n3\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        Assert.Equal(new[] { "apply", "--whitespace=nowarn", "--reverse", "-" }, discard.Run.Arguments.TakeLast(4));
    }

    [Fact]
    public async Task A_stale_patch_is_refused_and_a_locked_index_is_reported()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n2\n3\n", "base");
        await WriteAsync(repository, "f.txt", "1\ntwo\n3\n");
        var layout = await LayoutAsync(repository);
        var diff = await GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, "f.txt", false, new DiffOptions());
        var patch = PartialPatchBuilder.BuildHunk(diff!, 0, ApplyMode.Stage);

        await File.WriteAllTextAsync(Path.Combine(repository, ".git", "index.lock"), "");
        var locked = await GitStaging.ApplyPatchAsync(_environment.Runner, layout, patch, ApplyMode.Stage);
        File.Delete(Path.Combine(repository, ".git", "index.lock"));
        await _environment.CommitFileAsync(repository, "f.txt", "1\nchanged elsewhere\n3\n", "moved on");
        var stale = await GitStaging.ApplyPatchAsync(_environment.Runner, layout, patch, ApplyMode.Stage);

        Assert.Equal(GitErrorKind.IndexLocked, locked.Error);
        Assert.Equal(GitErrorKind.Unknown, stale.Error);
        Assert.Contains("patch does not apply", stale.Run.StandardError);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitStaging.ApplyPatchAsync(_environment.Runner, layout, [], ApplyMode.Stage)
        );
    }

    [Fact]
    public async Task A_snapshot_records_changes_without_touching_the_work_tree_or_the_stash_list()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var layout = await LayoutAsync(repository);
        var unborn = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "base");
        var clean = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);
        await WriteAsync(repository, "f.txt", "1 changed\n");

        var snapshot = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout);

        Assert.Null(unborn);
        Assert.Null(clean);
        Assert.Matches("^[0-9a-f]{40}$", snapshot);
        Assert.Equal("1 changed", await _environment.GitAsync(repository, "show", $"{snapshot}:f.txt"));
        Assert.Equal("1 changed\n", await File.ReadAllTextAsync(Path.Combine(repository, "f.txt")));
        Assert.Equal("", await _environment.GitAsync(repository, "stash", "list"));
    }

    // The host's copy of the index with every intent-to-add entry added for real, as a reset backup builds it.
    private async Task<string> IndexCopyWithIntentToAddAddedAsync(string repository, string path)
    {
        var copy = Path.Combine(_environment.CreateDirectory("index-copy"), "index");
        File.Copy(Path.Combine(repository, ".git", "index"), copy);
        var added = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["-c", "core.splitIndex=false", "add", "--", path]) { IsRead = false, IndexFile = copy }
        );
        Assert.True(added.Success, added.StandardError);
        return copy;
    }

    [Fact]
    public async Task A_snapshot_from_another_index_holds_its_intent_to_add_files_and_leaves_the_real_index_alone()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "base");
        await WriteAsync(repository, "f.txt", "1 changed\n");
        await WriteAsync(repository, "new.txt", "new\n");
        await _environment.GitAsync(repository, "add", "-N", "--", "new.txt");
        var layout = await LayoutAsync(repository);
        var realIndex = Path.Combine(repository, ".git", "index");
        var before = await File.ReadAllBytesAsync(realIndex);
        var copy = await IndexCopyWithIntentToAddAddedAsync(repository, "new.txt");

        var snapshot = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout, copy);

        Assert.Matches("^[0-9a-f]{40}$", snapshot);
        Assert.Equal("new", await _environment.GitAsync(repository, "show", $"{snapshot}:new.txt"));
        Assert.Equal("1 changed", await _environment.GitAsync(repository, "show", $"{snapshot}:f.txt"));
        Assert.Equal(before, await File.ReadAllBytesAsync(realIndex));
        Assert.Equal("", await _environment.GitAsync(repository, "stash", "list"));
    }

    [Fact]
    public async Task A_snapshot_from_a_copied_split_index_leaves_the_git_dir_index_files_as_they_were()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.GitAsync(repository, "config", "core.splitIndex", "true");
        await _environment.GitAsync(repository, "config", "splitIndex.sharedIndexExpire", "now");
        await _environment.CommitFileAsync(repository, "f.txt", "1\n", "base");
        await _environment.CommitFileAsync(repository, "g.txt", "1\n", "second");
        await WriteAsync(repository, "f.txt", "1 changed\n");
        await WriteAsync(repository, "new.txt", "new\n");
        await _environment.GitAsync(repository, "add", "-N", "--", "new.txt");
        var layout = await LayoutAsync(repository);
        var gitDirectory = Path.Combine(repository, ".git");
        var before = IndexFiles(gitDirectory);
        Assert.Contains(before.Keys, name => name.StartsWith("sharedindex.", StringComparison.Ordinal));
        var copy = await IndexCopyWithIntentToAddAddedAsync(repository, "new.txt");

        var snapshot = await GitStaging.CreateSnapshotAsync(_environment.Runner, layout, copy);

        Assert.Equal("new", await _environment.GitAsync(repository, "show", $"{snapshot}:new.txt"));
        var after = IndexFiles(gitDirectory);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (name, content) in before)
            Assert.True(content == after[name], name);
        var status = await _environment.GitAsync(repository, "status", "--porcelain");
        Assert.Contains(" M f.txt", status);
        Assert.Contains(" A new.txt", status);
    }

    // The real index and its shared index files, by name, with their bytes in hex. Not their write times: git
    // freshens a shared index's time whenever it reads the split index that names it.
    private static Dictionary<string, string> IndexFiles(string gitDirectory) =>
        Directory
            .EnumerateFiles(gitDirectory)
            .Select(file => (Name: Path.GetFileName(file), Path: file))
            .Where(file => file.Name == "index" || file.Name.StartsWith("sharedindex.", StringComparison.Ordinal))
            .ToDictionary(file => file.Name, file => Convert.ToHexString(File.ReadAllBytes(file.Path)));

    [Fact]
    public async Task Discarding_a_submodule_path_leaves_the_submodule_files_alone_with_submodule_recurse()
    {
        var library = await _environment.InitRepositoryAsync("lib");
        await _environment.CommitFileAsync(library, "lib.txt", "lib\n", "lib");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "app.txt", "app\n", "app");
        await _environment.GitAsync(repository, "submodule", "add", "-q", "--", library, "libs/lib");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        var edited = Path.Combine(repository, "libs", "lib", "lib.txt");
        await File.WriteAllTextAsync(edited, "local edit\n");
        var layout = await LayoutAsync(repository);
        var recursing = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["submodule.recurse=true"] } }
        );

        var result = await GitStaging.DiscardAsync(recursing, layout, ["libs/lib"], includeUntracked: false);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Equal("local edit\n", await File.ReadAllTextAsync(edited));
    }

    [Fact]
    public async Task A_conflicted_path_is_left_alone_when_discarding()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "base\n", "base");
        await _environment.GitAsync(repository, "branch", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.GitAsync(repository, "switch", "-q", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        var merge = await _environment.Runner.RunAsync(new GitInvocation(repository, ["merge", "main"]) { IsRead = false });
        Assert.NotEqual(0, merge.ExitCode);
        var layout = await LayoutAsync(repository);
        var file = Path.Combine(repository, "a.txt");
        var contentBefore = await File.ReadAllTextAsync(file);
        var stagesBefore = await _environment.GitAsync(repository, "ls-files", "--unmerged");
        Assert.Equal(3, stagesBefore.Split('\n').Length);
        Assert.Contains("<<<<<<<", contentBefore);

        var result = await GitStaging.DiscardAsync(_environment.Runner, layout, ["a.txt"], includeUntracked: true);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Empty(result.Run.Arguments);
        Assert.Equal(contentBefore, await File.ReadAllTextAsync(file));
        Assert.Equal(stagesBefore, await _environment.GitAsync(repository, "ls-files", "--unmerged"));
    }

    private static readonly string[] OtherChanges = ["a.txt", "gone.txt", "new.txt", "tài liệu/n.txt"];

    // a.txt edited, gone.txt deleted, two new files; each excluded path at an even index is a committed file edited
    // afterwards, at an odd index a new file.
    private async Task<(string Repository, RepositoryLayout Layout)> RepositoryWithExclusionsAsync(string[] excluded)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "a.txt", "a\n");
        await WriteAsync(repository, "gone.txt", "gone\n");
        for (var i = 0; i < excluded.Length; i += 2)
            await WriteAsync(repository, excluded[i], "base\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");
        await WriteAsync(repository, "a.txt", "a changed\n");
        File.Delete(Path.Combine(repository, "gone.txt"));
        await WriteAsync(repository, "new.txt", "new\n");
        await WriteAsync(repository, "tài liệu/n.txt", "new\n");
        foreach (var path in excluded)
            await WriteAsync(repository, path, "changed\n");
        return (repository, await LayoutAsync(repository));
    }

    private async Task<string[]> ListAsync(string repository, params string[] arguments) =>
        [
            .. (await _environment.GitAsync(repository, arguments))
                .Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.Ordinal),
        ];

    public static TheoryData<string> ExclusionSets()
    {
        var sets = new TheoryData<string> { "brackets", "many" };
        // A Windows file name cannot hold '*'.
        if (!OperatingSystem.IsWindows())
            sets.Add("star");
        return sets;
    }

    [Theory]
    [MemberData(nameof(ExclusionSets))]
    public async Task Stage_all_except_leaves_only_the_excluded_paths_unstaged(string set)
    {
        string[] excluded = set switch
        {
            "brackets" => ["e [b] {c}!.txt"],
            "star" => ["a [b]*c d.txt"],
            _ => [.. Enumerable.Range(0, 500).Select(i => $"skip-{i}.txt")],
        };
        var (repository, layout) = await RepositoryWithExclusionsAsync(excluded);

        var result = await GitStaging.StageAllExceptAsync(_environment.Runner, layout, excluded);

        Assert.True(result.Success, result.Run.StandardError);
        var unstaged = (await ListAsync(repository, "diff", "--name-only", "-z"))
            .Concat(await ListAsync(repository, "ls-files", "-z", "--others", "--exclude-standard"))
            .Order(StringComparer.Ordinal);
        Assert.Equal(excluded.Order(StringComparer.Ordinal), unstaged);
        Assert.Equal(
            OtherChanges.Order(StringComparer.Ordinal),
            await ListAsync(repository, "diff", "--cached", "--name-only", "-z")
        );
    }

    [Fact]
    public async Task Stage_all_except_nothing_stages_everything()
    {
        var (repository, layout) = await RepositoryWithExclusionsAsync([]);

        var result = await GitStaging.StageAllExceptAsync(_environment.Runner, layout, []);

        Assert.True(result.Success, result.Run.StandardError);
        Assert.Empty(await ListAsync(repository, "diff", "--name-only", "-z"));
        Assert.Empty(await ListAsync(repository, "ls-files", "-z", "--others", "--exclude-standard"));
        Assert.Equal(
            OtherChanges.Order(StringComparer.Ordinal),
            await ListAsync(repository, "diff", "--cached", "--name-only", "-z")
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("a\0b")]
    public async Task Stage_all_except_refuses_an_empty_or_nul_path(string path)
    {
        // No repository exists here: git would fail with an unsuccessful result rather than throw if it ran.
        var missing = Path.Combine(_environment.Root, "missing", ".git");
        var layout = new RepositoryLayout(
            Path.GetDirectoryName(missing),
            missing,
            missing,
            false,
            false,
            false,
            ObjectFormat.Sha1,
            RefStorage.Files
        );

        Assert.Throws<ArgumentException>(() => PathspecArguments.BuildAllExcept(["ok.txt", path]));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitStaging.StageAllExceptAsync(_environment.Runner, layout, ["ok.txt", path])
        );
    }

    public void Dispose() => _environment.Dispose();
}
