using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.Djvu;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Djvu;

public sealed class DjvuBookTests
{
    [Fact]
    public void An_EPUB_of_a_document_has_its_pages_text_links_and_contents()
    {
        using DjvuDocument document = Open("document.djvu");
        string[] texts = [.. document.Pages.Select(page => page.GetText().Text)];
        using IBook book = new DjvuBook(document, title: "Scan");
        using var stream = new MemoryStream();

        EpubWriter.Write(book, stream);

        stream.Position = 0;
        Assert.Empty(EpubValidator.Validate(stream).Findings.Where(one => one.Severity >= EpubSeverity.Warning));
        stream.Position = 0;
        using IBook epub = EpubPackage.Open(stream, leaveOpen: true);
        Assert.Equal("Scan", epub.Metadata.Title);
        Assert.Equal(3, epub.Sections.Count);
        Assert.True(epub.Sections.All(section => section.IsFixedLayout));
        Assert.Equal(texts, epub.Sections.Select(section => Body(epub, section).Value));
        Assert.Equal(["page-0002.xhtml", "http://example.com/x"], Links(epub, 0));
        Assert.Equal(("First \"part\"", epub.Sections[0].Path), (epub.Navigation[0].Title, epub.Navigation[0].Path));
        Assert.Equal(epub.Sections[1].Path, Assert.Single(epub.Navigation[0].Children).Path);
        // The first page has only ink, and the others have colours.
        Assert.EndsWith("images/page-0001.png", epub.CoverPath, StringComparison.Ordinal);
        Assert.Equal(
            ["image/png", "image/jpeg", "image/jpeg"],
            epub.Resources.Select(one => one.MediaType).Where(type => type.StartsWith("image/", StringComparison.Ordinal))
        );
    }

    [Fact]
    public void A_page_that_was_scanned_finer_than_asked_is_smaller()
    {
        using DjvuDocument document = Open("document.djvu");
        DjvuPage page = document.Pages[0];
        using var book = new DjvuBook(document, new DjvuBookOptions { MaxDpi = page.Dpi / 2 });

        ImageInfo picture = Identify(book.ReadResource(book.CoverPath!));
        XElement html = XElement.Parse(Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path)));

        Assert.Equal((120, 90), (picture.Width, picture.Height));
        Assert.Contains("width=120, height=90", html.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void What_the_document_says_about_itself_is_that_of_the_book()
    {
        byte[] notes = Encoding.UTF8.GetBytes(
            "(background #ffffff) (metadata (Title \"A \\\"scan\\\"\") (author \"Somebody\") (year \"1899\") (keywords \"maps, old\") (empty))"
        );
        using var book = new DjvuBook(DjvuDocument.Open(ByteSource.FromMemory(Page([], notes))), title: "File");

        Assert.Equal("A \"scan\"", book.Metadata.Title);
        Assert.Equal("Somebody", Assert.Single(book.Metadata.Contributors).Name);
        Assert.Equal("1899", book.Metadata.Published);
        Assert.Equal(["maps", "old"], book.Metadata.Subjects);
        Assert.EndsWith(".png", book.CoverPath, StringComparison.Ordinal);
    }

    [Fact]
    public void Each_letter_is_written_once_whatever_the_places_say()
    {
        // A page with three words, each of which claims the whole text.
        byte[] text = [.. "a <b>\u0001 c"u8];
        byte[] places =
        [
            .. Zone(1, text.Length, 3),
            .. Zone(6, text.Length, 0),
            .. Zone(6, text.Length, 0),
            .. Zone(6, text.Length, 0),
        ];
        byte[] part = [0, 0, (byte)text.Length, .. text, 1, .. places];
        using var book = new DjvuBook(DjvuDocument.Open(ByteSource.FromMemory(Page(part, []))));

        Assert.Equal("a <b> c", Body(book, book.Sections[0]).Value);
    }

    private static DjvuDocument Open(string name) =>
        DjvuDocument.Open(RepositoryFiles.Path($"tests/assets/verification/fuzz/djvu-read/seeds/{name}"));

    private static ImageInfo Identify(byte[] picture) => CodecRegistry.CreateDefault().Identify(ByteSource.FromMemory(picture));

    private static XElement Body(IBook book, BookSection section) =>
        XDocument
            .Parse(Encoding.UTF8.GetString(book.ReadResource(section.Path)), LoadOptions.PreserveWhitespace)
            .Root!.Elements()
            .Last();

    private static string[] Links(IBook book, int section) =>
        [
            .. Body(book, book.Sections[section])
                .Descendants()
                .Where(one => one.Name.LocalName == "a")
                .Select(one => (string)one.Attribute("href")!),
        ];

    private static byte[] Zone(byte kind, int length, byte children) =>
        [kind, 0x80, 0, 0x80, 0, 0x80, 8, 0x80, 6, 0x80, 0, 0, 0, (byte)length, 0, 0, children];

    private static byte[] Page(byte[] text, byte[] notes)
    {
        byte[] content =
        [
            .. "DJVU"u8,
            .. Part("INFO", [0, 8, 0, 6, 26, 0, 44, 1, 22, 1]),
            .. Part("TXTa", text),
            .. Part("ANTa", notes),
        ];
        return [.. "AT&T"u8, .. Part("FORM", content)];
    }

    private static byte[] Part(string name, byte[] data)
    {
        var length = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
        return [.. Encoding.ASCII.GetBytes(name), .. length, .. data, .. data.Length % 2 == 0 ? (byte[])[] : [0]];
    }
}
