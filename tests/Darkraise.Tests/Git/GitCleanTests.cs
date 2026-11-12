using Darkraise.Git.Cleaning;
using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Staging;

namespace Darkraise.Tests.Git;

public sealed class GitCleanTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    // Tracked: .gitignore, t.txt. Untracked: "u 1.txt", "việt.txt", newdir/sub/n.txt, mixed/m.txt. Ignored: x.log,
    // build/b.bin, mixed/a.o, newdir/sub/trace.log. A nested repository: nested/.
    private async Task<(string Repository, RepositoryLayout Layout)> BuildAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, ".gitignore", "*.log\nbuild/\nmixed/*.o\n", "ignore");
        await _environment.CommitFileAsync(repository, "t.txt", "tracked\n", "tracked");
        foreach (
            var path in new[]
            {
                "u 1.txt",
                "việt.txt",
                "x.log",
                "newdir/sub/n.txt",
                "build/b.bin",
                "mixed/a.o",
                "mixed/m.txt",
                "newdir/sub/trace.log",
            }
        )
        {
            var file = Path.Combine(repository, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(file, path);
        }
        var nested = await _environment.InitRepositoryAsync(Path.Combine("repo", "nested"));
        await File.WriteAllTextAsync(Path.Combine(nested, "r.txt"), "r");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout);
    }

    [Fact]
    public async Task Preview_lists_files_directories_and_ignored_entries_on_request()
    {
        var (_, layout) = await BuildAsync();

        var files = await GitClean.PreviewAsync(_environment.Runner, layout, false, false);
        var directories = await GitClean.PreviewAsync(_environment.Runner, layout, true, false);
        var everything = await GitClean.PreviewAsync(_environment.Runner, layout, true, true);
        var ignoredFiles = await GitClean.PreviewAsync(_environment.Runner, layout, false, true);

        Assert.Equal(new[] { "u 1.txt", "việt.txt" }, files);
        // newdir/ holds an ignored file, so only its untracked file is listed.
        Assert.Equal(new[] { "mixed/m.txt", "newdir/sub/n.txt", "u 1.txt", "việt.txt" }, directories);
        Assert.Equal(new[] { "build/", "mixed/", "newdir/", "u 1.txt", "việt.txt", "x.log" }, everything);
        Assert.Equal(new[] { "u 1.txt", "việt.txt", "x.log" }, ignoredFiles);
    }

    [Fact]
    public async Task Clean_removes_exactly_the_previewed_entries()
    {
        var (repository, layout) = await BuildAsync();
        var preview = await GitClean.PreviewAsync(_environment.Runner, layout, true, false);

        var cleaned = await GitClean.CleanAsync(_environment.Runner, layout, preview);

        Assert.True(cleaned.Success, cleaned.Run.StandardError);
        Assert.Empty(await GitClean.PreviewAsync(_environment.Runner, layout, true, false));
        Assert.False(File.Exists(Path.Combine(repository, "newdir", "sub", "n.txt")));
        Assert.False(File.Exists(Path.Combine(repository, "mixed", "m.txt")));
        foreach (var kept in new[] { "x.log", "build/b.bin", "mixed/a.o", "newdir/sub/trace.log", "nested/r.txt", "t.txt" })
            Assert.True(File.Exists(Path.Combine(repository, kept)), kept);
    }

    [Fact]
    public async Task Ignored_entries_go_when_named_but_tracked_files_and_nested_repositories_stay()
    {
        var (repository, layout) = await BuildAsync();

        var cleaned = await GitClean.CleanAsync(_environment.Runner, layout, ["x.log", "build/", "t.txt", "nested/"]);

        Assert.True(cleaned.Success, cleaned.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "x.log")));
        Assert.False(Directory.Exists(Path.Combine(repository, "build")));
        Assert.True(File.Exists(Path.Combine(repository, "t.txt")));
        Assert.True(File.Exists(Path.Combine(repository, "nested", "r.txt")));
        Assert.True(File.Exists(Path.Combine(repository, "mixed", "a.o")));
    }

    [Fact]
    public async Task A_long_list_is_cleaned_in_several_runs()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "t.txt", "tracked\n", "tracked");
        for (var i = 0; i < 150; i++)
            await File.WriteAllTextAsync(Path.Combine(repository, $"file {i:000}.txt"), "x");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        var preview = await GitClean.PreviewAsync(_environment.Runner, open.Layout, false, false);
        Assert.Equal(150, preview.Count);

        var cleaned = await GitClean.CleanAsync(_environment.Runner, open.Layout, preview);

        Assert.True(cleaned.Success, cleaned.Run.StandardError);
        Assert.Empty(await GitClean.PreviewAsync(_environment.Runner, open.Layout, false, false));
        await Assert.ThrowsAsync<ArgumentException>(() => GitClean.CleanAsync(_environment.Runner, open.Layout, []));
    }

    [Fact]
    public async Task Paths_git_would_read_as_the_work_tree_root_are_rejected_before_git_runs()
    {
        var (repository, layout) = await BuildAsync();
        var before = await GitClean.PreviewAsync(_environment.Runner, layout, true, true);
        List<string> rejected = [".", "./", "..", "newdir/..", "newdir/.", "newdir//sub", "/u 1.txt", repository];
        if (OperatingSystem.IsWindows())
            rejected.AddRange(["C:", @"newdir\..", @"\u 1.txt"]);

        foreach (var path in rejected)
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                GitClean.CleanAsync(_environment.Runner, layout, ["u 1.txt", path])
            );
        }

        Assert.Equal(before, await GitClean.PreviewAsync(_environment.Runner, layout, true, true));
    }

    [Fact]
    public void Quoted_paths_are_unquoted_and_skipped_repositories_are_not_removals()
    {
        var paths = GitClean.ParsePreview(
            "Would remove a.txt\nWould remove \"tab\\there.txt\"\nWould skip repository nested/\nWould remove dir/\n"
        );

        Assert.Equal(new[] { "a.txt", "tab\there.txt", "dir/" }, paths);
    }

    [Fact]
    public async Task A_path_with_glob_characters_cleans_only_that_file()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "t.txt", "tracked\n", "tracked");
        await File.WriteAllTextAsync(Path.Combine(repository, "a.txt"), "plain");
        await File.WriteAllTextAsync(Path.Combine(repository, "[a].txt"), "bracketed");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);

        var cleaned = await GitClean.CleanAsync(_environment.Runner, open.Layout, ["[a].txt"]);

        Assert.True(cleaned.Success, cleaned.Run.StandardError);
        Assert.False(File.Exists(Path.Combine(repository, "[a].txt")));
        Assert.True(File.Exists(Path.Combine(repository, "a.txt")));
    }

    [Fact]
    public void A_long_path_list_is_split_into_batches_within_the_inline_limit()
    {
        var paths = Enumerable.Range(0, 150).Select(i => $"file {i:000}.txt").ToList();

        var batches = GitStaging.InlinePathspecs(paths).ToList();

        Assert.Equal((paths.Count + PathspecArguments.InlineLimit - 1) / PathspecArguments.InlineLimit, batches.Count);
        Assert.All(
            batches,
            batch =>
            {
                Assert.Equal("--", batch[0]);
                Assert.InRange(batch.Count - 1, 1, PathspecArguments.InlineLimit);
            }
        );
        Assert.Equal(paths.Select(path => ":(literal)" + path), batches.SelectMany(batch => batch.Skip(1)));
    }

    public void Dispose() => _environment.Dispose();
}
