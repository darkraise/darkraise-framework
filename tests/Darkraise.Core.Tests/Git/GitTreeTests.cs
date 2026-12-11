using Darkraise.Git.Execution;
using Darkraise.Git.Layout;
using Darkraise.Git.Trees;

namespace Darkraise.Tests.Git;

public sealed class GitTreeTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<RepositoryLayout> LayoutAsync(string path)
    {
        var result = await RepositoryLocator.OpenAsync(_environment.Runner, path);
        Assert.True(result.Success, result.Message);
        return result.Layout;
    }

    private async Task<string> BuildTreeAsync()
    {
        var library = await _environment.InitRepositoryAsync("library");
        await _environment.CommitFileAsync(library, "lib.txt", "lib", "library");
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "12345", "a");
        await _environment.CommitFileAsync(repository, "dir a/one.txt", "1", "one");
        await _environment.CommitFileAsync(repository, "dir a/inner/two.txt", "22", "two");
        await _environment.CommitFileAsync(repository, "tài liệu/ghi chú.md", "xin chào", "vi");
        await _environment.GitAsync(repository, "submodule", "add", "-q", library, "mod");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "submodule");
        return repository;
    }

    [Fact]
    public async Task The_root_lists_blobs_trees_and_submodules()
    {
        var repository = await BuildTreeAsync();
        var layout = await LayoutAsync(repository);

        var entries = await GitTree.ListAsync(_environment.Runner, layout, "HEAD");

        Assert.Equal(new[] { ".gitmodules", "a.txt", "dir a", "mod", "tài liệu" }, entries.Select(entry => entry.Path));
        var file = entries[1];
        Assert.Equal(("100644", GitObjectKind.Blob, 5L), (file.Mode, file.Kind, file.Size));
        Assert.Equal(await _environment.GitAsync(repository, "rev-parse", "HEAD:a.txt"), file.Sha);
        Assert.Equal(("040000", GitObjectKind.Tree, (long?)null), (entries[2].Mode, entries[2].Kind, entries[2].Size));
        Assert.Equal(("160000", GitObjectKind.Commit, (long?)null), (entries[3].Mode, entries[3].Kind, entries[3].Size));
    }

    [Fact]
    public async Task A_directory_lists_its_entries_with_full_paths()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var direct = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a");
        var slashed = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a/");
        var unicode = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "tài liệu");

        Assert.Equal(new[] { "dir a/inner", "dir a/one.txt" }, direct.Select(entry => entry.Path));
        Assert.Equal(direct, slashed);
        Assert.Equal(new[] { "tài liệu/ghi chú.md" }, unicode.Select(entry => entry.Path));
    }

    [Fact]
    public async Task Recursive_listing_returns_files_only()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var all = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", recursive: true);
        var under = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a", recursive: true);

        Assert.Equal(
            new[] { ".gitmodules", "a.txt", "dir a/inner/two.txt", "dir a/one.txt", "mod", "tài liệu/ghi chú.md" },
            all.Select(entry => entry.Path)
        );
        Assert.Equal(new[] { "dir a/inner/two.txt", "dir a/one.txt" }, under.Select(entry => entry.Path));
    }

    [Fact]
    public async Task An_older_revision_and_a_missing_directory_are_handled()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var old = await GitTree.ListAsync(_environment.Runner, layout, "HEAD~4");
        var missing = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "no-such-dir");

        Assert.Equal(new[] { "a.txt" }, old.Select(entry => entry.Path));
        Assert.Empty(missing);
        await Assert.ThrowsAsync<GitCommandException>(() => GitTree.ListAsync(_environment.Runner, layout, "no-such-ref"));
    }

    [Fact]
    public async Task Blobs_are_returned_byte_for_byte()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        byte[] binary = [0, 1, 2, 0xFF, 13, 10];
        await File.WriteAllBytesAsync(Path.Combine(repository, "bin.dat"), binary);
        await File.WriteAllTextAsync(Path.Combine(repository, "crlf.txt"), "x\r\ny\r\n");
        await _environment.GitAsync(repository, "add", "-A");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "files");
        await _environment.CommitFileAsync(repository, "crlf.txt", "changed", "change");
        var layout = await LayoutAsync(repository);

        Assert.Equal(binary, await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "bin.dat"));
        Assert.Equal("x\r\ny\r\n"u8.ToArray(), await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD~1", "crlf.txt"));
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "missing.txt")
        );
    }

    private async Task<(RepositoryLayout Layout, byte[] Blob)> BigBlobAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var blob = new byte[300000];
        new Random(11).NextBytes(blob);
        await File.WriteAllBytesAsync(Path.Combine(repository, "big.bin"), blob);
        await _environment.GitAsync(repository, "add", "--", "big.bin");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "big");
        return (await LayoutAsync(repository), blob);
    }

    [Theory]
    [InlineData(100L, null, 100, true)]
    [InlineData(300000L, null, 300000, false)]
    [InlineData(400000L, 300000L, 300000, false)]
    public async Task A_preview_reads_at_most_the_cap(long cap, long? hint, int length, bool truncated)
    {
        var (layout, blob) = await BigBlobAsync();

        var preview = await GitTree.ReadBlobPreviewAsync(_environment.Runner, layout, "HEAD", "big.bin", cap, hint);

        Assert.Equal(blob[..length], preview.Bytes);
        Assert.Equal(truncated, preview.IsTruncated);
    }

    [Fact]
    public async Task The_hinted_overload_returns_the_whole_blob_and_previews_report_failures()
    {
        var (layout, blob) = await BigBlobAsync();
        var runner = _environment.Runner;

        Assert.Equal(blob, await GitTree.ReadBlobAsync(runner, layout, "HEAD", "big.bin", 1000L, CancellationToken.None));
        Assert.Equal(blob, await GitTree.ReadBlobAsync(runner, layout, "HEAD", "big.bin", default));
        var negative = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            GitTree.ReadBlobPreviewAsync(runner, layout, "HEAD", "big.bin", -1)
        );
        Assert.Equal("maxBytes", negative.ParamName);
        await Assert.ThrowsAsync<GitCommandException>(() =>
            GitTree.ReadBlobPreviewAsync(runner, layout, "HEAD", "missing.bin", 100)
        );
    }

    // git refuses ref names that start with '-', so only a caller's mistake gets here; git must still not take it for
    // an option (exit code 129 and a usage text).
    [Fact]
    public async Task A_revision_that_looks_like_an_option_is_read_as_a_revision()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "a.txt", "a", "a");
        var layout = await LayoutAsync(repository);

        var error = await Assert.ThrowsAsync<GitCommandException>(() =>
            GitTree.ReadBlobAsync(_environment.Runner, layout, "-p", "a.txt")
        );

        Assert.Equal(128, error.Result.ExitCode);
        Assert.DoesNotContain("usage:", error.Result.StandardError, StringComparison.Ordinal);
    }

    [Fact]
    public void A_backslash_is_refused_only_where_it_is_a_native_separator()
    {
        var refused = Assert.Throws<ArgumentException>(() =>
            GitTree.RejectNativeSeparator("dir a\\one.txt", "path", isWindows: true)
        );
        GitTree.RejectNativeSeparator("back\\slash.txt", "path", isWindows: false);
        GitTree.RejectNativeSeparator("dir a/one.txt", "path", isWindows: true);

        Assert.Equal("path", refused.ParamName);
    }

    [Fact]
    public async Task A_backslash_is_refused_on_windows_and_kept_as_a_name_character_elsewhere()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        await _environment.CommitFileAsync(repository, "dir a/one.txt", "1", "one");
        var layout = await LayoutAsync(repository);

        if (OperatingSystem.IsWindows())
        {
            var list = await Assert.ThrowsAsync<ArgumentException>(() =>
                GitTree.ListAsync(_environment.Runner, layout, "HEAD", "dir a\\")
            );
            var blob = await Assert.ThrowsAsync<ArgumentException>(() =>
                GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "dir a\\one.txt")
            );
            Assert.Equal(("path", "path"), (list.ParamName, blob.ParamName));
            return;
        }

        await _environment.CommitFileAsync(repository, "back\\slash.txt", "kept", "backslash");
        Assert.Equal("kept"u8.ToArray(), await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "back\\slash.txt"));
        Assert.Contains(
            "back\\slash.txt",
            (await GitTree.ListAsync(_environment.Runner, layout, "HEAD")).Select(entry => entry.Path)
        );
    }

    [Fact]
    public void Records_parse_mode_kind_sha_size_and_a_path_with_a_tab()
    {
        var entries = GitTree.Parse(
            "100644 blob bca70f35318f31dd1d1d1d2d2e64c19b880899ff       2\tnew\tname.txt\0040000 tree c5486ad88cd1e112deacc4bffa778c3e6868a3e4       -\tdir a\0"u8
        );

        Assert.Equal(
            new[]
            {
                new TreeEntry("100644", GitObjectKind.Blob, "bca70f35318f31dd1d1d1d2d2e64c19b880899ff", "new\tname.txt", 2),
                new TreeEntry("040000", GitObjectKind.Tree, "c5486ad88cd1e112deacc4bffa778c3e6868a3e4", "dir a", null),
            },
            entries
        );
    }

    [Fact]
    public async Task A_folder_name_starting_with_a_colon_is_not_read_as_pathspec_magic()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var blob = await _environment.GitAsync(repository, "hash-object", "-w", "--stdin", "--path=x");
        // Without this, git on Windows refuses a colon in a path as a possible NTFS stream name.
        await _environment.GitAsync(repository, "config", "core.protectNTFS", "false");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"100644,{blob},:sub/f.txt");
        await _environment.GitAsync(repository, "update-index", "--add", "--cacheinfo", $"100644,{blob},sub/g.txt");
        await _environment.GitAsync(repository, "commit", "-q", "-m", "colon");
        var layout = await LayoutAsync(repository);

        var entries = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", ":sub");

        Assert.Equal(new[] { ":sub/f.txt" }, entries.Select(entry => entry.Path));
    }

    [Fact]
    public async Task A_file_path_lists_nothing_because_only_a_directory_has_entries()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var entries = await GitTree.ListAsync(_environment.Runner, layout, "HEAD", "a.txt");

        Assert.Empty(entries);
    }

    [Fact]
    public async Task A_nested_blob_is_read_by_its_full_path()
    {
        var layout = await LayoutAsync(await BuildTreeAsync());

        var content = await GitTree.ReadBlobAsync(_environment.Runner, layout, "HEAD", "dir a/inner/two.txt");

        Assert.Equal("22"u8.ToArray(), content);
    }

    public void Dispose() => _environment.Dispose();
}
