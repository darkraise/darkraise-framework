using System.Security.Cryptography;
using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Overlays;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubPublicationTests
{
    private const string Identifier = "urn:uuid:12345678-9abc-def0-1234-56789abcdef0";

    [Fact]
    public void Files_that_are_remote_or_missing_do_not_fail_the_book()
    {
        byte[] file = Create(
            manifest: """
            <item id="film" href="https://example.org/film.mp4" media-type="video/mp4"/>
            <item id="lost" href="lost.png" media-type="image/png"/>
            <item id="lost2" href="lost.xhtml" media-type="application/xhtml+xml"/>
            """,
            spine: "<itemref idref='lost2'/>"
        );

        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);

        Assert.True(package.Manifest.Single(item => item.Id == "film").IsRemote);
        Assert.True(package.Manifest.Single(item => item.Id == "lost").IsMissing);
        Assert.Equal(["one"], package.Spine.Select(item => item.Id));
        Assert.Throws<EpubParseException>(() => package.ReadItem("OEBPS/lost.png"));
        Assert.DoesNotContain(EpubReader.Read(file).Resources.All, one => one.Href.Contains("lost", StringComparison.Ordinal));
        Assert.Equal(["OEBPS/one.xhtml"], ((IBook)package).Resources.Select(one => one.Path));
    }

    [Fact]
    public void Documents_out_of_turn_are_in_the_spine()
    {
        using EpubPackage package = Open(
            manifest: "<item id='two' href='two.xhtml' media-type='application/xhtml+xml'/>",
            spine: "<itemref idref='two' linear='no' properties='rendition:layout-pre-paginated page-spread-left'/>",
            files: [("OEBPS/two.xhtml", Page("Two"u8))]
        );

        Assert.Equal(["one"], package.ReadingOrder.Select(item => item.Id));
        Assert.Equal(["one", "two"], package.Spine.Select(item => item.Id));
        Assert.Equal([true, false], package.Sections.Select(section => section.IsLinear));
        Assert.Equal([false, true], package.Sections.Select(section => section.IsFixedLayout));
        Assert.Equal("left", package.GetRendition(package.Spine[1]).PageSpread);
    }

    [Fact]
    public void Metadata_is_read_with_what_refines_it()
    {
        using EpubPackage package = Open(
            metadata: """
            <dc:title id="t2">More about it</dc:title>
            <meta refines="#t2" property="title-type">subtitle</meta>
            <dc:creator id="c1">Ann Author</dc:creator>
            <meta refines="#c1" property="file-as">Author, Ann</meta>
            <dc:contributor id="c2">Tim Turner</dc:contributor>
            <meta refines="#c2" property="role" scheme="marc:relators">trl</meta>
            <dc:subject>Tests</dc:subject>
            <dc:date>2019</dc:date>
            <meta property="dcterms:modified">2020-01-02T03:04:05Z</meta>
            <meta id="s" property="belongs-to-collection">A series</meta>
            <meta refines="#s" property="collection-type">series</meta>
            <meta refines="#s" property="group-position">2.5</meta>
            """
        );

        BookMetadata metadata = package.Metadata;
        Assert.Equal("The Book", metadata.Title);
        Assert.Equal("More about it", metadata.Subtitle);
        Assert.Equal(
            [new BookContributor("Ann Author", "aut", "Author, Ann"), new BookContributor("Tim Turner", "trl")],
            metadata.Contributors
        );
        Assert.Equal(["en"], metadata.Languages);
        Assert.Equal(["Tests"], metadata.Subjects);
        Assert.Equal("2019", metadata.Published);
        Assert.Equal(new DateTimeOffset(2020, 1, 2, 3, 4, 5, TimeSpan.Zero), metadata.Modified);
        Assert.Equal(new BookSeries("A series", 2.5), metadata.Series);
        Assert.Equal(Identifier, metadata.Identifiers[0].Value);
    }

    [Theory]
    [InlineData("http://www.idpf.org/2008/embedding", 1040)]
    [InlineData("http://ns.adobe.com/pdf/enc#RC", 1024)]
    public void Obscured_fonts_are_read(string algorithm, int length)
    {
        byte[] font = [.. Enumerable.Range(0, 3000).Select(i => (byte)(i * 7))];
        byte[] key =
            length == 1040
#pragma warning disable CA5350 // The key of the IDPF's font mangling is a SHA-1 hash.
                ? SHA1.HashData(Encoding.UTF8.GetBytes(Identifier))
#pragma warning restore CA5350
                : Convert.FromHexString(Identifier[9..].Replace("-", ""));
        byte[] masked = [.. font.Select((one, i) => i < length ? (byte)(one ^ key[i % key.Length]) : one)];

        using EpubPackage package = Open(
            manifest: "<item id='font' href='font.otf' media-type='font/otf'/>",
            files:
            [
                ("OEBPS/font.otf", masked),
                ("META-INF/encryption.xml", Encoding.UTF8.GetBytes(EpubPackageFixture.Encrypt(algorithm, "OEBPS/font.otf"))),
            ]
        );

        Assert.Equal(font, package.ReadItem("OEBPS/font.otf"));
    }

    [Theory]
    [InlineData("META-INF/rights.xml", "Adobe ADEPT")]
    [InlineData("META-INF/license.lcpl", "Readium LCP")]
    [InlineData("META-INF/sinf.xml", "Apple FairPlay")]
    public void A_protected_book_is_refused_by_its_name(string path, string scheme)
    {
        byte[] file = Create(
            files:
            [
                (path, "<x/>"u8.ToArray()),
                (
                    "META-INF/encryption.xml",
                    Encoding.UTF8.GetBytes(
                        EpubPackageFixture.Encrypt("http://www.w3.org/2001/04/xmlenc#aes256-cbc", "OEBPS/one.xhtml")
                    )
                ),
            ]
        );

        Assert.Equal(scheme, Assert.Throws<EpubProtectedException>(() => EpubReader.Read(file)).Scheme);
    }

    [Fact]
    public void A_media_overlay_says_what_is_heard_when()
    {
        using EpubPackage package = Open(
            metadata: "<meta property='media:duration' refines='#smil'>0:01:00.5</meta>",
            manifest: """
            <item id="two" href="two.xhtml" media-type="application/xhtml+xml" media-overlay="smil"/>
            <item id="smil" href="audio/two.smil" media-type="application/smil+xml"/>
            """,
            spine: "<itemref idref='two'/>",
            files:
            [
                ("OEBPS/two.xhtml", Page("<p id='a'>A</p><p id='b'>B</p>"u8)),
                (
                    "OEBPS/audio/two.smil",
                    """
                    <smil xmlns="http://www.w3.org/ns/SMIL" xmlns:epub="http://www.idpf.org/2007/ops" version="3.0"><body>
                    <par><text src="../two.xhtml#a"/><audio src="two%20a.mp3" clipBegin="1.5s" clipEnd="00:02.250"/></par>
                    <seq epub:textref="../two.xhtml" epub:type="footnote"><par><text src="../two.xhtml#b"/></par></seq>
                    </body></smil>
                    """u8.ToArray()
                ),
            ]
        );

        EpubMediaOverlay overlay = package.GetMediaOverlay(package.Spine[1])!;

        Assert.Null(package.GetMediaOverlay(package.Spine[0]));
        Assert.Equal(TimeSpan.FromSeconds(60.5), overlay.Duration);
        Assert.Equal(2, overlay.Narrations.Count);
        EpubNarration first = overlay.Narrations[0],
            second = overlay.Narrations[1];
        Assert.Equal(("OEBPS/two.xhtml", "a", "OEBPS/audio/two a.mp3"), (first.TextPath, first.TextFragment, first.AudioPath));
        Assert.Equal((TimeSpan.FromSeconds(1.5), TimeSpan.FromSeconds(2.25)), (first.Begin, first.End));
        Assert.Null(second.AudioPath);
        Assert.Equal(["footnote"], second.Types);
    }

    [Fact]
    public void A_media_overlay_counts_as_read_and_has_few_types()
    {
        using EpubPackage plain = OpenOverlay(
            "<seq epub:type='a b'><par><text src='two.xhtml'/></par><par><text src='two.xhtml'/></par></seq>"
        );
        long before = plain.ExpandedBytesRead;

        EpubMediaOverlay overlay = plain.GetMediaOverlay(plain.Spine[1])!;

        Assert.Same(overlay.Narrations[0].Types, overlay.Narrations[1].Types);
        Assert.True(plain.ExpandedBytesRead > before);
        using EpubPackage many = OpenOverlay(
            $"<seq epub:type='{string.Join(' ', Enumerable.Repeat("a", 64))}'><par epub:type='b'><text src='two.xhtml'/></par></seq>"
        );
        Assert.Throws<EpubParseException>(() => many.GetMediaOverlay(many.Spine[1]));

        static EpubPackage OpenOverlay(string body) =>
            Open(
                metadata: "",
                manifest: """
                <item id="two" href="two.xhtml" media-type="application/xhtml+xml" media-overlay="smil"/>
                <item id="smil" href="two.smil" media-type="application/smil+xml"/>
                """,
                spine: "<itemref idref='two'/>",
                files:
                [
                    ("OEBPS/two.xhtml", Page("<p>A</p>"u8)),
                    (
                        "OEBPS/two.smil",
                        Encoding.UTF8.GetBytes(
                            "<smil xmlns='http://www.w3.org/ns/SMIL' xmlns:epub='http://www.idpf.org/2007/ops' version='3.0'>"
                                + $"<body>{body}</body></smil>"
                        )
                    ),
                ]
            );
    }

    [Theory]
    [InlineData("5:34:31.396", 20071.396)]
    [InlineData("124:59:36", 449976)]
    [InlineData("00:56.78", 56.78)]
    [InlineData("76.2s", 76.2)]
    [InlineData("7.75h", 27900)]
    [InlineData("13min", 780)]
    [InlineData("2345ms", 2.345)]
    [InlineData("12.345", 12.345)]
    [InlineData("5:3:1", null)]
    [InlineData("00:61", null)]
    [InlineData("1:2:3:4", null)]
    [InlineData("-1s", null)]
    [InlineData("1e9999h", null)]
    [InlineData("99999999999h", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Times_of_an_overlay_are_read(string? text, double? seconds)
    {
        bool isRead = SmilClock.TryParse(text, out TimeSpan value);

        Assert.Equal(seconds is not null, isRead);
        if (seconds is { } expected)
            Assert.Equal(expected, value.TotalSeconds, 6);
    }

    [Fact]
    public void A_heading_of_the_table_of_contents_keeps_what_is_under_it()
    {
        using EpubPackage package = Open(
            manifest: "<item id='nav' href='nav.xhtml' media-type='application/xhtml+xml' properties='nav'/>",
            files:
            [
                (
                    "OEBPS/nav.xhtml",
                    Page(
                        "<nav epub:type='toc'><ol><li><span>Part</span><ol><li><a href='one.xhtml#x'>One</a></li></ol></li></ol></nav>"u8
                    )
                ),
            ]
        );

        BookNavigationItem part = Assert.Single(((IBook)package).Navigation);
        Assert.Equal(("Part", null), (part.Title, part.Path));
        BookNavigationItem one = Assert.Single(part.Children);
        Assert.Equal(("One", "OEBPS/one.xhtml", "x"), (one.Title, one.Path, one.Fragment));
    }

    [Fact]
    public void A_new_book_has_a_table_of_contents_and_says_when_it_was_written()
    {
        var writer = new EpubWriter();
        writer.SetTitle("A <new> book");
        writer.AddAuthor("Ann");
        writer.AddLanguage("en");
        writer.AddChapter("First & last", Html("First"));
        writer.AddChapter("Second", Html("Second"));
        writer.AddFile("fonts/my font.ttf", new byte[] { 0, 1, 0, 0 }, EpubContentType.FontTruetype);
        writer.SetCover(OnePixel, ImageFormat.Png);
        byte[] file = Keep("new", writer.Write());

        EpubBook book = EpubReader.Read(file);
        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);

        Assert.Equal(["First & last", "Second"], book.TableOfContents.Select(chapter => chapter.Title));
        Assert.NotNull(book.Format.Nav);
        Assert.Equal([1, 2], book.Format.Ncx!.NavMap.NavPoints.Select(point => point.PlayOrder));
        Assert.NotNull(package.Metadata.Modified);
        Assert.Equal("cover.png", Path.GetFileName(package.CoverPath));
        Assert.Equal([0, 1, 0, 0], ((IBook)package).ReadResource("EPUB/fonts/my font.ttf"));
    }

    [Fact]
    public void What_the_writer_does_not_know_stays()
    {
        byte[] file = Create(
            metadata: """
            <dc:title id="t2" xml:lang="fr">Encore</dc:title>
            <meta refines="#t2" property="title-type">subtitle</meta>
            <dc:creator id="c1">Ann</dc:creator>
            <meta refines="#c1" property="role" scheme="marc:relators">aut</meta>
            <meta property="dcterms:modified">2001-01-01T00:00:00Z</meta>
            <link rel="record" href="record.xml" media-type="application/xml"/>
            """,
            manifest: "<item id='nav' href='toc/nav.xhtml' media-type='application/xhtml+xml' properties='nav'/>",
            files:
            [
                ("OEBPS/toc/nav.xhtml", Page("<nav epub:type='toc'><ol><li><a href='../one.xhtml'>One</a></li></ol></nav>"u8)),
            ],
            spineAttributes: "page-progression-direction='rtl'"
        );
        var writer = new EpubWriter(EpubReader.Read(file));
        writer.ClearAuthors();
        writer.AddChapter("Added", Html("Added"), "added");
        byte[] written = Keep("changed", writer.Write());

        EpubBook book = EpubReader.Read(written);
        using EpubPackage package = EpubPackage.Open(new MemoryStream(written), false);

        string opf = book.SpecialResources.Opf.TextContent;
        Assert.Contains("rel=\"record\"", opf, StringComparison.Ordinal);
        Assert.Contains("xml:lang=\"fr\"", opf, StringComparison.Ordinal);
        Assert.DoesNotContain("#c1", opf, StringComparison.Ordinal);
        Assert.Equal("Encore", package.Metadata.Subtitle);
        Assert.Equal("rtl", package.PageProgressionDirection);
        Assert.True(package.Metadata.Modified > new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(["One", "Added"], book.TableOfContents.Select(chapter => chapter.Title));
        Assert.Equal("/OEBPS/added.html", book.TableOfContents[1].AbsolutePath);
    }

    private static readonly byte[] OnePixel = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR4nGNgAAAAAgABSK+kcQAAAABJRU5ErkJggg=="
    );

    private static string Html(string words) =>
        $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>{words}</title></head><body><p>{words}</p></body></html>";

    private static byte[] Page(ReadOnlySpan<byte> body) =>
        Encoding.UTF8.GetBytes(
            "<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\"><head><title>T</title></head>"
                + $"<body>{Encoding.UTF8.GetString(body)}</body></html>"
        );

    // Kept for epubcheck where someone asks for them.
    private static byte[] Keep(string name, byte[] file)
    {
        if (Environment.GetEnvironmentVariable("DARKRAISE_EPUB_WRITTEN") is { Length: > 0 } folder)
            File.WriteAllBytes(Path.Combine(folder, name + ".epub"), file);
        return file;
    }

    private static EpubPackage Open(
        string metadata = "",
        string manifest = "",
        string spine = "",
        (string Path, byte[] Content)[]? files = null
    ) => EpubPackage.Open(new MemoryStream(Create(metadata, manifest, spine, files)), false);

    private static byte[] Create(
        string metadata = "",
        string manifest = "",
        string spine = "",
        (string Path, byte[] Content)[]? files = null,
        string spineAttributes = ""
    )
    {
        string opf = $"""
            <package version="3.0" unique-identifier="id" xmlns="http://www.idpf.org/2007/opf">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="id">{Identifier}</dc:identifier><dc:title>The Book</dc:title><dc:language>en</dc:language>
            {metadata}</metadata>
            <manifest><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/>{manifest}</manifest>
            <spine {spineAttributes}><itemref idref="one"/>{spine}</spine>
            </package>
            """;
        return EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: opf,
            addEntries: archive =>
            {
                EpubPackageFixture.Write(archive, "OEBPS/one.xhtml", Page("<p>One</p>"u8));
                foreach ((string path, byte[] content) in files ?? [])
                    EpubPackageFixture.Write(archive, path, content);
            }
        );
    }
}
