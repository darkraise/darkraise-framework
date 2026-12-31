using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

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

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true, new EpubPackageOptions(MaxEntries: 3)));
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
            EpubPackageFixture.Create(archive => EpubPackageFixture.Write(archive, "OEBPS/./chapter.xhtml", "duplicate"))
        );

        Assert.Throws<EpubParseException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void An_open_book_can_be_read_any_number_of_times()
    {
        using var package = EpubPackage.Open(
            new MemoryStream(EpubPackageFixture.Create()),
            leaveOpen: false,
            new EpubPackageOptions(MaxExpandedBytes: 140_000)
        );

        for (int i = 1; i <= 3; i++)
        {
            Assert.Equal(128 * 1024, package.ReadItem("OEBPS/large-image.bin").Length);
            Assert.Equal(i * 128 * 1024, package.ExpandedBytesRead);
        }
    }

    [Fact]
    public void An_opened_item_ends_where_the_archive_says_and_can_be_read_again()
    {
        byte[] content = [.. Enumerable.Range(0, 500).Select(one => (byte)one)];
        byte[] bytes = EpubPackageFixture.Create(archive =>
        {
            using Stream entry = archive.CreateEntry("stored.bin", CompressionLevel.NoCompression).Open();
            entry.Write(content);
        });
        using var package = EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false);
        using Stream stream = package.OpenItem("stored.bin");

        Assert.Equal(content, Rest(stream));
        Assert.Equal(-1, stream.ReadByte());
        if (stream.CanSeek)
        {
            stream.Position = 100;
            Assert.Equal(content[100..], Rest(stream));
            stream.Seek(-1, SeekOrigin.End);
            Assert.Equal(content[^1], stream.ReadByte());
        }

        static byte[] Rest(Stream stream)
        {
            var rest = new MemoryStream();
            stream.CopyTo(rest);
            return rest.ToArray();
        }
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
                    EpubPackageFixture.Encrypt("http://www.w3.org/2001/04/xmlenc#aes128-cbc", "OEBPS/chapter.xhtml")
                )
            )
        );

        Assert.Throws<EpubProtectedException>(() => EpubPackage.Open(stream, leaveOpen: true));
    }

    [Fact]
    public void OpenRejectsABookWithoutAnyOfItsDocuments()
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
        var opf = EpubPackageFixture
            .DefaultOpfXml.Replace(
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
    [InlineData("container")]
    [InlineData("opf")]
    [InlineData("nav")]
    [InlineData("ncx")]
    public void Xml_nested_deeper_than_256_levels_is_refused(string document)
    {
        var (bytes, entryPath) = document switch
        {
            "container" => (
                EpubPackageFixture.CreateWithPackageDocuments(
                    containerXml: EpubPackageFixture.DefaultContainerXml.Replace("</container>", Nest(256) + "</container>")
                ),
                "META-INF/container.xml"
            ),
            "opf" => (
                EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace("</package>", Nest(256) + "</package>")
                ),
                "OEBPS/content.opf"
            ),
            "nav" => (WithNav(NavXml("<ol><li><a href=\"chapter.xhtml\">Start</a></li></ol>", Nest(255))), "OEBPS/nav.xhtml"),
            _ => (WithNcx(NcxXml(NavPoints(1), Nest(256))), "OEBPS/toc.ncx"),
        };

        var exception = Assert.Throws<EpubParseException>(() => EpubReader.Read(bytes));

        Assert.Equal($"EPUB parsing error: XML nesting deeper than 256 levels in '{entryPath}'.", exception.Message);
    }

    [Fact]
    public void An_ncx_256_levels_deep_reads_every_level()
    {
        var book = EpubReader.Read(WithNcx(NcxXml(NavPoints(252))));

        var depth = 0;
        for (var chapters = book.TableOfContents; chapters.Count > 0; chapters = Assert.Single(chapters).SubChapters)
        {
            depth++;
        }
        Assert.Equal(252, depth);
    }

    [Fact]
    public void A_table_of_contents_100000_levels_deep_does_not_end_the_process()
    {
        var nav = new StringBuilder();
        for (var i = 0; i < 100_000; i++)
        {
            nav.Append("<ol><li><a />");
        }
        for (var i = 0; i < 100_000; i++)
        {
            nav.Append("</li></ol>");
        }

        Assert.Throws<EpubParseException>(() => EpubReader.Read(WithNav(NavXml(nav.ToString()))));
        Assert.Throws<EpubParseException>(() => EpubReader.Read(WithNcx(NcxXml(NavPoints(100_000)))));
    }

    [Theory]
    [InlineData("not a zip archive")]
    [InlineData("corrupt deflate entry")]
    [InlineData("entries that say to be encrypted")]
    [InlineData("malformed container")]
    [InlineData("malformed opf")]
    [InlineData("malformed nav")]
    [InlineData("malformed ncx")]
    [InlineData("shared href in the spine")]
    [InlineData("shared href of the cover")]
    [InlineData("two toc navs")]
    [InlineData("navPoint without content src")]
    [InlineData("nav anchor with an empty href")]
    [InlineData("opf without a version")]
    [InlineData("non-numeric playOrder")]
    [InlineData("playOrder out of range")]
    [InlineData("unknown pageTarget type")]
    public void Every_invalid_book_throws_EpubParseException(string book)
    {
        const string NavPoint =
            "<navPoint id=\"n\"><navLabel><text>L</text></navLabel><content src=\"chapter.xhtml\" /></navPoint>";
        var (bytes, hasInner) = book switch
        {
            "not a zip archive" => (Encoding.ASCII.GetBytes("this is not a zip archive"), true),
            "corrupt deflate entry" => (CorruptEntry(EpubPackageFixture.Create(), "OEBPS/content.opf"), true),
            "entries that say to be encrypted" => (Encrypt(EpubPackageFixture.Create()), true),
            "malformed container" => (EpubPackageFixture.CreateWithPackageDocuments(containerXml: "<container"), true),
            "malformed opf" => (EpubPackageFixture.CreateWithPackageDocuments(opfXml: "<package version=\"3.0\""), true),
            "malformed nav" => (WithNav("<html><body><nav>"), true),
            "malformed ncx" => (WithNcx("<ncx><navMap>"), true),
            "shared href in the spine" => (
                EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                        "</manifest>",
                        "<item id=\"again\" href=\"chapter.xhtml\" media-type=\"application/xhtml+xml\" /></manifest>"
                    )
                ),
                false
            ),
            "shared href of the cover" => (
                EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                        "</manifest>",
                        "<item id=\"cover\" href=\"cover.png\" media-type=\"image/png\" properties=\"cover-image\" />"
                            + "<item id=\"again\" href=\"cover.png\" media-type=\"image/png\" /></manifest>"
                    ),
                    addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/cover.png", [1, 2, 3])
                ),
                false
            ),
            "two toc navs" => (
                WithNav(
                    NavXml("<ol><li><a href=\"chapter.xhtml\">A</a></li></ol>")
                        .Replace(
                            "</body>",
                            "<nav epub:type=\"toc\"><ol><li><a href=\"chapter.xhtml\">B</a></li></ol></nav></body>"
                        )
                ),
                true
            ),
            "navPoint without content src" => (
                WithNcx(NcxXml("<navPoint id=\"n\"><navLabel><text>L</text></navLabel><content /></navPoint>")),
                true
            ),
            "nav anchor with an empty href" => (WithNav(NavXml("<ol><li><a href=\"\">A</a></li></ol>")), true),
            "opf without a version" => (
                EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace("version=\"3.0\" ", "")
                ),
                true
            ),
            "non-numeric playOrder" => (WithNcx(NcxXml(NavPoint.Replace("id=\"n\"", "id=\"n\" playOrder=\"x\""))), true),
            "playOrder out of range" => (
                WithNcx(NcxXml(NavPoint.Replace("id=\"n\"", "id=\"n\" playOrder=\"99999999999\""))),
                true
            ),
            _ => (
                WithNcx(
                    NcxXml(
                        NavPoint,
                        "<pageList><pageTarget id=\"p\" type=\"bogus\" value=\"1\"><navLabel><text>1</text></navLabel>"
                            + "<content src=\"chapter.xhtml\" /></pageTarget></pageList>"
                    )
                ),
                true
            ),
        };

        var exception = Assert.Throws<EpubParseException>(() => EpubReader.Read(bytes));

        if (hasInner)
        {
            Assert.NotNull(exception.InnerException);
        }
    }

    [Fact]
    public void Caller_errors_stay_unwrapped()
    {
        var bytes = EpubPackageFixture.Create();

        Assert.Throws<ArgumentOutOfRangeException>(() => EpubReader.Read(bytes, options: new EpubPackageOptions(MaxEntries: 0)));

        var package = EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false);
        package.Dispose();
        Assert.Throws<ObjectDisposedException>(() => package.ReadItem("OEBPS/chapter.xhtml"));
    }

    [Fact]
    public void A_style_sheet_declared_twice_reads()
    {
        var bytes = EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"style\" href=\"style.css\" media-type=\"text/css\" />"
                    + "<item id=\"again\" href=\"style.css\" media-type=\"text/css\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/style.css", "body { margin: 0; }")
        );

        var book = EpubReader.Read(bytes);

        Assert.Equal(2, book.Resources.Css.Count);
    }

    private static byte[] CorruptEntry(byte[] zip, string entryName)
    {
        var name = Encoding.ASCII.GetBytes(entryName);
        for (var offset = 0; offset + 30 < zip.Length; offset++)
        {
            if (
                zip[offset] == 0x50
                && zip[offset + 1] == 0x4B
                && zip[offset + 2] == 0x03
                && zip[offset + 3] == 0x04
                && zip.AsSpan(offset + 30).StartsWith(name)
            )
            {
                var nameLength = zip[offset + 26] | (zip[offset + 27] << 8);
                var extraLength = zip[offset + 28] | (zip[offset + 29] << 8);
                zip[offset + 30 + nameLength + extraLength] = 0xFF;
                return zip;
            }
        }
        throw new InvalidOperationException($"No local header for {entryName}.");
    }

    // Sets the flags of strong encryption in every header.
    private static byte[] Encrypt(byte[] zip)
    {
        for (int at = 0; at + 9 < zip.Length; at++)
        {
            if (zip.AsSpan(at).StartsWith("PK\u0003\u0004"u8))
                zip[at + 6] |= 0x41;
            else if (zip.AsSpan(at).StartsWith("PK\u0001\u0002"u8))
                zip[at + 8] |= 0x41;
        }

        return zip;
    }

    private static string Nest(int levels) =>
        string.Concat(Enumerable.Repeat("<x>", levels)) + string.Concat(Enumerable.Repeat("</x>", levels));

    private static string NavXml(string toc, string bodyTail = "") =>
        "<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\">"
        + "<head><title>Contents</title></head><body><nav epub:type=\"toc\">"
        + toc
        + "</nav>"
        + bodyTail
        + "</body></html>";

    private static string NcxXml(string navPoints, string rootTail = "") =>
        "<ncx xmlns=\"http://www.daisy.org/z3986/2005/ncx/\" version=\"2005-1\"><head /><docTitle><text>T</text></docTitle><navMap>"
        + navPoints
        + "</navMap>"
        + rootTail
        + "</ncx>";

    private static string NavPoints(int levels)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < levels; i++)
        {
            builder.Append(
                CultureInfo.InvariantCulture,
                $"<navPoint id=\"n{i}\"><navLabel><text>L{i}</text></navLabel><content src=\"chapter.xhtml\" />"
            );
        }
        for (var i = 0; i < levels; i++)
        {
            builder.Append("</navPoint>");
        }
        return builder.ToString();
    }

    private static byte[] WithNav(string navXml) =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/nav.xhtml", navXml)
        );

    private static byte[] WithNcx(string ncxXml) =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/toc.ncx", ncxXml)
        );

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

    public static string Encrypt(string algorithm, params string[] paths) =>
        $"""
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
            {string.Concat(
                paths.Select(path =>
                    $"<enc:EncryptedData><enc:EncryptionMethod Algorithm=\"{algorithm}\"/><enc:CipherData>"
                    + $"<enc:CipherReference URI=\"{path}\"/></enc:CipherData></enc:EncryptedData>"
                )
            )}
            </encryption>
            """;

    public static void Write(ZipArchive archive, string path, string content) =>
        Write(archive, path, Encoding.UTF8.GetBytes(content));

    public static void Write(ZipArchive archive, string path, byte[] content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.SmallestSize);
        using var stream = entry.Open();
        stream.Write(content);
    }
}
