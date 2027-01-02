using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.FictionBook;
using Darkraise.Imaging;

namespace Darkraise.Tests.Documents.FictionBook;

public class FictionBookConversionTests
{
    private static readonly XNamespace s_book = "http://www.gribuser.ru/xml/fictionbook/2.0";

    [Fact]
    public void A_book_becomes_an_epub_without_faults()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        var file = new MemoryStream();

        EpubWriter.Write(book, file, TestContext.Current.CancellationToken);

        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        Assert.DoesNotContain(report.Findings, finding => finding.Severity is not EpubSeverity.Usage);
        using EpubPackage epub = EpubPackage.Open(new MemoryStream(file.ToArray()), false);
        Assert.Equal(book.Metadata.Title, epub.Metadata.Title);
        Assert.Equal(book.Metadata.Contributors, epub.Metadata.Contributors);
        Assert.Equal(book.Metadata.Series, epub.Metadata.Series);
        Assert.Equal(["One", "Two", "Notes"], ((IBook)epub).Navigation.Select(item => item.Title));
        Assert.Equal("EPUB/images/picture.png", ((IBook)epub).CoverPath);
    }

    [Fact]
    public void Titles_of_nothing_but_spaces_still_give_an_epub_without_faults()
    {
        const string Text = """
            <FictionBook xmlns="http://www.gribuser.ru/xml/fictionbook/2.0"><description><title-info><genre>prose</genre>
            <author><nickname>N</nickname></author><book-title>&#160;</book-title><lang>en</lang></title-info></description>
            <body><section><title><p>&#160;</p></title><p>x</p></section></body></FictionBook>
            """;
        using FictionBookFile book = FictionBookFile.Read(System.Text.Encoding.UTF8.GetBytes(Text));
        var file = new MemoryStream();

        EpubWriter.Write(book, file, TestContext.Current.CancellationToken);

        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        Assert.DoesNotContain(report.Findings, finding => finding.Severity is EpubSeverity.Error or EpubSeverity.Fatal);
    }

    [Fact]
    public void A_book_comes_back_from_an_epub()
    {
        using FictionBookFile book = FictionBookFile.Read(FictionBookFixture.Bytes);
        var file = new MemoryStream();
        EpubWriter.Write(book, file, TestContext.Current.CancellationToken);
        using EpubPackage epub = EpubPackage.Open(new MemoryStream(file.ToArray()), false);

        XElement root = Convert(epub);

        XElement[] sections = [.. root.Element(s_book + "body")!.Elements(s_book + "section")];
        Assert.Equal(["The Bookof Tests", "One", "Two"], sections.Select(one => one.Element(s_book + "title")!.Value));
        XElement one = sections[1];
        Assert.Equal(
            ["title", "epigraph", "p", "empty-line", "image", "subtitle", "cite", "table"],
            one.Elements().Select(element => element.Name.LocalName)
        );
        Assert.Equal(2, one.Descendants(s_book + "v").Count());
        Assert.Equal("text-author", one.Element(s_book + "cite")!.Elements().Last().Name.LocalName);
        XElement note = one.Element(s_book + "p")!.Element(s_book + "a")!;
        Assert.Equal("note", (string?)note.Attribute("type"));
        XElement notes = root.Elements(s_book + "body").Last();
        Assert.Equal(("notes", "Notes"), ((string?)notes.Attribute("name"), notes.Element(s_book + "title")!.Value));
        XElement text = Assert.Single(notes.Elements(s_book + "section"));
        Assert.Equal("#" + (string?)text.Attribute("id"), note.Attributes().Single(link => link.Name.LocalName == "href").Value);
        Assert.Equal("1What the note says.", text.Value);
        Assert.Equal(
            ["p", "section"],
            sections[2]
                .Elements(s_book + "section")
                .Select(inner => inner.Elements().First().Name.LocalName == "p" ? "p" : "section")
        );
    }

    [Fact]
    public void Headings_make_sections_and_other_blocks_become_paragraphs()
    {
        using var book = new PageBook(
            """
            <h1 id="top">A</h1><p>one<br/>two</p>
            <h2>A1</h2><ul><li>x</li><li><p id="li">y</p><ol start="3"><li>z</li></ol></li></ul>
            <h2>A2</h2><blockquote><blockquote><p>q</p></blockquote></blockquote><pre>a  b
            c</pre>
            <h1>B</h1>loose <b>text</b><div>next <a href="#li">y</a> <a href="#none">n</a> <a href="other.xhtml">o</a></div>
            <p>Note<a epub:type="noteref" href="#f"><sup id="r">*</sup></a></p><p><a id="f"/>* The note. <a href="#r">back</a></p>
            <img src="gone.png" alt="gone"/><script>no()</script>
            """
        );

        XElement body = Convert(book).Element(s_book + "body")!;

        Assert.Equal(
            "[A|one|two|[A1|•\u00A0x|•\u00A0y|3.\u00A0z][A2|q|a\u00A0\u00A0b|c]][B|loose text|next y n o|Note*|gone]",
            Shorten(body)
        );
        XElement link = body.Descendants(s_book + "a").First();
        Assert.Equal("li", (string?)body.Descendants(s_book + "p").Single(line => line.Value == "•\u00A0y").Attribute("id"));
        Assert.Equal("#li", link.Attributes().Single(one => one.Name.LocalName == "href").Value);
        Assert.Equal("* The note.", Assert.Single(body.ElementsAfterSelf(s_book + "body").Elements()).Value.Trim());

        static string Shorten(XElement parent) =>
            string.Concat(
                parent
                    .Elements(s_book + "section")
                    .Select(section =>
                    {
                        // What stands before other sections is a section too.
                        IEnumerable<string> lines = section
                            .Elements()
                            .SelectMany(one =>
                                one.Name.LocalName == "section" && one.Element(s_book + "title") is null ? one.Elements() : [one]
                            )
                            .Where(one => one.Name.LocalName != "section")
                            .Select(one => one.Value);
                        string inner = Shorten(
                            new XElement(
                                "x",
                                section.Elements(s_book + "section").Where(one => one.Element(s_book + "title") is not null)
                            )
                        );
                        return $"[{string.Join('|', lines)}{(inner.Length > 0 ? "|" : "")}{inner}]";
                    })
            );
    }

    [Fact]
    public void Poems_in_poems_are_converted_once()
    {
        const int Depth = 60;
        string open = string.Concat(
            Enumerable.Repeat("<div class=\"poem\"><div class=\"stanza\"><p class=\"v\">a</p><div class=\"v\">", Depth)
        );
        string close = string.Concat(Enumerable.Repeat("</div></div><p>no poem</p></div>", Depth));
        using var book = new PageBook(open + "x" + close);

        XElement body = Convert(book).Element(s_book + "body")!;

        Assert.Equal(Depth, body.Descendants(s_book + "p").Count(line => line.Value == "a"));
        Assert.Empty(body.Descendants(s_book + "poem"));
    }

    [Fact]
    public void Links_that_lead_nowhere_become_text()
    {
        XElement body = Convert(
                new PageBook(
                    "<p>a <a href='gone.xhtml'>b <a href='gone.xhtml#a'>c <b>d</b></a></a> e</p><p><a href='#t'>f</a></p><p id='t'>g</p>"
                )
            )
            .Element(s_book + "body")!;

        Assert.Equal(["a b c d e", "f", "g"], body.Descendants(s_book + "p").Select(line => line.Value));
        Assert.Equal("f", Assert.Single(body.Descendants(s_book + "a")).Value);
    }

    [Fact]
    public void Many_links_that_lead_nowhere_are_taken_out_in_linear_time()
    {
        const int Count = 100_000;
        var book = new PageBook(
            $"<p>{string.Concat(Enumerable.Repeat("<b>a</b>", Count))}{string.Concat(Enumerable.Repeat("<a href='gone.xhtml'>b</a>", Count))}</p>"
        );
        long start = Stopwatch.GetTimestamp();

        XElement line = Convert(book).Element(s_book + "body")!.Descendants(s_book + "p").Single();

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20));
        Assert.Equal(new string('a', Count) + new string('b', Count), line.Value);
    }

    private static XElement Convert(IBook book)
    {
        using FictionBookFile made = FictionBookFile.From(book, TestContext.Current.CancellationToken);
        var saved = new MemoryStream();
        made.Save(saved);
        return XDocument.Load(new MemoryStream(saved.ToArray()), LoadOptions.PreserveWhitespace).Root!;
    }

    private sealed class PageBook(string body) : IBook
    {
        public BookMetadata Metadata { get; } = new();

        public IReadOnlyList<BookSection> Sections { get; } = [new("a.xhtml", "application/xhtml+xml")];

        public IReadOnlyList<BookResource> Resources { get; } =
        [new("a.xhtml", "application/xhtml+xml"), new("gone.png", "image/png")];

        public IReadOnlyList<BookNavigationItem> Navigation => [];

        public string? CoverPath => null;

        public byte[] ReadResource(string path) =>
            path == "a.xhtml"
                ? Encoding.UTF8.GetBytes(
                    $"<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\"><body>{body}</body></html>"
                )
                : throw new MalformedFileException("It is not there.");

        public void Dispose() { }
    }
}
