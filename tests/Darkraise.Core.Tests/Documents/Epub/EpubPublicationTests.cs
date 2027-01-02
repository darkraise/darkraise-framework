using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format;
using Darkraise.Documents.Epub.Overlays;
using Darkraise.Documents.Epub.Validation;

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

    [Fact]
    public void A_cover_takes_no_name_that_the_book_has()
    {
        byte[] file = Create(
            manifest: """
            <item id="cover-image" href="Cover.png" media-type="image/png"/>
            <item id="b" href="./cover-2.png" media-type="image/png"/>
            """,
            files: [("OEBPS/Cover.png", OnePixel), ("OEBPS/cover-2.png", OnePixel)]
        );
        var writer = new EpubWriter(EpubReader.Read(file));
        writer.SetCover([.. OnePixel, 1], ImageFormat.Png);
        writer.SetCover([.. OnePixel, 2], ImageFormat.Png);

        EpubBook book = EpubReader.Read(writer.Write());

        Assert.Equal([.. OnePixel, 2], book.CoverImage);
        Assert.Equal(
            ["./cover-2.png", "Cover.png", "cover-3.png"],
            book.Resources.Images.Select(one => one.Href).Order(StringComparer.Ordinal)
        );
        Assert.Equal(
            book.Format.Opf!.Manifest.Items.Count,
            book.Format.Opf.Manifest.Items.Select(item => item.Id).Distinct().Count()
        );
    }

    [Fact]
    public void The_cover_of_an_EPUB_2_is_named_by_a_meta_element()
    {
        byte[] file = CreateEpub2();
        var writer = new EpubWriter(EpubReader.Read(file));
        writer.SetCover([.. OnePixel, 1], ImageFormat.Png);
        writer.SetCover(OnePixel, ImageFormat.Png);

        byte[] written = Keep("cover2", writer.Write());

        Assert.Empty(Problems(written).Except(Problems(file)));
        EpubBook book = EpubReader.Read(written);
        Assert.Equal(OnePixel, book.CoverImage);
        OpfMetadataMeta meta = Assert.Single(book.Format.Opf!.Metadata.Metas, meta => meta.Name == "cover");
        Assert.Equal(meta.Text, Assert.Single(book.Format.Opf.Manifest.Items, item => item.Href == "cover.png").Id);
    }

    [Fact]
    public void A_page_that_a_book_calls_its_cover_stays_in_the_spine()
    {
        var writer = new EpubWriter(EpubReader.Read(CreateEpub2("<meta name=\"cover\" content=\"one\"/>")));
        writer.SetCover(OnePixel, ImageFormat.Png);

        EpubBook book = EpubReader.Read(writer.Write());

        Assert.Equal(OnePixel, book.CoverImage);
        Assert.Single(book.SpecialResources.HtmlInReadingOrder);
    }

    [Fact]
    public void A_book_that_cannot_be_written_leaves_the_file_as_it_was()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-epub-{Guid.NewGuid():N}.epub");
        try
        {
            byte[] before = Create();
            File.WriteAllBytes(path, before);
            EpubBook book = EpubReader.Read(path);
            // A name that leads out of the archive, which only the writing finds.
            book.Resources.Other.Add(
                new EpubByteFile
                {
                    AbsolutePath = "x",
                    Href = "../../../x",
                    MimeType = "text/plain",
                    Content = [1],
                }
            );

            Assert.Throws<InvalidOperationException>(() => EpubWriter.Write(book, path));

            Assert.Equal(before, File.ReadAllBytes(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void What_XML_does_not_allow_is_left_out_of_names()
    {
        var writer = new EpubWriter();
        writer.SetTitle("a\u0001b");
        writer.AddAuthor("Ann\u0002");
        writer.AddAuthor("Eve\u0002");
        writer.RemoveAuthor("Eve\u0002");
        writer.AddLanguage("en\uFFFF");
        writer.AddChapter("On\u0003e", Html("One"));

        EpubBook book = EpubReader.Read(writer.Write());

        Assert.Equal(("ab", "Ann", "One"), (book.Title, Assert.Single(book.Authors), book.TableOfContents[0].Title));
        Assert.Equal(["en"], book.Format.Opf!.Metadata.Languages);
        Assert.Throws<ArgumentNullException>(() => writer.SetTitle("\u0001"));
    }

    [Theory]
    [InlineData("<p>The caf&#233; was\nopen <b>H</b>ello  5&#8364;</p>", "The caf\u00E9 was open Hello 5\u20AC")]
    [InlineData("<h1>One</h1>\r\n<div><p>Two<br/>\n three</p> </div>four", "One\nTwo\nthree\nfour")]
    [InlineData("<p>a&nbsp;&mdash; b</p><!-- no --><style>p {}</style><script>x</script>", "a \u2014 b")]
    [InlineData("<pre>a\n  b</pre><ul><li>c</li><li>d</li></ul>", "a\n  b\nc\nd")]
    [InlineData("<table><tr><td>a</td><td>b</td></tr><tr><td>c</td></tr></table>", "a b\nc")]
    public void The_plain_text_of_a_book_has_all_its_letters(string body, string expected)
    {
        byte[] file = EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: Opf("", "", "", ""),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/one.xhtml", Page(Encoding.UTF8.GetBytes(body)))
        );

        Assert.Equal(expected, EpubReader.Read(file).ToPlainText());
    }

    [Fact]
    public void An_empty_document_has_no_plain_text()
    {
        byte[] file = Create(
            manifest: "<item id='two' href='two.xhtml' media-type='application/xhtml+xml'/>",
            spine: "<itemref idref='two'/>",
            files: [("OEBPS/two.xhtml", [])]
        );

        Assert.Equal("One", EpubReader.Read(file).ToPlainText());
    }

    [Theory]
    [InlineData("utf-16")]
    [InlineData("windows-1251")]
    public void Documents_are_read_in_the_encoding_they_have(string name)
    {
        Encoding encoding = CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name);
        byte[] file = Create(
            manifest: """
            <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="two" href="two.xhtml" media-type="application/xhtml+xml"/>
            """,
            spine: "<itemref idref='two'/>",
            files:
            [
                (
                    "OEBPS/nav.xhtml",
                    Encode("<nav epub:type='toc'><ol><li><a href='one.xhtml'>\u041E\u0434\u0438\u043D</a></li></ol></nav>")
                ),
                ("OEBPS/two.xhtml", Encode("<p>\u0414\u0432\u0430</p>")),
            ]
        );

        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);
        EpubBook book = EpubReader.Read(file);

        Assert.Equal("\u041E\u0434\u0438\u043D", Assert.Single(package.TableOfContents).Title);
        Assert.Contains("<p>\u0414\u0432\u0430</p>", package.ReadText("OEBPS/two.xhtml"), StringComparison.Ordinal);
        Assert.Equal("One\n\u0414\u0432\u0430", book.ToPlainText());

        EpubTextFile two = book.Resources.Html.Single(one => one.Href == "two.xhtml");
        two.TextContent = two.TextContent.Replace("</p>", "!</p>", StringComparison.Ordinal);
        Assert.Equal("\u0414\u0432\u0430!", XDocument.Load(new MemoryStream(two.Content)).Descendants().Last().Value);

        byte[] Encode(string body) =>
            [
                .. encoding.GetPreamble(),
                .. encoding.GetBytes(
                    $"<?xml version=\"1.0\" encoding=\"{name}\"?>" + Encoding.UTF8.GetString(Page(Encoding.UTF8.GetBytes(body)))
                ),
            ];
    }

    [Fact]
    public void A_file_that_many_items_name_counts_each_time_against_the_limit()
    {
        const string Items = """
            <item id="a" href="a.png" media-type="image/png"/>
            <item id="b" href="./a.png" media-type="image/png"/>
            <item id="c" href="././a.png" media-type="image/png"/>
            """;
        byte[] picture = new byte[20_000];
        new Random(1).NextBytes(picture);
        byte[] file = Create(manifest: Items, files: [("OEBPS/a.png", picture)]);

        Assert.Equal(3, EpubReader.Read(file).Resources.Images.Count);
        var error = Assert.Throws<EpubParseException>(() =>
            EpubReader.Read(file, options: new EpubPackageOptions(MaxExpandedBytes: 50_000))
        );
        Assert.Contains("total expanded size limit", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"windows-1251\"?><p/>", "<?xml version=\"1.0\" encoding=\"utf-8\"?><p/>")]
    [InlineData(
        " <?XML version='1.0' encoding = 'koi8-r' standalone='yes'?><p/>",
        " <?XML version='1.0' encoding = 'utf-8' standalone='yes'?><p/>"
    )]
    [InlineData("<?xml version=\"1.0\"?><p a=\" encoding='x'\"/>", "<?xml version=\"1.0\"?><p a=\" encoding='x'\"/>")]
    [InlineData("<p> encoding='x'</p>", "<p> encoding='x'</p>")]
    public void A_new_text_says_that_it_is_utf8(string text, string expected) => Assert.Equal(expected, Written(text));

    [Fact]
    public void A_new_text_of_many_encodings_is_taken_in_linear_time()
    {
        string text = "x" + string.Concat(Enumerable.Repeat(" encoding=\"a", 100_000));
        long start = Stopwatch.GetTimestamp();

        Assert.Equal(text, Written(text));

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5));
    }

    private static string Written(string text)
    {
        var file = new EpubTextFile
        {
            AbsolutePath = "/a.xhtml",
            Href = "a.xhtml",
            MimeType = "application/xhtml+xml",
            Content = [],
        };
        file.TextContent = text;
        return Encoding.UTF8.GetString(file.Content);
    }

    [Fact]
    public void Cleared_chapters_leave_no_link_to_them()
    {
        const string Nav = """
            <nav epub:type="toc"><ol><li><a href="one.xhtml">One</a></li></ol></nav>
            <nav epub:type="landmarks"><h2>Guide</h2><ol><li><a epub:type="toc" href="nav.xhtml#toc">Contents</a></li>
            <li><a epub:type="bodymatter" href="one.xhtml">Start</a></li></ol></nav>
            <nav epub:type="page-list"><ol><li><a href="one.xhtml#p1">1</a></li><li><a href="./one.xhtml#p2">2</a></li></ol></nav>
            """;
        const string Ncx = """
            <ncx version="2005-1" xmlns="http://www.daisy.org/z3986/2005/ncx/"><head><meta name="dtb:uid" content="urn:isbn:9780000000002"/></head>
            <docTitle><text>The Book</text></docTitle>
            <navMap><navPoint id="n1" playOrder="1"><navLabel><text>One</text></navLabel><content src="one.xhtml"/></navPoint></navMap>
            <pageList><pageTarget id="p1" type="normal" value="1" playOrder="2"><navLabel><text>1</text></navLabel><content src="one.xhtml#p1"/></pageTarget></pageList>
            </ncx>
            """;
        byte[] file = Create(
            manifest: """
            <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>
            <item id="two" href="two.xhtml" media-type="application/xhtml+xml" media-overlay="heard"/>
            <item id="heard" href="two.smil" media-type="application/smil+xml"/>
            """,
            spine: "<itemref idref='two'/>",
            files:
            [
                (
                    "OEBPS/nav.xhtml",
                    Page(
                        Encoding.UTF8.GetBytes(
                            Nav.Replace("epub:type=\"toc\"><ol>", "epub:type=\"toc\" id=\"toc\"><ol>", StringComparison.Ordinal)
                        )
                    )
                ),
                ("OEBPS/toc.ncx", Encoding.UTF8.GetBytes(Ncx)),
                ("OEBPS/two.xhtml", Page("<p>Two</p>"u8)),
                ("OEBPS/two.smil", "<smil/>"u8.ToArray()),
            ],
            spineAttributes: "toc='ncx'"
        );
        var writer = new EpubWriter(EpubReader.Read(file));
        writer.ClearChapters();
        writer.AddChapter("New", Html("New"));

        byte[] written = Keep("cleared", writer.Write());

        Assert.DoesNotContain(Problems(written), problem => problem.Contains("one.xhtml", StringComparison.Ordinal));
        EpubBook book = EpubReader.Read(written);
        Assert.Equal(["toc", "landmarks"], book.Format.Nav!.Body.Navs.Select(nav => nav.Type));
        Assert.Equal("Contents", book.Format.Nav.Body.Navs[1].Dom!.Descendants().Last().Value);
        Assert.Null(book.Format.Ncx!.PageList);
        Assert.DoesNotContain(book.Format.Opf!.Manifest.Items, item => item.Href == "two.smil");
        Assert.Equal(["New"], book.TableOfContents.Select(chapter => chapter.Title));
    }

    [Fact]
    public void Cleared_chapters_leave_no_heading_without_entries()
    {
        const string Nav = """
            <nav epub:type="toc"><ol><li><a href="one.xhtml">One</a></li></ol></nav>
            <nav epub:type="landmarks"><ol>
            <li><span>Gone</span><ol><li><span>Part</span><ol><li><a epub:type="bodymatter" href="one.xhtml">Start</a></li></ol></li></ol></li>
            <li><a href="one.xhtml">Kept</a><ol><li><a href="one.xhtml#a">A</a></li><li><a epub:type="toc" href="nav.xhtml">Contents</a></li></ol></li>
            <li><a href="nav.xhtml#b">Here</a><ol><li><a href="one.xhtml#b">B</a></li></ol></li>
            </ol></nav>
            <nav epub:type="page-list"><ol><li><span>All</span><ol><li><a href="one.xhtml#p1">1</a></li></ol></li></ol></nav>
            """;
        byte[] file = Create(
            manifest: "<item id='nav' href='nav.xhtml' media-type='application/xhtml+xml' properties='nav'/>",
            files: [("OEBPS/nav.xhtml", Page(Encoding.UTF8.GetBytes(Nav)))]
        );
        var writer = new EpubWriter(EpubReader.Read(file));

        writer.ClearChapters();
        writer.AddChapter("New", Html("New"));

        EpubBook book = EpubReader.Read(writer.Write());
        Assert.Equal(["toc", "landmarks"], book.Format.Nav!.Body.Navs.Select(nav => nav.Type));
        Assert.Equal(
            "<ol><li><span>Kept</span><ol><li><a type=\"toc\" href=\"nav.xhtml\">Contents</a></li></ol></li>"
                + "<li><a href=\"nav.xhtml#b\">Here</a></li></ol>",
            Bare(book.Format.Nav.Body.Navs[1].Dom!.Elements().Single()).ToString(SaveOptions.DisableFormatting)
        );

        static XElement Bare(XElement element) =>
            new(
                element.Name.LocalName,
                element
                    .Attributes()
                    .Where(one => !one.IsNamespaceDeclaration)
                    .Select(one => new XAttribute(one.Name.LocalName, one.Value)),
                element.Nodes().Select(node => node is XElement one ? Bare(one) : (object?)(node as XText)?.Value.Trim())
            );
    }

    [Theory]
    [InlineData("my chapter", "EPUB/my chapter.html")]
    [InlineData("1", "EPUB/1.html")]
    [InlineData("nav", "EPUB/nav.html")]
    [InlineData("text/50% & more", "EPUB/text/50% & more.html")]
    [InlineData("a%20b", "EPUB/a%20b.html")]
    [InlineData("100%25 more", "EPUB/100%25 more.html")]
    [InlineData("plain", "EPUB/plain.html")]
    public void A_chapter_may_have_any_file_name(string fileId, string path)
    {
        var writer = new EpubWriter();
        writer.SetTitle("T");
        writer.AddLanguage("en");
        EpubChapter chapter = writer.AddChapter("New", Html("New"), fileId);

        byte[] written = writer.Write();

        // A space in a name is allowed, and warned of.
        Assert.Empty(Problems(written).Where(problem => !problem.StartsWith("PKG-010", StringComparison.Ordinal)));
        using EpubPackage package = EpubPackage.Open(new MemoryStream(written), false);
        EpubPackageItem item = Assert.Single(package.Spine);
        Assert.Equal((path, chapter.Id), (item.AbsolutePath, item.Id));
        Assert.Equal(path, Assert.Single(package.TableOfContents).AbsolutePath);
        Assert.Equal(fileId == "plain", chapter.Id == fileId);
    }

    [Fact]
    public void Names_that_look_like_escaped_ones_are_told_apart()
    {
        var writer = new EpubWriter();
        writer.AddChapter("One", Html("One"));
        writer.AddFile("my%20style.css", "a {}", EpubContentType.Css);
        writer.AddFile("my style.css", "b {}", EpubContentType.Css);

        byte[] written = writer.Write();

        Assert.Equal(["a {}", "b {}"], EpubReader.Read(written).Resources.Css.Select(file => file.TextContent));
        using EpubPackage package = EpubPackage.Open(new MemoryStream(written), false);
        Assert.Equal("a {}", package.ReadText("EPUB/my%2520style.css"));
        Assert.Equal("b {}", package.ReadText("EPUB/my%20style.css"));
        EpubPackageItem[] items = [.. package.Manifest.Where(item => item.ContentType == EpubContentType.Css)];
        Assert.Equal(["EPUB/my%20style.css", "EPUB/my style.css"], items.Select(item => item.AbsolutePath));
        Assert.Equal(["a {}", "b {}"], items.Select(package.ReadText));
        Assert.Equal("a {}"u8.ToArray(), package.ReadItem(items[0]));
        using Stream opened = package.OpenItem(items[1]);
        Assert.Equal('b', opened.ReadByte());
    }

    // Older books have such names, which are not right.
    [Theory]
    [InlineData("my%20style.css")]
    [InlineData("my style.css")]
    public void A_file_whose_name_is_escaped_in_the_archive_is_found(string href)
    {
        byte[] file = Create(
            manifest: $"<item id='s' href='{href}' media-type='text/css'/>",
            files: [("OEBPS/my%20style.css", "p {}"u8.ToArray())]
        );

        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);

        Assert.Equal("p {}", package.ReadText($"OEBPS/{href}"));
        Assert.Equal("p {}", Assert.Single(EpubReader.Read(file).Resources.Css).TextContent);
    }

    [Theory]
    [InlineData("nav.xhtml", "nav.xhtml")]
    [InlineData("./nav.xhtml", "nav.xhtml")]
    [InlineData("Nav.xhtml", "nav.xhtml")]
    [InlineData("./a/%2E/nav.xhtml", "a/nav.xhtml")]
    public void The_table_of_contents_is_found_however_its_address_is_written(string href, string entry)
    {
        byte[] file = EpubPackageFixture.CreateWithPackageDocuments(
            containerXml: EpubPackageFixture.DefaultContainerXml.Replace("OEBPS/", "", StringComparison.Ordinal),
            opfXml: null,
            addEntries: archive =>
            {
                EpubPackageFixture.Write(
                    archive,
                    "content.opf",
                    Opf("", $"<item id='nav' href='{href}' media-type='application/xhtml+xml' properties='nav'/>", "", "")
                );
                EpubPackageFixture.Write(archive, "one.xhtml", Page("<p>One</p>"u8));
                EpubPackageFixture.Write(
                    archive,
                    entry,
                    Page("<nav epub:type='toc'><ol><li><a href='/one.xhtml'>One</a></li></ol></nav>"u8)
                );
            }
        );
        var writer = new EpubWriter(EpubReader.Read(file));

        writer.AddChapter("Two", Html("Two"));

        Assert.Equal(["One", "Two"], EpubReader.Read(writer.Write()).TableOfContents.Select(chapter => chapter.Title));
    }

    [Fact]
    public void A_package_document_that_says_ASCII_may_be_UTF8()
    {
        byte[] file = EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: "<?xml version=\"1.0\" encoding=\"us-ascii\"?>"
                + Opf("", "", "", "").Replace("The Book", "Caf\u00E9", StringComparison.Ordinal),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/one.xhtml", Page("<p>One</p>"u8))
        );

        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);

        Assert.Equal("Caf\u00E9", package.Title);
    }

    [Theory]
    [InlineData("a.css")]
    [InlineData("./A.css")]
    [InlineData("../EPUB/a.css")]
    [InlineData("package.opf")]
    [InlineData("../mimetype")]
    [InlineData("nav.xhtml")]
    [InlineData("../../out.css")]
    [InlineData("a/../b.css")]
    [InlineData("one.html")]
    public void A_file_of_a_name_that_is_taken_or_leads_out_is_refused(string name)
    {
        var writer = new EpubWriter();
        writer.AddFile("a.css", "p {}", EpubContentType.Css);
        writer.AddChapter("One", Html("One"), "one");

        Assert.Throws<ArgumentException>(() => writer.AddFile(name, "p {}", EpubContentType.Css));
        Assert.Throws<ArgumentException>(() => writer.AddChapter("Two", Html("Two"), "one"));

        writer.AddFile("../a.css", "p {}", EpubContentType.Css);
        Assert.Equal(2, EpubReader.Read(writer.Write()).Resources.Css.Count);
    }

    [Theory]
    [InlineData("content.opf")]
    [InlineData("./Content.opf")]
    [InlineData("../mimetype")]
    [InlineData("../META-INF/container.xml")]
    [InlineData("toc.ncx")]
    [InlineData("./nav.xhtml")]
    public void A_file_that_the_writer_makes_is_written_once(string href)
    {
        byte[] file = Create(
            manifest: $"""
            <item id="nav" href="nav.xhtml" media-type="application/xhtml+xml" properties="nav"/>
            <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/>
            <item id="again" href="{href}" media-type="application/xml"/>
            """,
            files:
            [
                ("mimetype", "application/epub+zip"u8.ToArray()),
                (
                    "OEBPS/toc.ncx",
                    "<ncx version='2005-1' xmlns='http://www.daisy.org/z3986/2005/ncx/'><head/><docTitle><text>T</text></docTitle><navMap/></ncx>"u8.ToArray()
                ),
                ("OEBPS/nav.xhtml", Page("<nav epub:type='toc'><ol><li><a href='one.xhtml'>One</a></li></ol></nav>"u8)),
            ],
            spineAttributes: "toc='ncx'"
        );

        var writer = new EpubWriter(EpubReader.Read(file));
        writer.AddChapter("Two", Html("Two"));

        Assert.Equal(["One", "Two"], EpubReader.Read(writer.Write()).TableOfContents.Select(chapter => chapter.Title));
    }

    [Fact]
    public void A_book_whose_container_begins_its_path_with_a_slash_can_be_copied()
    {
        byte[] file = EpubPackageFixture.CreateWithPackageDocuments(
            containerXml: EpubPackageFixture.DefaultContainerXml.Replace("\"OEBPS/", "\"/OEBPS/", StringComparison.Ordinal)
        );

        EpubBook copy = EpubWriter.MakeCopy(EpubReader.Read(file));

        Assert.Equal("/OEBPS/content.opf", copy.Format.Paths.OpfAbsolutePath);
    }

    [Fact]
    public void A_file_declared_twice_is_written_once()
    {
        const string Item = "<item id='s{0}' href='style.css' media-type='text/css'/>";
        byte[] file = Create(
            manifest: Item.Replace("{0}", "1", StringComparison.Ordinal) + Item.Replace("{0}", "2", StringComparison.Ordinal),
            files: [("OEBPS/style.css", "p {}"u8.ToArray())]
        );

        EpubBook copy = EpubWriter.MakeCopy(EpubReader.Read(file));

        Assert.Equal(2, copy.Resources.Css.Count);
    }

    [Theory]
    [InlineData(8, 1)]
    [InlineData(10, 97)]
    public void A_file_that_cannot_be_unpacked_is_an_error_of_the_book(int field, byte value)
    {
        byte[] file = Create();
        // In the central directory the flags and the method lie at 8 and 10, in the header of the file itself two bytes earlier.
        foreach (
            (byte[] signature, int nameAt, int at) in new[]
            {
                ("PK\u0001\u0002"u8.ToArray(), 46, field),
                ("PK\u0003\u0004"u8.ToArray(), 30, field - 2),
            }
        )
        {
            int start = 0;
            while (!file.AsSpan(start).StartsWith(signature) || !file.AsSpan(start + nameAt).StartsWith("OEBPS/one.xhtml"u8))
                start++;
            file[start + at] = value;
        }

        using EpubPackage package = EpubPackage.Open(new MemoryStream(file), false);

        Assert.Throws<EpubParseException>(() => package.ReadItem("OEBPS/one.xhtml"));
        Assert.Throws<EpubParseException>(() => ((IBook)package).ReadResource("OEBPS/one.xhtml"));
        Assert.Throws<EpubParseException>(() =>
        {
            using Stream stream = package.OpenItem("OEBPS/one.xhtml");
            stream.CopyTo(Stream.Null);
        });
        Assert.NotEmpty(package.ReadItem("OEBPS/content.opf"));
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

    private static string[] Problems(byte[] file) =>
        [
            .. EpubValidator
                .Validate(new MemoryStream(file))
                .Findings.Where(finding => finding.Severity > EpubSeverity.Usage)
                .Select(finding => $"{finding.Id} {finding.Path}({finding.Line},{finding.Column}): {finding.Message}"),
        ];

    private static byte[] CreateEpub2(string metadata = "") =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: $"""
            <package version="2.0" unique-identifier="id" xmlns="http://www.idpf.org/2007/opf">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="id">{Identifier}</dc:identifier><dc:title>The Book</dc:title><dc:language>en</dc:language>
            {metadata}</metadata>
            <manifest><item id="one" href="chapter.xhtml" media-type="application/xhtml+xml"/>
            <item id="ncx" href="toc.ncx" media-type="application/x-dtbncx+xml"/></manifest>
            <spine toc="ncx"><itemref idref="one"/></spine>
            </package>
            """,
            addEntries: archive =>
                EpubPackageFixture.Write(
                    archive,
                    "OEBPS/toc.ncx",
                    $"""
                    <ncx version="2005-1" xmlns="http://www.daisy.org/z3986/2005/ncx/">
                    <head><meta name="dtb:uid" content="{Identifier}"/></head><docTitle><text>The Book</text></docTitle>
                    <navMap><navPoint id="n1" playOrder="1"><navLabel><text>One</text></navLabel><content src="chapter.xhtml"/></navPoint></navMap>
                    </ncx>
                    """
                )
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
        return EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: Opf(metadata, manifest, spine, spineAttributes),
            addEntries: archive =>
            {
                EpubPackageFixture.Write(archive, "OEBPS/one.xhtml", Page("<p>One</p>"u8));
                foreach ((string path, byte[] content) in files ?? [])
                    EpubPackageFixture.Write(archive, path, content);
            }
        );
    }

    private static string Opf(string metadata, string manifest, string spine, string spineAttributes) =>
        $"""
            <package version="3.0" unique-identifier="id" xmlns="http://www.idpf.org/2007/opf">
            <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
            <dc:identifier id="id">{Identifier}</dc:identifier><dc:title>The Book</dc:title><dc:language>en</dc:language>
            {metadata}</metadata>
            <manifest><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/>{manifest}</manifest>
            <spine {spineAttributes}><itemref idref="one"/>{spine}</spine>
            </package>
            """;
}
