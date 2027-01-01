using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.Djvu;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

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

    [Fact]
    public void Words_have_their_places_in_any_order_and_letters_a_size_that_fits()
    {
        // The last word comes first, and the "I" is narrow without standing on its side.
        byte[] places = [.. Zone(1, 7, 3), .. Word(5, 1, 40, 30), .. Word(-6, 1, 6, 30), .. Word(1, 3, 6, 30)];
        using var book = new DjvuBook(
            DjvuDocument.Open(ByteSource.FromMemory(Page([0, 0, 7, .. "I amit "u8, 1, .. places], [])))
        );

        XElement body = Body(book, book.Sections[0]);

        Assert.Equal("I amit ", body.Value);
        Assert.Equal(
            [("I", "font-size: 30px"), ("ami", "font-size: 6px"), ("t", "font-size: 30px")],
            body.Descendants()
                .Where(one => one.Name.LocalName == "span")
                .Select(one => (one.Value, ((string)one.Attribute("style")!).Split("; ")[^1]))
        );
    }

    [Fact]
    public void The_text_of_a_page_without_places_of_its_words_is_not_as_high_as_the_page()
    {
        byte[] text = [.. "all the text"u8];
        byte[] place = [1, 0x80, 0, 0x80, 0, 0x89, 0xF6, 0x8C, 0xE4, 0x80, 0, 0, 0, (byte)text.Length, 0, 0, 0];
        using var book = new DjvuBook(DjvuDocument.Open(ByteSource.FromMemory(Page([0, 0, 12, .. text, 1, .. place], []))));

        string style = (string)
            Body(book, book.Sections[0]).Descendants().Single(one => one.Name.LocalName == "span").Attribute("style")!;

        Assert.EndsWith("font-size: 425px", style, StringComparison.Ordinal);
    }

    [Fact]
    public void A_page_that_says_it_is_huge_becomes_smaller()
    {
        byte[] file = Page([], []);
        // The width and the height are the first of what the page says.
        int info = file.AsSpan().IndexOf("INFO"u8) + 8;
        new byte[] { 0x40, 0, 0x40, 0 }.CopyTo(file, info);
        using var book = new DjvuBook(DjvuDocument.Open(ByteSource.FromMemory(file)));

        Assert.Contains("width=8192, height=8192", Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path)));
    }

    private static DjvuDocument Open(string name) =>
        DjvuDocument.Open(RepositoryFiles.Path($"tests/assets/verification/fuzz/djvu-read/seeds/{name}"));

    private static ImageInfo Identify(byte[] picture) => CodecRegistry.CreateDefault().Identify(ByteSource.FromMemory(picture));

    [Fact]
    public void The_opening_can_be_stopped()
    {
        byte[] file = Page([], []);
        var stopped = new CancellationToken(canceled: true);
        using DjvuDocument document = DjvuDocument.Open(ByteSource.FromMemory(file));

        Assert.ThrowsAny<OperationCanceledException>(() => DjvuDocument.Open(ByteSource.FromMemory(file), null, stopped));
        Assert.ThrowsAny<OperationCanceledException>(() => new DjvuBook(document, cancellationToken: stopped));
        Assert.ThrowsAny<OperationCanceledException>(() => BzzDecoder.Decode([1, 2, 3], 100, cancellationToken: stopped));
    }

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

    private static byte[] Word(int start, byte length, byte width, byte height)
    {
        // Each says how far it starts behind the end of the one before.
        byte[] zone = [6, 0x80, 0, 0x80, 0, 0x80, width, 0x80, height, 0, 0, 0, 0, length, 0, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(zone.AsSpan(9), (ushort)(0x8000 + start));
        return zone;
    }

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
