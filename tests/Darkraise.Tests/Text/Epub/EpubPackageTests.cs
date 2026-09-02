using System.IO.Compression;
using System.Text;
using Darkraise.Text.Epub;

namespace Darkraise.Tests.Text.Epub;

public class EpubPackageTests
{
    [Fact]
    public void OpenReadsPackageMetadataWithoutReadingManifestBodies()
    {
        using var stream = new CountingStream(new MemoryStream(EpubPackageFixture.Create()));

        using var package = EpubPackage.Open(stream, leaveOpen: false);

        Assert.Equal("Lazy Book", package.Title);
        Assert.Equal("Darkhold Tests", Assert.Single(package.Authors));
        var spineItem = Assert.Single(package.ReadingOrder);
        Assert.Equal("OEBPS/chapter.xhtml", spineItem.AbsolutePath);
        Assert.Equal(70, spineItem.Length);
        Assert.Equal(0, package.ExpandedBytesRead);
        Assert.True(stream.BytesRead < 64 * 1024, $"Package open read {stream.BytesRead} compressed bytes.");
    }

    [Fact]
    public void ReadTextOpensOnlyTheRequestedManifestBody()
    {
        using var package = EpubPackage.Open(new MemoryStream(EpubPackageFixture.Create()), leaveOpen: false);

        var chapter = package.ReadText("OEBPS/chapter.xhtml");

        Assert.Contains("Chapter", chapter);
        Assert.Equal(70, package.ExpandedBytesRead);
    }

    [Fact]
    public void OpenItemRejectsASecondConcurrentRead()
    {
        using var package = EpubPackage.Open(new MemoryStream(EpubPackageFixture.Create()), leaveOpen: false);
        using var first = package.OpenItem("OEBPS/chapter.xhtml");

        Assert.Throws<InvalidOperationException>(() => package.OpenItem("OEBPS/large-image.bin"));
    }

    [Fact]
    public void OpenItemAfterDisposeIsRejected()
    {
        var package = EpubPackage.Open(new MemoryStream(EpubPackageFixture.Create()), leaveOpen: false);
        package.Dispose();

        Assert.Throws<ObjectDisposedException>(() => package.OpenItem("OEBPS/chapter.xhtml"));
    }

    [Fact]
    public void ItemStreamCanBeDisposedAfterItsPackage()
    {
        var package = EpubPackage.Open(new MemoryStream(EpubPackageFixture.Create()), leaveOpen: false);
        var item = package.OpenItem("OEBPS/chapter.xhtml");
        package.Dispose();

        var exception = Record.Exception(item.Dispose);

        Assert.Null(exception);
    }

    [Fact]
    public void ExistingReaderStillReturnsEagerResources()
    {
        var book = EpubReader.Read(EpubPackageFixture.Create());

        Assert.NotEmpty(book.SpecialResources.HtmlInReadingOrder);
        Assert.Equal(128 * 1024, Assert.Single(book.Resources.Other).Content.Length);
    }

    [Fact]
    public void OpenRejectsAnArchiveWithTooManyEntries()
    {
        using var stream = new MemoryStream(EpubPackageFixture.Create());

        Assert.Throws<EpubParseException>(() =>
            EpubPackage.Open(stream, leaveOpen: true, new EpubPackageOptions(MaxEntries: 3))
        );
    }

    [Fact]
    public void OpenRejectsAnOversizedEntryBeforeReadingItsBody()
    {
        using var stream = new MemoryStream(EpubPackageFixture.Create());

        Assert.Throws<EpubParseException>(() =>
            EpubPackage.Open(stream, leaveOpen: true, new EpubPackageOptions(MaxEntryBytes: 100_000))
        );
    }

    [Fact]
    public void OpenRejectsAnExcessiveCompressionRatio()
    {
        using var stream = new MemoryStream(
            EpubPackageFixture.Create(archive => EpubPackageFixture.Write(archive, "OEBPS/bomb.bin", new byte[64 * 1024]))
        );

        Assert.Throws<EpubParseException>(() =>
            EpubPackage.Open(stream, leaveOpen: true, new EpubPackageOptions(MaxCompressionRatio: 10))
        );
    }

    [Fact]
    public void OpenRejectsATraversingArchivePath()
    {
        using var stream = new MemoryStream(
            EpubPackageFixture.Create(archive => EpubPackageFixture.Write(archive, "../escape.txt", "outside"))
        );

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsDuplicateNormalizedArchivePaths()
    {
        using var stream = new MemoryStream(
            EpubPackageFixture.Create(archive =>
                EpubPackageFixture.Write(archive, "OEBPS/./chapter.xhtml", "duplicate")
            )
        );

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void ReadItemRejectsReadsBeyondTheAggregateExpandedByteLimit()
    {
        using var package = EpubPackage.Open(
            new MemoryStream(EpubPackageFixture.Create()),
            leaveOpen: false,
            new EpubPackageOptions(MaxExpandedBytes: 140_000)
        );
        Assert.Equal(128 * 1024, package.ReadItem("OEBPS/large-image.bin").Length);

        Assert.Throws<EpubParseException>(() => package.ReadItem("OEBPS/large-image.bin"));
        Assert.Equal(140_000, package.ExpandedBytesRead);
    }

    [Fact]
    public void OpenRejectsMissingContainerDocument()
    {
        using var stream = new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(containerXml: null));

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsMissingPackageDocument()
    {
        using var stream = new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(opfXml: null));

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsMissingSpine()
    {
        var opf = EpubPackageFixture.DefaultOpfXml.Replace("<spine>", "<not-spine>").Replace("</spine>", "</not-spine>");
        using var stream = new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(opfXml: opf));

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsASpineReferenceMissingFromTheManifest()
    {
        var opf = EpubPackageFixture.DefaultOpfXml.Replace("idref=\"chapter\"", "idref=\"missing\"");
        using var stream = new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(opfXml: opf));

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsEncryptedPublications()
    {
        using var stream = new MemoryStream(
            EpubPackageFixture.Create(archive =>
                EpubPackageFixture.Write(
                    archive,
                    "META-INF/encryption.xml",
                    "<encryption xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\" />"
                )
            )
        );

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsAManifestFileMissingFromTheArchive()
    {
        var opf = EpubPackageFixture.DefaultOpfXml.Replace("href=\"chapter.xhtml\"", "href=\"missing.xhtml\"");
        using var stream = new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(opfXml: opf));

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsEncodedTraversalPaths()
    {
        using var stream = new MemoryStream(
            EpubPackageFixture.Create(archive => EpubPackageFixture.Write(archive, "%2e%2e/escape.txt", "outside"))
        );

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void DisposingPackageHonorsLeaveOpen()
    {
        using var stream = new MemoryStream(EpubPackageFixture.Create());

        using (EpubPackage.Open(stream, leaveOpen: true)) { }

        Assert.True(stream.CanRead);
    }

    [Fact]
    public void OpenLoadsNavigationMetadataWithoutCountingItAsAResourceBody()
    {
        var opf = EpubPackageFixture.DefaultOpfXml.Replace(
            "</manifest>",
            "<item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\" /></manifest>"
        );
        var bytes = EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: opf,
            addEntries: archive =>
                EpubPackageFixture.Write(
                    archive,
                    "OEBPS/nav.xhtml",
                    """
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                      <head><title>Contents</title></head>
                      <body><nav epub:type="toc"><ol><li><a href="chapter.xhtml#start">Start</a></li></ol></nav></body>
                    </html>
                    """
                )
        );

        using var package = EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false);

        var chapter = Assert.Single(package.TableOfContents);
        Assert.Equal("Start", chapter.Title);
        Assert.Equal("OEBPS/chapter.xhtml", chapter.AbsolutePath);
        Assert.Equal("start", chapter.HashLocation);
        Assert.Equal(0, package.ExpandedBytesRead);

        var legacyChapter = Assert.Single(EpubReader.Read(bytes).TableOfContents);
        Assert.Equal("/OEBPS/chapter.xhtml", legacyChapter.AbsolutePath);
    }

    [Fact]
    public void OpenExposesRenditionAndReadingDirectionMetadata()
    {
        var opf = EpubPackageFixture.DefaultOpfXml
            .Replace(
                "<dc:language>en</dc:language>",
                "<dc:language>en</dc:language><meta property=\"rendition:layout\">pre-paginated</meta>"
            )
            .Replace("<spine>", "<spine page-progression-direction=\"rtl\">")
            .Replace("idref=\"chapter\"", "idref=\"chapter\" properties=\"rendition:layout-pre-paginated\"");
        using var package = EpubPackage.Open(
            new MemoryStream(EpubPackageFixture.CreateWithPackageDocuments(opfXml: opf)),
            leaveOpen: false
        );

        Assert.Equal("pre-paginated", package.RenditionLayout);
        Assert.Equal("rtl", package.PageProgressionDirection);
        Assert.Equal("en", Assert.Single(package.Languages));
        Assert.Contains("rendition:layout-pre-paginated", Assert.Single(package.ReadingOrder).SpineProperties);
    }

    [Theory]
    [InlineData(0, 1, 1, 1)]
    [InlineData(1, 0, 1, 1)]
    [InlineData(1, 1, 0, 1)]
    [InlineData(1, 1, 1, 0)]
    public void OpenRejectsNonPositiveBounds(int maxEntries, long maxEntryBytes, long maxExpandedBytes, double ratio)
    {
        using var stream = new MemoryStream(EpubPackageFixture.Create());
        var options = new EpubPackageOptions(maxEntries, maxEntryBytes, maxExpandedBytes, ratio);

        Assert.Throws<ArgumentOutOfRangeException>(() => EpubPackage.Open(stream, leaveOpen: true, options));
    }
}

internal sealed class CountingStream(Stream inner) : Stream
{
    public long BytesRead { get; private set; }
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => inner.CanWrite;
    public override long Length => inner.Length;
    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override void Flush() => inner.Flush();
    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        BytesRead += read;
        return read;
    }
    public override int Read(Span<byte> buffer)
    {
        var read = inner.Read(buffer);
        BytesRead += read;
        return read;
    }
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void SetLength(long value) => inner.SetLength(value);
    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal static class EpubPackageFixture
{
    public const string DefaultContainerXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
          <rootfiles>
            <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml" />
          </rootfiles>
        </container>
        """;

    public const string DefaultOpfXml = """
        <?xml version="1.0" encoding="utf-8"?>
        <package version="3.0" unique-identifier="book-id" xmlns="http://www.idpf.org/2007/opf">
          <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="book-id">urn:uuid:lazy-book</dc:identifier>
            <dc:title>Lazy Book</dc:title>
            <dc:creator>Darkhold Tests</dc:creator>
            <dc:language>en</dc:language>
          </metadata>
          <manifest>
            <item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" />
            <item id="image" href="large-image.bin" media-type="application/octet-stream" />
          </manifest>
          <spine>
            <itemref idref="chapter" />
          </spine>
        </package>
        """;

    public static byte[] Create(Action<ZipArchive>? addEntries = null)
    {
        return CreateWithPackageDocuments(DefaultContainerXml, DefaultOpfXml, addEntries);
    }

    public static byte[] CreateWithPackageDocuments(
        string? containerXml = DefaultContainerXml,
        string? opfXml = DefaultOpfXml,
        Action<ZipArchive>? addEntries = null
    )
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (containerXml is not null)
            {
                Write(archive, "META-INF/container.xml", containerXml);
            }
            if (opfXml is not null)
            {
                Write(archive, "OEBPS/content.opf", opfXml);
            }
            Write(archive, "OEBPS/chapter.xhtml", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>Chapter</body></html>");
            var image = new byte[128 * 1024];
            new Random(42).NextBytes(image);
            Write(archive, "OEBPS/large-image.bin", image);
            addEntries?.Invoke(archive);
        }

        return output.ToArray();
    }

    public static void Write(ZipArchive archive, string path, string content) =>
        Write(archive, path, Encoding.UTF8.GetBytes(content));

    public static void Write(ZipArchive archive, string path, byte[] content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.SmallestSize);
        using var stream = entry.Open();
        stream.Write(content);
    }
}
