using System.Formats.Tar;
using System.IO.Compression;
using Darkraise.Git.Archiving;
using Darkraise.Git.Errors;
using Darkraise.Git.Layout;

namespace Darkraise.Tests.Git;

public sealed class GitArchiveTests : IDisposable
{
    private readonly GitTestEnvironment _environment = new();

    private async Task<(string Repository, RepositoryLayout Layout, string First)> BuildAsync()
    {
        var repository = await _environment.InitRepositoryAsync("repo");
        var first = await _environment.CommitFileAsync(repository, "a.txt", "one\n", "first");
        await _environment.CommitFileAsync(repository, "docs/b.txt", "bé\n", "second");
        var open = await RepositoryLocator.OpenAsync(_environment.Runner, repository);
        Assert.True(open.Success, open.Message);
        return (repository, open.Layout, first);
    }

    [Fact]
    public async Task A_zip_holds_the_revisions_files()
    {
        var (_, layout, first) = await BuildAsync();
        var head = Path.Combine(_environment.Root, "out", "head.zip");
        var old = Path.Combine(_environment.Root, "out", "first.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(head)!);

        var created = await GitArchive.CreateAsync(_environment.Runner, layout, "HEAD", head, "zip");
        var older = await GitArchive.CreateAsync(_environment.Runner, layout, first, old, "zip");

        Assert.True(created.Success, created.Run.StandardError);
        Assert.True(older.Success, older.Run.StandardError);
        using (var zip = ZipFile.OpenRead(head))
        {
            Assert.Equal(
                new[] { "a.txt", "docs/b.txt" },
                zip.Entries.Where(entry => entry.Length > 0).Select(entry => entry.FullName).Order()
            );
            using var reader = new StreamReader(zip.GetEntry("docs/b.txt")!.Open());
            Assert.Equal("bé\n", await reader.ReadToEndAsync());
        }
        using (var zip = ZipFile.OpenRead(old))
            Assert.Equal(new[] { "a.txt" }, zip.Entries.Select(entry => entry.FullName));
    }

    [Fact]
    public async Task A_tar_gz_with_a_relative_path_lands_beside_the_work_tree_files()
    {
        var (repository, layout, _) = await BuildAsync();

        var created = await GitArchive.CreateAsync(_environment.Runner, layout, "main", "snap shot.tar.gz", "tar.gz");

        Assert.True(created.Success, created.Run.StandardError);
        var names = new List<string>();
        await using (var file = File.OpenRead(Path.Combine(repository, "snap shot.tar.gz")))
        await using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        {
            var reader = new TarReader(gzip);
            while (await reader.GetNextEntryAsync() is { } entry)
            {
                if (entry.EntryType is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                    names.Add(entry.Name);
            }
        }
        Assert.Equal(new[] { "a.txt", "docs/b.txt" }, names);
    }

    [Fact]
    public async Task A_failed_archive_leaves_an_existing_file_untouched_and_no_file_behind()
    {
        var (_, layout, _) = await BuildAsync();
        var folder = _environment.CreateDirectory("out");
        var output = Path.Combine(folder, "missing.zip");
        var existing = Path.Combine(folder, "existing.zip");
        await File.WriteAllTextAsync(existing, "keep");

        var failed = await GitArchive.CreateAsync(_environment.Runner, layout, "no-such-ref", output, "zip");
        var notOverwritten = await GitArchive.CreateAsync(_environment.Runner, layout, "no-such-ref", existing, "zip");

        Assert.Equal(GitErrorKind.Unknown, failed.Error);
        Assert.Contains("not a valid object name", failed.Run.StandardError);
        Assert.False(notOverwritten.Success);
        Assert.Equal("keep", await File.ReadAllTextAsync(existing));
        Assert.Equal(new[] { existing }, Directory.GetFiles(folder));

        var replaced = await GitArchive.CreateAsync(_environment.Runner, layout, "HEAD", existing, "zip");

        Assert.True(replaced.Success, replaced.Run.StandardError);
        using (var zip = ZipFile.OpenRead(existing))
            Assert.Contains(zip.Entries, entry => entry.FullName == "a.txt");
        Assert.Equal(new[] { existing }, Directory.GetFiles(folder));
    }

    [Fact]
    public async Task An_archive_that_cannot_be_moved_into_place_is_a_failed_result()
    {
        var (_, layout, _) = await BuildAsync();
        var folder = _environment.CreateDirectory("out");
        var occupied = _environment.CreateDirectory(Path.Combine("out", "taken.zip"));

        var failed = await GitArchive.CreateAsync(_environment.Runner, layout, "HEAD", occupied, "zip");

        Assert.Equal((false, GitErrorKind.Unknown), (failed.Success, failed.Error));
        Assert.Contains(occupied, failed.Run.StandardError, StringComparison.Ordinal);
        Assert.True(Directory.Exists(occupied));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task An_unknown_format_is_rejected_before_git_runs()
    {
        var (_, layout, _) = await BuildAsync();
        var output = Path.Combine(_environment.Root, "x.7z");

        await Assert.ThrowsAsync<ArgumentException>(() =>
            GitArchive.CreateAsync(_environment.Runner, layout, "HEAD", output, "7z")
        );

        Assert.False(File.Exists(output));
    }

    public void Dispose() => _environment.Dispose();
}
