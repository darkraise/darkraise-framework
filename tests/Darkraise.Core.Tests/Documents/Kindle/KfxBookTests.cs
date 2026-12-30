using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Documents;
using Darkraise.Documents.Kindle;
using Darkraise.Documents.Kindle.Ion;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.Kindle;

// The books are the seeds of the fuzz target, which tools/conformance/kfx_books.py writes.
public sealed class KfxBookTests
{
    [Theory]
    [InlineData("new.kfx")]
    [InlineData("new-counted.kfx")]
    public void Elements_and_their_parts_become_xhtml(string name)
    {
        using KindleBook book = Open(name);

        string page = Page(book, 0);

        Assert.Contains("<h1 id=\"e10\" class=\"s", page);
        Assert.Contains("<ruby>漢字<rt>かんじ</rt></ruby> here", page);
        Assert.Contains("<p>With <img src=\"../images/image0001.png\" alt=\"a &lt;picture&gt;\" /> in it.</p>", page);
        Assert.Contains("start=\"3\"><li>One</li><li><p>Two</p><ul><li>Inner</li></ul></li></ol>", page);
        Assert.Contains("<th colspan=\"2\"><p>Head</p></th>", page);
        Assert.Contains("<td>Cell</td><td><img src=\"../images/image0001.png\" alt=\"\" class=\"picture\" /></td>", page);
        Assert.Contains("epub:type=\"footnote\"", page);
        Assert.Contains("two  gaps<br />and a line", page);
        Assert.Contains("<p>A lost picture</p>", page);
    }

    [Fact]
    public void Looks_of_a_text_are_counted_in_letters_and_may_overlap()
    {
        using KindleBook book = Open("new.kfx");
        string styles = Encoding.UTF8.GetString(book.ReadResource("style.css")),
            line = Page(book, 0).Split("<p ")[1].Split("</p>")[0];

        line = Regex.Replace(line, " (class|style)=\"[^\"]*\"", "");

        Assert.EndsWith(
            "<span>O</span>nce upon a 😀 time, <b>bold and <b lang=\"de\" xml:lang=\"de\"><i>bo<span>th</span></i></b></b>"
                + "<span>, </span>H<sub>2</sub>O. See <a href=\"part0002.xhtml#e51-16\">there</a> or "
                + "<a href=\"https://example.org/?a=1&amp;b=2\">outside</a> or never.",
            line
        );
        Assert.Contains(
            "font-family: \"F\", serif; font-weight: bold; font-size: 1.5rem; text-align: center; margin-top: 1.2em;",
            styles
        );
        Assert.Contains("{ color: #a00000; text-decoration: underline; }", styles);
        Assert.Contains("@font-face { font-family: \"F\"; src: url(fonts/font0002.ttf); font-weight: bold; }", styles);
    }

    [Fact]
    public void Links_and_the_contents_lead_to_places()
    {
        using KindleBook book = Open("new.kfx");

        Assert.Contains("The second part,<span id=\"e51-16\" /> where", Page(book, 1));
        Assert.Equal(["One", "Two"], book.Navigation.Select(item => item.Title));
        Assert.Equal(
            ("text/part0001.xhtml", "e30"),
            (book.Navigation[0].Children[0].Path, book.Navigation[0].Children[0].Fragment)
        );
        Assert.Equal(("text/part0002.xhtml", null), (book.Navigation[1].Path, book.Navigation[1].Fragment));
        Assert.DoesNotContain("javascript", Page(book, 0));
    }

    [Fact]
    public void The_parts_of_a_book_give_the_metadata()
    {
        using KindleBook book = Open("new.kfx"),
            old = Open("old.kfx");

        Assert.Equal("The new book", book.Metadata.Title);
        Assert.Equal(["A. Author", "B & C"], book.Metadata.Contributors.Select(one => one.Name));
        Assert.Equal([new BookIdentifier("B000000001", "ASIN")], book.Metadata.Identifiers);
        Assert.Equal("images/image0001.png", book.CoverPath);
        Assert.False(book.IsRightToLeft);
        Assert.Equal(("The old book", "ja"), (old.Metadata.Title, old.Metadata.Languages[0]));
        Assert.Equal("images/image0001.png", old.CoverPath);
        Assert.True(old.IsRightToLeft);
    }

    [Theory]
    [InlineData("packed.kfx")]
    [InlineData("pdf.kfx")]
    public void A_form_that_is_not_known_is_refused(string name) => Assert.Throws<UnsupportedFormatException>(() => Open(name));

    [Fact]
    public void The_container_of_a_protected_book_is_told_as_such()
    {
        byte[] file = [0xEA, .. "DRMION"u8, 0xEE, .. new byte[100]];

        var error = Assert.Throws<UnsupportedFormatException>(() => KindleBook.Open(ByteSource.FromMemory(file)));

        Assert.Contains("copy protection", error.Message);
    }

    [Fact]
    public void Limits_hold_for_the_text_and_for_files()
    {
        Assert.Throws<ImageLimitExceededException>(() => Open("new.kfx", new KindleOptions(MaxTextBytes: 1000)));
        using KindleBook book = Open("new.kfx", new KindleOptions(MaxResourceBytes: 1000));
        Assert.Throws<ImageLimitExceededException>(() => book.ReadResource("fonts/font0002.ttf"));
    }

    [Fact]
    public void A_file_that_ends_early_is_refused()
    {
        byte[] file = Read("new.kfx");

        for (int length = 4; length < file.Length; length += 97)
            Assert.ThrowsAny<FileFormatException>(() => KindleBook.Open(ByteSource.FromMemory(file.AsMemory(0, length))));
    }

    [Theory]
    [InlineData("20", 0.0)]
    [InlineData("2107", 7.0)]
    [InlineData("3107", -7.0)]
    [InlineData("50", 0.0)]
    [InlineData("52C10F", 1.5)]
    [InlineData("52C18F", -1.5)]
    [InlineData("53C200E1", 2.25)]
    [InlineData("52820F", 1500.0)]
    [InlineData("443FC00000", 1.5)]
    [InlineData("48BFF8000000000000", -1.5)]
    public void Numbers_of_ion_are_read(string bytes, double number) =>
        Assert.Equal(number, IonValue.ReadFirst(Convert.FromHexString(bytes)).Number);

    [Theory]
    [InlineData("0F")]
    [InlineData("447F800000")]
    [InlineData("29010000000000000000")]
    [InlineData("8131")]
    public void What_is_no_number_gives_none(string bytes) =>
        Assert.Null(IonValue.ReadFirst(Convert.FromHexString(bytes)).Number);

    [Fact]
    public void Lists_structures_and_annotations_of_ion_are_read()
    {
        // The mark of the version, room, and name::{4: ["x", true, null, room], 155: symbol 852}.
        IonValue value = IonValue.ReadFirst(Convert.FromHexString("E00100EA00EE8F8184DC84B58178110F00019B720354"));

        IonValue[] items = [.. value[4].Items];

        Assert.Equal(IonKind.Struct, value.Kind);
        Assert.Equal("x", items[0].Text);
        Assert.Equal(true, items[1].Boolean);
        Assert.Equal(IonKind.None, items[2].Kind);
        Assert.Equal(3, items.Length);
        Assert.Equal(852, value[155].Symbol);
    }

    [Theory]
    [InlineData("85414243")]
    [InlineData("8E7F")]
    [InlineData("8E7F7F7F7F7FFF")]
    [InlineData("E3")]
    public void A_value_of_ion_that_ends_early_is_refused(string bytes) =>
        Assert.Throws<MalformedFileException>(() => IonValue.ReadFirst(Convert.FromHexString(bytes)));

    private static string Page(KindleBook book, int index) =>
        Encoding.UTF8.GetString(book.ReadResource(book.Sections[index].Path));

    private static KindleBook Open(string name, KindleOptions? options = null) =>
        KindleBook.Open(ByteSource.FromMemory(Read(name)), options);

    private static byte[] Read(string name) =>
        File.ReadAllBytes(RepositoryFiles.Path($"tests/assets/verification/fuzz/kindle-read/seeds/{name}"));
}
