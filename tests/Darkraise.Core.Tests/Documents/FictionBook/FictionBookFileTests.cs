using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.FictionBook;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.FictionBook;

public class FictionBookFileTests
{
    private static readonly XNamespace s_book = "http://www.gribuser.ru/xml/fictionbook/2.0";

    [Fact]
    public void A_book_tells_what_it_is()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        BookMetadata metadata = book.Metadata;

        Assert.False(book.IsRepaired);
        Assert.Equal("The Book of Tests", metadata.Title);
        Assert.Equal(
            [
                new("Anna B. Clark", "aut", "Clark, Anna B."),
                new("Dee"),
                new("Tom Ray", "trl", "Ray, Tom"),
                new BookContributor("maker", "mrk"),
            ],
            metadata.Contributors
        );
        Assert.Equal(["en"], metadata.Languages);
        Assert.Equal([new("ABC-1"), new BookIdentifier("978-0-00-000000-2", "ISBN")], metadata.Identifiers);
        Assert.Equal(["sf", "adventure", "testing", "books"], metadata.Subjects);
        Assert.Equal("What it is about.\nAnd more.", metadata.Description);
        Assert.Equal(("House", "2019"), (metadata.Publisher, metadata.Published));
        Assert.Equal(new DateTimeOffset(2020, 2, 3, 0, 0, 0, TimeSpan.Zero), metadata.Modified);
        Assert.Equal(new BookSeries("Tests", 3), metadata.Series);
        Assert.Equal("images/picture.png", book.CoverPath);
        Assert.Equal(Convert.FromBase64String(FictionBookFixture.Picture), book.ReadResource("images/picture.png"));
    }

    [Fact]
    public void Its_sections_are_documents()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);

        Assert.Equal([true, true, true, false], book.Sections.Select(section => section.IsLinear));
        Assert.Equal(["One", "Two", "Notes"], book.Navigation.Select(item => item.Title));
        BookNavigationItem inside = Assert.Single(book.Navigation[1].Children);
        Assert.Equal(("Inside", "text/0003.xhtml"), (inside.Title, inside.Path));
        string one = Read(book, 1),
            two = Read(book, 2),
            notes = Read(book, 3);
        Assert.Contains("<h1>The Book<br />of Tests</h1>", Read(book, 0), StringComparison.Ordinal);
        Assert.Contains("<strong>strong <em>both</em></strong>", one, StringComparison.Ordinal);
        Assert.Contains("<a href=\"0004.xhtml#n1\" epub:type=\"noteref\">[1]</a>", one, StringComparison.Ordinal);
        Assert.Contains("<p class=\"v\">Second line</p>", one, StringComparison.Ordinal);
        Assert.Contains("<img src=\"../images/picture.png\" alt=\"A dot\" title=\"Dot\" />", one, StringComparison.Ordinal);
        Assert.Contains("<td colspan=\"2\" style=\"text-align: right;\">Cell</td>", one, StringComparison.Ordinal);
        Assert.Contains($"id=\"{inside.Fragment}\"", two, StringComparison.Ordinal);
        Assert.Contains("<a href=\"0002.xhtml#said\">there</a>", two, StringComparison.Ordinal);
        Assert.Contains("<aside epub:type=\"footnote\" id=\"n1\">", notes, StringComparison.Ordinal);
    }

    [Fact]
    public void Old_books_have_other_encodings()
    {
        Encoding cyrillic = CodePagesEncodingProvider.Instance.GetEncoding(1251)!;
        string text = FictionBookFixture.Wrap("<body><section><p>Привет</p></section></body>");
        byte[] declared = cyrillic.GetBytes(text.Replace("utf-8", "windows-1251", StringComparison.Ordinal)),
            wrong = cyrillic.GetBytes(text);
        byte[][] files = [declared, wrong, Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(text)).ToArray()];

        foreach (byte[] file in files)
        {
            using FictionBookFile book = FictionBookFile.Read(file);
            Assert.Contains("<p>Привет</p>", Read(book, 0), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Damaged_books_are_mended()
    {
        string text = """
            <FictionBook><description><title-info><book-title>Tom & Jerry</title-info></description>
            <body><section><title><p>One</title><p>A &nbsp; B <emphasis>C</p><p>D <1 E &#0;</section>
            <section><p>Seen <a l:href="#x">x</a>
            """;

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.True(book.IsRepaired);
        Assert.Equal("Tom & Jerry", book.Metadata.Title);
        Assert.Equal(2, book.Sections.Count);
        Assert.Contains("<p>A \u00A0 B <em>C</em></p><p>D &lt;1 E ", Read(book, 0), StringComparison.Ordinal);
        Assert.Contains("Seen <span>x</span>", Read(book, 1), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(100_000)]
    [InlineData(300)]
    public void Elements_that_lie_too_deep_do_not_end_the_reading(int depth)
    {
        string deep = string.Concat(Enumerable.Repeat("<section>", depth)) + "<p>Deep</p>";
        string closed = deep + string.Concat(Enumerable.Repeat("</section>", depth));

        foreach (string text in (string[])[deep, closed])
        {
            using FictionBookFile book = FictionBookFile.Read(
                Encoding.UTF8.GetBytes(FictionBookFixture.Wrap($"<body>{text}</body>"))
            );
            Assert.True(book.IsRepaired);
            Assert.NotEmpty(book.Sections);
            using FictionBookFile again = FictionBookFile.From(book);
            Assert.NotEmpty(again.Sections);
        }
    }

    [Fact]
    public void Identifiers_that_clash_get_numbers()
    {
        const string Pictures =
            "<binary id=\"picture-1\">iVBORw0KGgo=</binary><binary id=\"x\">iVBORw0KGgo=</binary><binary id=\"X\">iVBORw0KGgo=</binary>";
        string text = FictionBookFixture
            .Wrap("<body><section id=\"id-1\"><p id=\"id-2\">a</p><p id=\"x\">b</p><p id=\"x\">c</p></section></body>")
            .Replace("</FictionBook>", Pictures + "</FictionBook>", StringComparison.Ordinal);

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.Contains("id=\"id-3\">c<", Read(book, 0), StringComparison.Ordinal);
        Assert.Equal(
            ["images/picture.png", "images/picture-1.png", "images/x.png", "images/picture-2.png"],
            book.Resources.Where(file => file.MediaType == "image/png").Select(file => file.Path)
        );
    }

    [Fact]
    public void What_a_link_points_to_is_there_even_when_it_is_not_shown()
    {
        string text = FictionBookFixture.Wrap(
            "<body><section><image><cite id=\"lost\"><p>a</p></cite></image><p>b</p></section>"
                + "<section><p><a l:href=\"#lost\">c</a></p></section></body>"
        );

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.Contains("<span id=\"lost\"", Read(book, 0), StringComparison.Ordinal);
        Assert.Contains("0001.xhtml#lost", Read(book, 1), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("utf-7")]
    [InlineData("no-such-encoding")]
    public void An_encoding_that_cannot_be_used_is_read_as_UTF8(string name)
    {
        string text =
            $"<?xml version=\"1.0\" encoding=\"{name}\"?><FictionBook><body><section><p>één</p></section></body></FictionBook>";

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.Contains("één", Read(book, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void A_book_may_be_packed()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        var packed = new MemoryStream();
        book.Save(packed, isPacked: true);

        using FictionBookFile again = FictionBookFile.Read(packed.ToArray());

        Assert.Equal(book.Metadata.Title, again.Metadata.Title);
        Assert.Equal(Read(book, 1), Read(again, 1));
    }

    [Fact]
    public void Limits_and_other_files_are_refused()
    {
        var small = new FictionBookOptions(100);
        var packed = new MemoryStream();
        using (var archive = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            using Stream entry = archive.CreateEntry("a.fb2").Open();
            entry.Write(new byte[100_000]);
        }

        Assert.Throws<LimitExceededException>(() => FictionBookFile.Read(FictionBookFixture.Bytes, small));
        Assert.Throws<LimitExceededException>(() => FictionBookFile.Read(new MemoryStream(FictionBookFixture.Bytes), small));
        Assert.Throws<LimitExceededException>(() => FictionBookFile.Read(packed.ToArray(), new FictionBookOptions(1000)));
        Assert.Throws<MalformedFileException>(() => FictionBookFile.Read("<html/>"u8.ToArray()));
        Assert.Throws<MalformedFileException>(() => FictionBookFile.Read([]));
        Assert.Throws<MalformedFileException>(() => FictionBookFile.Read("PK\u0003\u0004nothing"u8.ToArray()));
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        Assert.Throws<MalformedFileException>(() => book.ReadResource("nowhere"));
    }

    [Fact]
    public void Changed_metadata_leaves_the_rest_as_it_was()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        BookMetadata metadata = book.Metadata with
        {
            Title = "Another",
            Subtitle = "Second",
            Contributors = [new("Eve Fox"), new("Li")],
            Published = "2021-05-06",
            Rights = "Free",
            Series = new BookSeries("Others", 1.5),
        };

        book.SetMetadata(metadata);
        book.SetCover([0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg");

        var saved = new MemoryStream();
        book.Save(saved);
        using FictionBookFile again = FictionBookFile.Read(saved.ToArray());
        Assert.False(again.IsRepaired);
        BookMetadata now = again.Metadata;
        Assert.Equal(("Another", "Second", "Free", "2021"), (now.Title, now.Subtitle, now.Rights, now.Published));
        Assert.Equal(
            [new("Eve Fox", "aut", "Fox, Eve"), new BookContributor("Li")],
            now.Contributors.Where(one => one.Role == "aut")
        );
        Assert.Equal(new BookSeries("Others", 1.5), now.Series);
        Assert.Equal(metadata.Subjects, now.Subjects);
        Assert.Equal("images/cover.jpg", again.CoverPath);
        XElement info = XDocument.Load(new MemoryStream(saved.ToArray())).Descendants(s_book + "title-info").Single();
        Assert.Equal("fr", info.Element(s_book + "src-lang")!.Value);
        Assert.NotNull(info.Element(s_book + "annotation")!.Element(s_book + "p")!.Element(s_book + "strong"));
    }

    [Fact]
    public void A_replaced_cover_leaves_no_picture_that_nothing_shows()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0];
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        int before = book.Resources.Count;

        for (byte i = 0; i < 3; i++)
            book.SetCover([.. jpeg, i], "image/jpeg");

        // The first cover is a picture of the text too.
        Assert.Equal(before + 1, book.Resources.Count);
        Assert.Contains(book.Resources, one => one.Path == "images/picture.png");
        Assert.Equal([.. jpeg, 2], book.ReadResource(book.CoverPath!));
    }

    [Theory]
    [InlineData(24, false)]
    [InlineData(25, false)]
    [InlineData(26, false)]
    [InlineData(25, true)]
    [InlineData(26, true)]
    public void A_picture_is_read_to_its_last_byte(int length, bool hasStraySign)
    {
        byte[] picture = [0xFF, 0xD8, 0xFF, 0xE0, .. Enumerable.Range(1, length - 4).Select(one => (byte)one)];
        string data = Convert.ToBase64String(picture);
        data = hasStraySign ? data.Insert(10, "*") : data.TrimEnd('=');
        string text = FictionBookFixture.Whole.Replace(FictionBookFixture.Picture, data, StringComparison.Ordinal);

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.Equal(picture, book.ReadResource(book.CoverPath!));
    }

    [Theory]
    [InlineData("/9j/4AECAwQFBgcICQo=", "/9j/4AECAwQFBgcICQp=")]
    [InlineData("/9j/4AECAwQFBgcICQ==", "/9j/4AECAwQFBgcICR==")]
    [InlineData("/9j/4AECAwQFBgcICQ==", "/9j/4AEC*AwQFBgcICR==")]
    public void A_picture_whose_last_letter_tells_too_much_is_read(string exact, string loose)
    {
        string text = FictionBookFixture.Whole.Replace(FictionBookFixture.Picture, loose, StringComparison.Ordinal);

        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        Assert.Equal(Convert.FromBase64String(exact), book.ReadResource(book.CoverPath!));
    }

    // The format has no direction, only languages.
    [Theory]
    [InlineData("he", " dir=\"rtl\"", "<p>a</p><p lang=\"ru\" xml:lang=\"ru\" dir=\"ltr\">b</p>")]
    [InlineData("ar-EG", " dir=\"rtl\"", "<p>a</p><p lang=\"ru\" xml:lang=\"ru\" dir=\"ltr\">b</p>")]
    [InlineData("az-Arab-IR", " dir=\"rtl\"", "<p>a</p><p lang=\"ru\" xml:lang=\"ru\" dir=\"ltr\">b</p>")]
    [InlineData("yi-Latn", "", "<p>a</p><p lang=\"ru\" xml:lang=\"ru\">b</p>")]
    [InlineData("en", "", "<p>a</p><p lang=\"ru\" xml:lang=\"ru\">b</p>")]
    public void A_page_runs_as_its_language_is_written(string language, string root, string lines)
    {
        string text = FictionBookFixture
            .Wrap("<body><section><p>a</p><p xml:lang=\"ru\">b</p></section></body>")
            .Replace("<lang>en</lang>", $"<lang>{language}</lang>");
        using FictionBookFile book = FictionBookFile.Read(Encoding.UTF8.GetBytes(text));

        string page = Read(book, 0);

        Assert.Contains($"xml:lang=\"{language}\"{root} xmlns=\"", page);
        Assert.Contains(lines, page);
    }

    [Fact]
    public void A_part_in_another_language_runs_its_own_way()
    {
        using FictionBookFile book = FictionBookFile.Read(
            Encoding.UTF8.GetBytes(
                FictionBookFixture.Wrap("<body><section xml:lang=\"fa\"><p>a</p><p xml:lang=\"en\">b</p></section></body>")
            )
        );

        Assert.Contains(
            "lang=\"fa\" xml:lang=\"fa\" dir=\"rtl\"><p>a</p><p lang=\"en\" xml:lang=\"en\" dir=\"ltr\">b</p>",
            Read(book, 0)
        );
    }

    private static string Read(FictionBookFile book, int section) =>
        Encoding.UTF8.GetString(book.ReadResource(book.Sections[section].Path));
}
