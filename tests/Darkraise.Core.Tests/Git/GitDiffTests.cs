using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitDiffTests : IDisposable
{
    private static readonly DiffOptions Defaults = new();

    private readonly GitTestEnvironment _environment = new();

    private async Task<(RepositoryLayout Layout, CommitInfo Commit)> CommitAsync(string repository, string revision = "HEAD")
    {
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        CommitInfo? commit = null;
        await foreach (var item in GitLog.ReadAsync(_environment.Runner, open.Layout, new LogQuery([revision], MaxCount: 1)))
            commit = item;
        Assert.NotNull(commit);
        return (open.Layout, commit);
    }

    private static async Task WriteAsync(string repository, string relativePath, byte[] content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, content);
    }

    // One commit with every kind of change the parser has to tell apart.
    private async Task<string> BuildChangesAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "file with space.txt", "line1\nline2\nline3\n"u8.ToArray());
        await WriteAsync(repository, "crlf.txt", "x\r\ny\r\n"u8.ToArray());
        await WriteAsync(repository, "nonl.txt", "no newline"u8.ToArray());
        await WriteAsync(repository, "bin.dat", [0, 1, 2, 3]);
        await WriteAsync(repository, "tài liệu/ghi chú.md", Encoding.UTF8.GetBytes("xin chào\n"));
        await WriteAsync(
            repository,
            "big.txt",
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 30).Select(i => $"{i}\n")))
        );
        await WriteAsync(repository, "mode.sh", "echo\n"u8.ToArray());
        await WriteAsync(repository, "gone.txt", "bye\n"u8.ToArray());
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "base");

        await WriteAsync(repository, "file with space.txt", "line1\nline2 changed\nline3\nline4\n"u8.ToArray());
        await WriteAsync(repository, "crlf.txt", "x\r\nY\r\n"u8.ToArray());
        await WriteAsync(repository, "nonl.txt", "no newline changed"u8.ToArray());
        await WriteAsync(repository, "bin.dat", [0, 1, 2, 4]);
        await WriteAsync(repository, "tài liệu/ghi chú.md", Encoding.UTF8.GetBytes("xin chào thế giới\n"));
        await _environment.GitAsync(repository, "mv", "big.txt", "moved.txt");
        await WriteAsync(
            repository,
            "moved.txt",
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 30).Select(i => i == 15 ? "fifteen\n" : $"{i}\n")))
        );
        await _environment.GitAsync(repository, "rm", "-q", "gone.txt");
        await WriteAsync(repository, "new.txt", "fresh\n"u8.ToArray());
        await _environment.GitAsync(repository, "add", "-A");
        // After the add: where core.fileMode is true (Linux, macOS), "add -A" restores the mode of the file on disk.
        await _environment.GitAsync(repository, "update-index", "--chmod=+x", "mode.sh");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "change everything");
        return repository;
    }

    private static FileDiff Find(IReadOnlyList<FileDiff> files, string path) =>
        Assert.Single(files, file => (file.NewPath ?? file.OldPath) == path);

    [Fact]
    public async Task A_commit_diff_reports_every_kind_of_change()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);

        Assert.Equal(9, files.Count);
        Assert.Equal(
            new[] { "line1", "line2", "line2 changed", "line3", "line4" },
            Find(files, "file with space.txt").Hunks[0].Lines.Select(line => line.Text)
        );
        Assert.Equal(new[] { "x\r", "y\r", "Y\r" }, Find(files, "crlf.txt").Hunks[0].Lines.Select(line => line.Text));
        Assert.Equal(
            new[] { DiffLineKind.Deleted, DiffLineKind.NoNewlineMarker, DiffLineKind.Added, DiffLineKind.NoNewlineMarker },
            Find(files, "nonl.txt").Hunks[0].Lines.Select(line => line.Kind)
        );
        Assert.True(Find(files, "bin.dat").IsBinary);
        Assert.Empty(Find(files, "bin.dat").Hunks);
        Assert.Equal("xin chào thế giới", Find(files, "tài liệu/ghi chú.md").Hunks[0].Lines[^1].Text);
        var moved = Find(files, "moved.txt");
        Assert.Equal((ChangeKind.Renamed, "big.txt"), (moved.Kind, moved.OldPath));
        Assert.True(moved.Similarity is > 50 and < 100, $"similarity {moved.Similarity}");
        Assert.Equal(("100644", "100755"), (Find(files, "mode.sh").OldMode, Find(files, "mode.sh").NewMode));
        Assert.Equal((ChangeKind.Deleted, null), (Find(files, "gone.txt").Kind, Find(files, "gone.txt").NewPath));
        Assert.Equal((ChangeKind.Added, null), (Find(files, "new.txt").Kind, Find(files, "new.txt").OldPath));
    }

    [Fact]
    public async Task A_single_file_diff_keeps_rename_detection()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        var moved = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "moved.txt", Defaults);
        var gone = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "gone.txt", Defaults);

        Assert.NotNull(moved);
        Assert.Equal((ChangeKind.Renamed, "big.txt", "moved.txt"), (moved.Kind, moved.OldPath, moved.NewPath));
        var hunk = Assert.Single(moved.Hunks);
        Assert.Contains(new DiffLine(DiffLineKind.Deleted, 15, null, "15"), hunk.Lines);
        Assert.Contains(new DiffLine(DiffLineKind.Added, null, 15, "fifteen"), hunk.Lines);
        Assert.NotNull(gone);
        Assert.Equal((ChangeKind.Deleted, "gone.txt", null), (gone.Kind, gone.OldPath, gone.NewPath));
    }

    [Fact]
    public async Task A_path_the_commit_did_not_touch_has_no_diff()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        Assert.Null(await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "nonexistent.txt", Defaults));
        Assert.Null(await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "a/new.txt", Defaults));
    }

    [Fact]
    public async Task A_single_file_diff_finds_a_rename_by_its_old_path()
    {
        var (layout, commit) = await CommitAsync(await BuildChangesAsync());

        var renamed = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "big.txt", Defaults);

        Assert.NotNull(renamed);
        Assert.Equal((ChangeKind.Renamed, "big.txt", "moved.txt"), (renamed.Kind, renamed.OldPath, renamed.NewPath));
        Assert.Contains(new DiffLine(DiffLineKind.Added, null, 15, "fifteen"), Assert.Single(renamed.Hunks).Lines);
    }

    [Fact]
    public async Task A_root_commit_is_diffed_against_the_empty_tree()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "hello\n", "root");
        var (layout, commit) = await CommitAsync(repository);

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);
        var single = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "a.txt", Defaults);

        var file = Assert.Single(files);
        Assert.Equal((ChangeKind.Added, null, "a.txt"), (file.Kind, file.OldPath, file.NewPath));
        Assert.Equal(new[] { new DiffLine(DiffLineKind.Added, null, 1, "hello") }, file.Hunks[0].Lines);
        Assert.Equal(ChangeKind.Added, single?.Kind);
    }

    [Fact]
    public async Task Context_lines_and_whitespace_options_reach_git()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var numbers = string.Concat(Enumerable.Range(1, 20).Select(i => $"{i}\n"));
        await _environment.CommitFileAsync(repository, "n.txt", numbers, "numbers");
        await _environment.CommitFileAsync(repository, "n.txt", numbers.Replace("10\n", "ten\n"), "ten");
        await _environment.CommitFileAsync(repository, "w.txt", "a b\n", "spaces");
        await _environment.CommitFileAsync(repository, "w.txt", "a   b\n", "more spaces");
        var (layout, ten) = await CommitAsync(repository, "HEAD~2");
        var (_, spaces) = await CommitAsync(repository, "HEAD");

        var tight = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            ten,
            "n.txt",
            new DiffOptions { ContextLines = 0 }
        );
        var ignored = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            spaces,
            "w.txt",
            new DiffOptions { IgnoreWhitespace = true }
        );
        var shown = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, spaces, "w.txt", Defaults);

        Assert.Equal("@@ -10 +10 @@", Assert.Single(tight!.Hunks).Header);
        Assert.Equal(2, tight.Hunks[0].Lines.Count);
        Assert.NotNull(ignored);
        Assert.Equal((ChangeKind.Modified, "w.txt", "w.txt"), (ignored.Kind, ignored.OldPath, ignored.NewPath));
        Assert.Empty(ignored.Hunks);
        Assert.Single(shown!.Hunks);
    }

    [Fact]
    public async Task A_large_file_is_truncated_at_the_line_limit()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "large.txt",
            string.Concat(Enumerable.Range(1, 100).Select(i => $"{i}\n")),
            "large"
        );
        var (layout, commit) = await CommitAsync(repository);

        var limited = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            commit,
            "large.txt",
            new DiffOptions { MaxLines = 50 }
        );
        var full = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            commit,
            "large.txt",
            new DiffOptions { MaxLines = int.MaxValue }
        );

        Assert.True(limited!.IsTruncated);
        Assert.Empty(limited.Hunks);
        Assert.False(full!.IsTruncated);
        Assert.Equal(100, full.Hunks[0].Lines.Count);
    }

    [Fact]
    public async Task Type_changes_and_submodules_are_read()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "f.txt", "hello\n", "file");
        var hash = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"])
            {
                IsRead = false,
                StandardInput = "target"u8.ToArray(),
            }
        );
        var target = hash.OutputText.Trim();
        await _environment.GitAsync(repository, "rm", "-q", "--cached", "f.txt");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"120000,{target},f.txt");
        await _environment.GitAsync(repository, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "symlink and submodule");
        var (layout, commit) = await CommitAsync(repository);

        var files = await GitDiff.ReadCommitAsync(_environment.Runner, layout, commit, Defaults);
        var single = await GitDiff.ReadCommitFileAsync(_environment.Runner, layout, commit, "f.txt", Defaults);

        var typeChange = Find(files, "f.txt");
        Assert.Equal((ChangeKind.TypeChanged, "100644", "120000"), (typeChange.Kind, typeChange.OldMode, typeChange.NewMode));
        Assert.Equal(ChangeKind.TypeChanged, single?.Kind);
        var submodule = Find(files, "mod");
        Assert.Equal((ChangeKind.Added, "160000"), (submodule.Kind, submodule.NewMode));
        Assert.StartsWith("Subproject commit ", submodule.Hunks[0].Lines[0].Text);
    }

    [Fact]
    public async Task A_range_diff_compares_two_revisions()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "a.txt", "2\n", "two");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "three");
        var (layout, _) = await CommitAsync(repository);

        var files = await GitDiff.ReadRangeAsync(_environment.Runner, layout, "HEAD~2", "HEAD", Defaults);

        Assert.Equal(new[] { "a.txt", "b.txt" }, files.Select(file => file.NewPath));
        Assert.Equal(new[] { "1", "2" }, files[0].Hunks[0].Lines.Select(line => line.Text));
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitDiff.ReadRangeAsync(_environment.Runner, layout, "no-such-ref", "HEAD", Defaults)
        );
    }

    [Fact]
    public async Task A_range_diff_rejects_a_second_argument_that_only_names_a_path()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "docs/a.txt", "1\n", "one");
        await _environment.CommitFileAsync(repository, "docs/a.txt", "2\n", "two");
        var (layout, _) = await CommitAsync(repository);

        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitDiff.ReadRangeAsync(_environment.Runner, layout, "HEAD~1", "docs", Defaults)
        );
    }

    private sealed class RecordingObserver : IGitRunObserver
    {
        public List<GitRunCompleted> Completed { get; } = [];

        public void OnStarted(GitRunStarted run) { }

        public void OnCompleted(GitRunCompleted run)
        {
            lock (Completed)
                Completed.Add(run);
        }
    }

    // A patch four times MaxBytes, read with MaxBytes, stops after one more chunk, comes back truncated, and git is
    // killed. The acceptance tests read a 50 MB work-tree patch the same way.
    [Fact]
    public async Task A_patch_past_the_byte_limit_stops_git_one_chunk_later()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var content = new byte[4 * 1024 * 1024];
        for (var i = 0; i < content.Length; i++)
            content[i] = i % 100 == 99 ? (byte)'\n' : (byte)'x';
        await WriteAsync(repository, "huge.txt", content);
        await _environment.GitAsync(repository, "add", "huge.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "huge");
        var (layout, commit) = await CommitAsync(repository);
        var observer = new RecordingObserver();
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = _environment.Runner.Options.Isolation, Observer = observer }
        );
        var options = new DiffOptions { MaxLines = int.MaxValue, MaxBytes = 1_048_576 };
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        var diff = await GitDiff
            .ReadCommitFileAsync(runner, layout, commit, "huge.txt", options)
            .WaitAsync(TimeSpan.FromSeconds(60));

        Assert.NotNull(diff);
        Assert.Equal((ChangeKind.Added, "huge.txt", true), (diff.Kind, diff.NewPath, diff.IsTruncated));
        Assert.Empty(diff.Hunks);
        var run = Assert.Single(runs);
        Assert.True(run.IsTruncated);
        Assert.InRange(run.StandardOutputBytesRead, options.MaxBytes + 1L, options.MaxBytes + (long)GitRunner.StreamChunkBytes);
        var completed = Assert.Single(observer.Completed, item => item.OperationId == run.OperationId);
        Assert.True(completed.Cancelled);
        Assert.Null(completed.ExitCode);
    }

    [Fact]
    public async Task A_work_tree_patch_past_the_line_limit_is_stopped_and_read_truncated()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "grow.txt", "", "empty");
        await WriteAsync(
            repository,
            "grow.txt",
            Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 200_000).Select(i => $"{i}\n")))
        );
        var (layout, _) = await CommitAsync(repository);
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        var diff = await GitDiff.ReadWorkTreeAsync(
            _environment.Runner,
            layout,
            "grow.txt",
            false,
            new DiffOptions { MaxLines = 100 }
        );

        Assert.NotNull(diff);
        Assert.Equal((ChangeKind.Modified, "grow.txt", true), (diff.Kind, diff.NewPath, diff.IsTruncated));
        Assert.Empty(diff.Hunks);
        Assert.True(Assert.Single(runs).IsTruncated);
    }

    // The first half of a type change (the old file's deletion) spans several chunks and passes the limit, so git is
    // stopped before it writes the symlink half; the change from the name-status listing still names the kind.
    [Fact]
    public async Task A_type_change_stopped_in_its_first_half_keeps_its_kind_and_paths()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(
            repository,
            "f.txt",
            string.Concat(Enumerable.Range(1, 100_000).Select(i => $"line {i}\n")),
            "file"
        );
        var hash = await _environment.Runner.RunAsync(
            new GitInvocation(repository, ["hash-object", "-w", "--stdin"])
            {
                IsRead = false,
                StandardInput = "target"u8.ToArray(),
            }
        );
        await _environment.GitAsync(repository, "rm", "-q", "--cached", "f.txt");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"120000,{hash.OutputText.Trim()},f.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "symlink");
        var (layout, commit) = await CommitAsync(repository);
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        var diff = await GitDiff.ReadCommitFileAsync(
            _environment.Runner,
            layout,
            commit,
            "f.txt",
            new DiffOptions { MaxLines = 50_000 }
        );

        Assert.NotNull(diff);
        Assert.Equal((ChangeKind.TypeChanged, "f.txt", "f.txt", true), (diff.Kind, diff.OldPath, diff.NewPath, diff.IsTruncated));
        // Only the deletion half was read, so the new mode is unknown.
        Assert.Equal(("100644", (string?)null), (diff.OldMode, diff.NewMode));
        Assert.Empty(diff.Hunks);
        var run = Assert.Single(runs);
        Assert.True(run.IsTruncated);
        Assert.True(run.StandardOutputBytesRead > GitRunner.StreamChunkBytes, $"read {run.StandardOutputBytesRead} bytes");
        Assert.True(run.StandardOutputBytesRead < 1_000_000, $"read {run.StandardOutputBytesRead} bytes");
    }

    public void Dispose() => _environment.Dispose();
}
