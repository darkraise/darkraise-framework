using System.Text;
using Darkraise.Git.Diff;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Log;

namespace Darkraise.Tests.Git;

public sealed class GitWorkTreeDiffTests : IDisposable
{
    private static readonly DiffOptions Defaults = new();

    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path, GitRunner? runner = null)
    {
        var result = await RepositoryLocator.OpenAsync(runner ?? _environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private static async Task WriteAsync(string repository, string relativePath, string content)
    {
        var file = Path.Combine(repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes(content));
    }

    private static string[] Texts(FileDiff? diff) =>
        diff!.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Text).ToArray();

    private static DiffLineKind[] Kinds(FileDiff? diff) =>
        diff!.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Kind).ToArray();

    private Task<FileDiff?> WorkTreeAsync(RepositoryLayout layout, string path, bool staged, DiffOptions? options = null) =>
        GitDiff.ReadWorkTreeAsync(_environment.Runner, layout, path, staged, options ?? Defaults);

    [Fact]
    public async Task Staged_and_unstaged_changes_of_one_file_are_read_separately()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "b.txt", "one\ntwo\n", "base");
        await WriteAsync(repository, "b.txt", "one\nTWO\n");
        await _environment.GitAsync(repository, "add", "b.txt");
        await WriteAsync(repository, "b.txt", "one\nTWO\nthree\n");
        var layout = await LayoutAsync(repository);

        var staged = await WorkTreeAsync(layout, "b.txt", staged: true);
        var unstaged = await WorkTreeAsync(layout, "b.txt", staged: false);

        Assert.Equal((ChangeKind.Modified, "b.txt", "b.txt"), (staged!.Kind, staged.OldPath, staged.NewPath));
        Assert.Equal(new[] { "one", "two", "TWO" }, Texts(staged));
        Assert.Equal(new[] { "one", "TWO", "three" }, Texts(unstaged));
        Assert.Equal(new[] { DiffLineKind.Context, DiffLineKind.Context, DiffLineKind.Added }, Kinds(unstaged));
    }

    [Fact]
    public async Task A_staged_rename_keeps_its_old_path()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var numbers = string.Concat(Enumerable.Range(1, 20).Select(i => $"{i}\n"));
        await _environment.CommitFileAsync(repository, "old name.txt", numbers, "base");
        Directory.CreateDirectory(Path.Combine(repository, "tài liệu"));
        await _environment.GitAsync(repository, "mv", "old name.txt", "tài liệu/new name.txt");
        await WriteAsync(repository, "tài liệu/new name.txt", numbers.Replace("10\n", "ten\n"));
        await _environment.GitAsync(repository, "add", "-A");
        var layout = await LayoutAsync(repository);

        var diff = await WorkTreeAsync(layout, "tài liệu/new name.txt", staged: true);

        Assert.Equal((ChangeKind.Renamed, "old name.txt", "tài liệu/new name.txt"), (diff!.Kind, diff.OldPath, diff.NewPath));
        Assert.Contains(new DiffLine(DiffLineKind.Added, null, 10, "ten"), diff.Hunks[0].Lines);
    }

    [Fact]
    public async Task A_file_staged_on_an_unborn_branch_is_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "first.txt", "hello\n");
        await _environment.GitAsync(repository, "add", "first.txt");

        var diff = await WorkTreeAsync(await LayoutAsync(repository), "first.txt", staged: true);

        Assert.Equal((ChangeKind.Added, null, "first.txt", "100644"), (diff!.Kind, diff.OldPath, diff.NewPath, diff.NewMode));
        Assert.Equal(new[] { new DiffLine(DiffLineKind.Added, null, 1, "hello") }, diff.Hunks[0].Lines);
    }

    [Fact]
    public async Task An_intent_to_add_file_shows_all_its_lines_as_unstaged()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await WriteAsync(repository, "new.txt", "one\ntwo\n");
        await _environment.GitAsync(repository, "add", "-N", "new.txt");
        var layout = await LayoutAsync(repository);

        var unstaged = await WorkTreeAsync(layout, "new.txt", staged: false);
        var staged = await WorkTreeAsync(layout, "new.txt", staged: true);

        Assert.Equal((ChangeKind.Added, null, "new.txt"), (unstaged!.Kind, unstaged.OldPath, unstaged.NewPath));
        Assert.Equal(new[] { "one", "two" }, Texts(unstaged));
        Assert.Null(staged);
    }

    [Fact]
    public async Task Unchanged_and_conflicted_paths_have_no_diff()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "base\n", "base");
        await _environment.GitAsync(repository, "checkout", "-q", "-b", "topic");
        await _environment.CommitFileAsync(repository, "a.txt", "topic\n", "topic");
        await _environment.GitAsync(repository, "checkout", "-q", "main");
        await _environment.CommitFileAsync(repository, "a.txt", "main\n", "main");
        await _environment.CommitFileAsync(repository, "b.txt", "b\n", "b");
        await _environment.Runner.RunAsync(new GitInvocation(repository, ["merge", "topic"]) { IsRead = false });
        var layout = await LayoutAsync(repository);

        Assert.Null(await WorkTreeAsync(layout, "b.txt", staged: false));
        Assert.Null(await WorkTreeAsync(layout, "b.txt", staged: true));
        Assert.Null(await WorkTreeAsync(layout, "a.txt", staged: false));
        Assert.Null(await WorkTreeAsync(layout, "a.txt", staged: false, new DiffOptions { IgnoreWhitespace = true }));
    }

    [Fact]
    public async Task A_whitespace_only_change_is_hunkless_with_whitespace_ignored_and_a_touched_file_has_no_diff()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "w.txt", "a b\n", "base");
        await _environment.CommitFileAsync(repository, "t.txt", "same\n", "touched");
        await WriteAsync(repository, "w.txt", "a   b\n");
        File.SetLastWriteTimeUtc(Path.Combine(repository, "t.txt"), DateTime.UtcNow.AddMinutes(5));
        var layout = await LayoutAsync(repository);

        var ignored = await WorkTreeAsync(layout, "w.txt", staged: false, new DiffOptions { IgnoreWhitespace = true });
        var shown = await WorkTreeAsync(layout, "w.txt", staged: false);
        var touched = await WorkTreeAsync(layout, "t.txt", staged: false);

        Assert.Equal((ChangeKind.Modified, "w.txt"), (ignored!.Kind, ignored.NewPath));
        Assert.Empty(ignored.Hunks);
        Assert.Single(shown!.Hunks);
        Assert.Null(touched);
    }

    [Fact]
    public async Task The_users_diff_settings_do_not_change_the_patch()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        foreach (
            var setting in new[] { "diff.noprefix=true", "diff.mnemonicPrefix=true", "diff.external=false", "diff.relative=true" }
        )
        {
            var parts = setting.Split('=');
            await _environment.GitAsync(repository, "config", parts[0], parts[1]);
        }
        await WriteAsync(repository, "a.txt", "a\nb\n");
        await _environment.GitAsync(repository, "add", "a.txt");
        await WriteAsync(repository, "a.txt", "a\nb\nc\n");
        await WriteAsync(repository, "u.txt", "u\n");
        var layout = await LayoutAsync(repository);

        var unstaged = await WorkTreeAsync(layout, "a.txt", staged: false);
        var staged = await WorkTreeAsync(layout, "a.txt", staged: true);
        var untracked = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "u.txt", Defaults);

        Assert.Equal(new[] { "a", "b", "c" }, Texts(unstaged));
        Assert.Equal(new[] { "a", "b" }, Texts(staged));
        Assert.Equal(new[] { "u" }, Texts(untracked));
    }

    [Fact]
    public async Task An_untracked_file_reads_as_all_added()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await WriteAsync(repository, "sub dir/tài liệu.txt", "one\ntwo");
        var layout = await LayoutAsync(repository);

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "sub dir/tài liệu.txt", Defaults);

        Assert.NotNull(diff);
        Assert.Equal(
            (ChangeKind.Added, null, "sub dir/tài liệu.txt", "100644"),
            (diff.Kind, diff.OldPath, diff.NewPath, diff.NewMode)
        );
        Assert.Equal(
            new[]
            {
                new DiffLine(DiffLineKind.Added, null, 1, "one"),
                new DiffLine(DiffLineKind.Added, null, 2, "two"),
                new DiffLine(DiffLineKind.NoNewlineMarker, null, null, "No newline at end of file"),
            },
            diff.Hunks[0].Lines
        );
    }

    [Fact]
    public async Task Binary_large_and_missing_untracked_files()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), [0, 1, 2, 3]);
        await WriteAsync(repository, "big.txt", new string('x', 2000));
        var layout = await LayoutAsync(repository);

        var binary = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "bin.dat", Defaults);
        var big = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "big.txt", new DiffOptions { MaxBytes = 1000 });
        var missing = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "missing.txt", Defaults);

        Assert.True(binary!.IsBinary);
        Assert.Empty(binary.Hunks);
        Assert.Equal((true, "big.txt"), (big!.IsTruncated, big.NewPath));
        Assert.Empty(big.Hunks);
        Assert.Null(missing);
    }

    // The byte limit is checked before git runs, so only the line limit can stop an untracked file's read.
    [Fact]
    public async Task An_untracked_file_past_the_line_limit_stops_git_and_reads_truncated()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "base");
        await WriteAsync(repository, "long.txt", string.Concat(Enumerable.Range(1, 200).Select(i => $"{i}\n")));
        var layout = await LayoutAsync(repository);
        var runs = new List<GitRunResult>();
        GitDiff.PatchRunForTest.Value = runs.Add;

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "long.txt", new DiffOptions { MaxLines = 50 });

        Assert.NotNull(diff);
        Assert.Equal((ChangeKind.Added, null, "long.txt", true), (diff.Kind, diff.OldPath, diff.NewPath, diff.IsTruncated));
        Assert.Empty(diff.Hunks);
        Assert.True(Assert.Single(runs).IsTruncated);
    }

    [Fact]
    public async Task A_crlf_work_tree_under_autocrlf_diffs_as_lf()
    {
        var runner = new GitRunner(
            _environment.Runner.Git,
            new GitRunnerOptions { Isolation = new GitIsolation(_environment.Home) { ExtraConfig = ["core.autocrlf=true"] } }
        );
        var repository = await _environment.InitRepositoryAsync("repo");
        await WriteAsync(repository, "f.txt", "l1\r\nl2\r\n");
        await runner.RunAsync(new GitInvocation(repository, ["add", "f.txt"]) { IsRead = false });
        await runner.RunAsync(new GitInvocation(repository, ["commit", "-q", "-m", "base"]) { IsRead = false });
        await WriteAsync(repository, "f.txt", "l1\r\nl2 changed\r\n");
        var layout = await LayoutAsync(repository, runner);

        var diff = await GitDiff.ReadWorkTreeAsync(runner, layout, "f.txt", staged: false, Defaults);

        Assert.Equal(new[] { "l1", "l2", "l2 changed" }, Texts(diff));
    }

    [Fact]
    public async Task An_untracked_read_stays_inside_the_work_tree()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        var outside = Path.Combine(_environment.Root, "outside.txt");
        await File.WriteAllTextAsync(outside, "secret\n");

        Assert.Null(await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "../outside.txt", Defaults));
        Assert.Null(await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, outside, Defaults));
    }

    [Theory]
    [InlineData("parent")]
    [InlineData("absolute")]
    [InlineData("git dir")]
    [InlineData("nested git dir")]
    [InlineData("upper-case git dir")]
    [InlineData("git dir stream")]
    [InlineData("git dir short name")]
    [InlineData("directory link")]
    [InlineData("directory symbolic link")]
    public async Task An_untracked_read_refuses_a_path_that_leaves_the_work_tree(string shape)
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        var outside = _environment.CreateDirectory("outside");
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.txt"), "secret\n");
        if (shape == "directory link")
        {
            Assert.SkipUnless(
                GitTestEnvironment.TryCreateDirectoryLink(Path.Combine(repository, "linked"), outside, out _),
                "A directory link cannot be created here."
            );
        }
        if (shape == "directory symbolic link")
        {
            Assert.SkipUnless(
                GitTestEnvironment.TryCreateDirectoryLink(Path.Combine(repository, "linked"), outside, out _, symbolic: true),
                "A directory symbolic link cannot be created here."
            );
        }
        if (shape == "nested git dir")
            await _environment.InitRepositoryAsync("repo/sub");
        if (shape == "git dir short name")
        {
            Assert.SkipUnless(
                File.Exists(Path.Combine(repository, "GIT~1", "config")),
                "This volume generates no 8.3 short names."
            );
        }
        var path = shape switch
        {
            "parent" => "../outside/secret.txt",
            "absolute" => Path.Combine(outside, "secret.txt"),
            "git dir" => ".git/config",
            "nested git dir" => "sub/.git/config",
            "upper-case git dir" => ".GIT/config",
            "git dir stream" => ".git::$INDEX_ALLOCATION/config",
            "git dir short name" => "GIT~1/config",
            _ => "linked/secret.txt",
        };

        Assert.Null(await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, path, Defaults));
    }

    [Fact]
    public async Task An_untracked_file_link_never_shows_the_file_it_points_to()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        var secret = Path.Combine(_environment.CreateDirectory("outside"), "secret.txt");
        await File.WriteAllTextAsync(secret, "secret\n");
        try
        {
            File.CreateSymbolicLink(Path.Combine(repository, "link.txt"), secret);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links cannot be created here.");
        }

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "link.txt", Defaults);

        var texts = diff?.Hunks.SelectMany(hunk => hunk.Lines).Select(line => line.Text) ?? [];
        Assert.DoesNotContain("secret", texts);
    }

    // The over-limit probe opens the file itself, so a link to a large binary outside the work tree would report on the
    // target's bytes; git is left to show the link instead.
    [Fact]
    public async Task An_untracked_link_to_a_large_binary_is_not_probed()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a\n", "first");
        var layout = await LayoutAsync(repository);
        var secret = Path.Combine(_environment.CreateDirectory("outside"), "secret.bin");
        await File.WriteAllBytesAsync(secret, new byte[100]);
        try
        {
            File.CreateSymbolicLink(Path.Combine(repository, "link.bin"), secret);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links cannot be created here.");
        }

        var diff = await GitDiff.ReadUntrackedAsync(_environment.Runner, layout, "link.bin", new DiffOptions { MaxBytes = 10 });

        Assert.False(diff?.IsBinary ?? false);
    }

    public void Dispose() => _environment.Dispose();
}
