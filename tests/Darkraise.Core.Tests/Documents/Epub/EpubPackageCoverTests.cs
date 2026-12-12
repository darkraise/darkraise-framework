using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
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

    [Fact]
    public async Task Epub3_legacy_cover_meta_names_the_cover()
    {
        var path = ReadableEpub3(
            manifest: """<item id="img" href="images/cover.png" media-type="image/png" />""",
            meta: """<meta name="cover" content="img" />""",
            entries: new() { ["OPS/images/cover.png"] = CoverBytes }
        );

        var book = EpubReader.Read(path);
        var cover = await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None);

        Assert.Equal(CoverBytes, book.CoverImage);
        Assert.Equal(CoverBytes, cover?.Content);
    }

    [Fact]
    public void Epub3_legacy_fixed_layout_meta_reads_as_pre_paginated()
    {
        var path = ReadableEpub3(manifest: string.Empty, meta: """<meta name="fixed-layout" content="true" />""", entries: new());

        using var package = EpubPackage.Open(path);

        Assert.Equal("pre-paginated", package.RenditionLayout);
    }

    [Fact]
    public void Epub3_resave_keeps_the_content_attribute_and_the_property_body()
    {
        var path = ReadableEpub3(
            manifest: """<item id="img" href="images/cover.png" media-type="image/png" />""",
            meta: """<meta name="cover" content="img" /><meta property="dcterms:modified">2026-01-02T03:04:05Z</meta>""",
            entries: new() { ["OPS/images/cover.png"] = CoverBytes }
        );

        var written = new EpubWriter(EpubReader.Read(path)).Write();

        var metas = OpfMetas(written);
        var cover = Assert.Single(metas, m => (string?)m.Attribute("name") == "cover");
        Assert.Equal("img", (string?)cover.Attribute("content"));
        Assert.Empty(cover.Nodes().OfType<XText>());
        var modified = Assert.Single(metas, m => (string?)m.Attribute("property") == "dcterms:modified");
        Assert.Equal("2026-01-02T03:04:05Z", modified.Value);
        Assert.Null(modified.Attribute("content"));
    }

    [Fact]
    public void Epub3_cover_property_outranks_the_legacy_meta_and_replacing_it_reads_back()
    {
        byte[] legacyBytes = [0x89, 0x50, 0x4E, 0x47, 1, 1, 1];
        byte[] propertyBytes = [0x89, 0x50, 0x4E, 0x47, 2, 2, 2];
        byte[] newBytes = [0x89, 0x50, 0x4E, 0x47, 3, 3, 3];
        var path = ReadableEpub3(
            manifest: """
            <item id="legacy-cover" href="images/a.png" media-type="image/png" /><item id="b" href="images/b.png" media-type="image/png" properties="cover-image" />
            """,
            meta: """<meta name="cover" content="legacy-cover" />""",
            entries: new() { ["OPS/images/a.png"] = legacyBytes, ["OPS/images/b.png"] = propertyBytes }
        );
        var book = EpubReader.Read(path);

        Assert.Equal(propertyBytes, book.CoverImage);

        var writer = new EpubWriter(book);
        writer.RemoveCover();
        writer.SetCover(newBytes, ImageFormat.Png);
        var written = writer.Write();

        var reread = EpubReader.Read(written);
        var ids = OpfManifestIds(written);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(newBytes, reread.CoverImage);
        var legacy = Assert.Single(reread.Resources.All, f => f.Href == "images/a.png");
        Assert.Equal(legacyBytes, legacy.Content);

        var removing = new EpubWriter(EpubReader.Read(path));
        removing.RemoveCover();
        var removed = removing.Write();

        var withoutCover = EpubReader.Read(removed);
        Assert.Null(withoutCover.CoverImage);
        Assert.DoesNotContain(
            OpfRoot(removed).Descendants().Where(e => e.Name.LocalName == "item"),
            e => (string?)e.Attribute("href") == "images/b.png"
        );
        Assert.Contains(withoutCover.Resources.All, f => f.Href == "images/a.png");
    }

    private string ReadableEpub3(string manifest, string meta, Dictionary<string, byte[]> entries)
    {
        entries["OPS/chapter.xhtml"] = Encoding.UTF8.GetBytes(
            """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>One</title></head><body><p>One</p></body></html>"""
        );
        entries["OPS/nav.xhtml"] = Encoding.UTF8.GetBytes(
            """
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops"><head><title>Nav</title></head>
            <body><nav epub:type="toc"><ol><li><a href="chapter.xhtml">One</a></li></ol></nav></body></html>
            """
        );
        return WriteEpub(
            "3.0",
            manifest: """<item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav" />""" + manifest,
            entries: entries,
            meta: meta
        );
    }

    private static XElement OpfRoot(byte[] epub)
    {
        using var archive = new ZipArchive(new MemoryStream(epub), ZipArchiveMode.Read);
        var opf = Assert.Single(archive.Entries, e => e.FullName.EndsWith(".opf", StringComparison.Ordinal));
        using var stream = opf.Open();
        return XDocument.Load(stream).Root!;
    }

    private static XElement[] OpfMetas(byte[] epub) =>
        OpfRoot(epub).Descendants().Where(e => e.Name.LocalName == "meta").ToArray();

    private static string[] OpfManifestIds(byte[] epub) =>
        OpfRoot(epub).Descendants().Where(e => e.Name.LocalName == "item").Select(e => (string)e.Attribute("id")!).ToArray();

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
