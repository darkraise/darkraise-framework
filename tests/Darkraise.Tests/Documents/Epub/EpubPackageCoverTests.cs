using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubPackageCoverTests : IDisposable
{
    private static readonly byte[] CoverBytes = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5, 6];
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"darkraise-epub-cover-{Guid.NewGuid():N}");

    public EpubPackageCoverTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task ReadCoverAsync_reads_an_epub_three_cover_image_item()
    {
        var path = WriteEpub(
            "3.0",
            manifest: """<item id="art" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image" />""",
            entries: new() { ["OPS/images/cover.jpg"] = CoverBytes }
        );

        var cover = await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None);

        Assert.NotNull(cover);
        Assert.Equal("images/cover.jpg", cover.Href);
        Assert.Equal("image/jpeg", cover.MediaType);
        Assert.Equal(CoverBytes, cover.Content);
    }

    [Fact]
    public async Task ReadCoverAsync_reads_an_epub_two_meta_cover()
    {
        var path = WriteEpub(
            "2.0",
            manifest: """<item id="cover-id" href="../cover.png" media-type="image/png" />""",
            meta: """<meta name="cover" content="cover-id" />""",
            entries: new() { ["cover.png"] = CoverBytes }
        );

        var cover = await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None);

        Assert.NotNull(cover);
        Assert.Equal("image/png", cover.MediaType);
        Assert.Equal(CoverBytes, cover.Content);
    }

    [Fact]
    public async Task ReadCoverAsync_returns_null_without_a_declared_cover()
    {
        var path = WriteEpub("3.0", manifest: string.Empty, entries: new());

        Assert.Null(await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task ReadCoverAsync_returns_null_when_the_declared_cover_is_missing()
    {
        var path = WriteEpub(
            "3.0",
            manifest: """<item id="art" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image" />""",
            entries: new()
        );

        Assert.Null(await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task ReadCoverAsync_returns_null_for_a_cover_over_the_size_cap()
    {
        var path = WriteEpub(
            "3.0",
            manifest: """<item id="art" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image" />""",
            entries: new() { ["OPS/images/cover.jpg"] = CoverBytes }
        );
        var probe = new EpubPackageProbe(new EpubPackageProbeOptions { MaximumCoverEntryUncompressedBytes = 4 });

        Assert.Null(await probe.ReadCoverAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task ReadCoverAsync_reads_the_cover_of_a_wrapped_epub()
    {
        var inner = WriteEpub(
            "3.0",
            manifest: """<item id="art" href="images/cover.jpg" media-type="image/jpeg" properties="cover-image" />""",
            entries: new() { ["OPS/images/cover.jpg"] = CoverBytes }
        );
        var wrapper = Path.Combine(_directory, $"{Guid.NewGuid():N}-wrapper.zip");
        using (var archive = ZipFile.Open(wrapper, ZipArchiveMode.Create))
            archive.CreateEntryFromFile(inner, "book.epub", CompressionLevel.NoCompression);

        var cover = await new EpubPackageProbe().ReadCoverAsync(wrapper, CancellationToken.None);

        Assert.Equal(CoverBytes, cover?.Content);
    }

    [Fact]
    public async Task ReadCoverAsync_returns_null_for_malformed_opf_or_a_non_zip_file()
    {
        var malformed = WriteEpub("3.0", manifest: "<item", entries: new());
        var notZip = Path.Combine(_directory, "not-a-zip.epub");
        await File.WriteAllTextAsync(notZip, "not a zip archive");

        Assert.Null(await new EpubPackageProbe().ReadCoverAsync(malformed, CancellationToken.None));
        Assert.Null(await new EpubPackageProbe().ReadCoverAsync(notZip, CancellationToken.None));
    }

    [Fact]
    public async Task ReadCoverAsync_lets_a_locked_file_fail_with_an_io_exception()
    {
        var path = WriteEpub("3.0", manifest: string.Empty, entries: new());
        await using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await Assert.ThrowsAnyAsync<IOException>(() => new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None));
    }

    private string WriteEpub(string version, string manifest, Dictionary<string, byte[]> entries, string meta = "")
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.epub");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        WriteText(
            archive,
            "META-INF/container.xml",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0">
              <rootfiles><rootfile full-path="OPS/package.opf" media-type="application/oebps-package+xml" /></rootfiles>
            </container>
            """
        );
        WriteText(
            archive,
            "OPS/package.opf",
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="{version}" unique-identifier="book-id">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:title>Cover test</dc:title>
                <dc:identifier id="book-id">urn:test:cover</dc:identifier>
                {meta}
              </metadata>
              <manifest><item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" />{manifest}</manifest>
              <spine><itemref idref="chapter" /></spine>
            </package>
            """
        );
        foreach (var (name, content) in entries)
        {
            using var stream = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(content);
        }

        return path;
    }

    private static void WriteText(ZipArchive archive, string name, string content)
    {
        using var writer = new StreamWriter(
            archive.CreateEntry(name, CompressionLevel.NoCompression).Open(),
            new UTF8Encoding(false)
        );
        writer.Write(content);
    }
}
