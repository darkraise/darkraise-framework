using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.Kindle;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Tests.Documents.Kindle;

// The books are the seeds of the fuzz target, which tools/conformance/kindle_generate.py writes.
public sealed class KindleBookTests
{
    [Theory]
    [InlineData("old.mobi", KindleFormat.Mobi)]
    [InlineData("old-index.mobi", KindleFormat.Mobi)]
    [InlineData("old-phrases.mobi", KindleFormat.Mobi)]
    [InlineData("new.azw3", KindleFormat.Kf8)]
    [InlineData("new-plain.azw3", KindleFormat.Kf8)]
    [InlineData("new-phrases.azw3", KindleFormat.Kf8)]
    [InlineData("both.mobi", KindleFormat.Kf8)]
    [InlineData("text.pdb", KindleFormat.PalmDoc)]
    [InlineData("new.kfx", KindleFormat.Kfx)]
    [InlineData("new-counted.kfx", KindleFormat.Kfx)]
    [InlineData("old.kfx", KindleFormat.Kfx)]
    public void Every_kind_of_book_becomes_a_valid_epub(string name, KindleFormat format)
    {
        using KindleBook book = Open(name);
        var file = new MemoryStream();

        EpubWriter.Write(book, file);

        Assert.Equal(format, book.Format);
        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        Assert.True(report.IsValid, string.Join('\n', report.Findings));
    }

    [Theory]
    [InlineData("old.mobi")]
    [InlineData("new.azw3")]
    public void A_book_whose_name_begins_as_a_file_of_kfx_is_read(string name)
    {
        byte[] file = File.ReadAllBytes(RepositoryFiles.Path($"tests/assets/verification/fuzz/kindle-read/seeds/{name}"));
        "CONTES_DE_FEES\0"u8.CopyTo(file);

        using KindleBook book = KindleBook.Open(ByteSource.FromMemory(file));

        Assert.NotEqual(KindleFormat.Kfx, book.Format);
    }

    [Fact]
    public void The_header_gives_the_metadata()
    {
        using KindleBook book = Open("new-plain.azw3");

        Assert.Equal("The title", book.Metadata.Title);
        Assert.Equal(["A. Author", "B & C"], book.Metadata.Contributors.Select(one => one.Name));
        Assert.Equal(["en"], book.Metadata.Languages);
        Assert.Equal("2026", book.Metadata.Published);
        Assert.Equal("images/image0001.png", book.CoverPath);
        Assert.True(book.IsRightToLeft);
        Assert.All(book.Sections, section => Assert.True(section.IsFixedLayout));
        Assert.Contains("<meta name=\"viewport\" content=\"width=600, height=800\" />", Page(book, 0));
    }

    [Fact]
    public void Links_of_a_new_book_lead_to_its_files()
    {
        using KindleBook book = Open("new.azw3");

        string page = Page(book, 0);

        Assert.Contains("href=\"../styles/style0001.css\"", page);
        Assert.Contains("<a href=\"../text/part0002.xhtml#there\">there</a>", page);
        Assert.Contains("<img src=\"../images/image0001.png\" alt=\"p\" />", page);
        Assert.Contains("<img src=\"../images/drawing0002.svg\" alt=\"\" />", page);
        Assert.DoesNotContain("aid=", page);
        Assert.Contains("url(../fonts/font0002.ttf)", Encoding.UTF8.GetString(book.ReadResource("styles/style0001.css")));
        Assert.Contains("href=\"../images/image0001.png\"", Encoding.UTF8.GetString(book.ReadResource("images/drawing0002.svg")));
    }

    [Fact]
    public void An_obfuscated_font_is_given_plain()
    {
        using KindleBook book = Open("new.azw3");

        byte[] font = book.ReadResource("fonts/font0002.ttf");

        Assert.Equal([0, 1, 0, 0, 0, 1, 2, 3], font[..8]);
        Assert.Equal(4 + (256 * 8), font.Length);
    }

    [Fact]
    public void Markup_for_the_look_becomes_styles()
    {
        using KindleBook book = Open("old.mobi");

        string page = Page(book, 0);

        Assert.Contains("margin-top: 1em;text-indent: 0pt;text-align: center;", page);
        Assert.Contains("<span style=\"font-size: x-large;\"><b>One café</b></span>", page);
        Assert.Contains("<p><i>Two.</i></p><p><i>Three, two, three, two.</i></p>", page);
        Assert.Contains("<img src=\"../images/image0001.png\" alt=\"\" />", page);
    }

    [Theory]
    [InlineData("locked.mobi")]
    [InlineData("locked.kfx")]
    public void A_book_with_a_copy_protection_is_refused(string name)
    {
        var error = Assert.Throws<UnsupportedFormatException>(() => Open(name));

        Assert.Contains("copy protection", error.Message);
    }

    [Fact]
    public void Text_over_the_limit_is_refused() =>
        Assert.Throws<ImageLimitExceededException>(() => Open("new-phrases.azw3", new KindleOptions(MaxTextBytes: 100)));

    [Fact]
    public void A_font_over_the_limit_is_refused()
    {
        using KindleBook book = Open("new.azw3", new KindleOptions(MaxResourceBytes: 1000));

        Assert.Throws<ImageLimitExceededException>(() => book.ReadResource("fonts/font0002.ttf"));
    }

    [Theory]
    [InlineData(0xFFFFFFFF)]
    [InlineData(1)]
    public void The_old_book_is_read_when_the_new_one_behind_it_is_damaged(uint skeletons)
    {
        byte[] file = Read("both.mobi");
        int second = file.AsSpan().IndexOf("BOUNDARY"u8) + 8;
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(second + 252), skeletons);

        using KindleBook book = KindleBook.Open(ByteSource.FromMemory(file));

        Assert.Equal(KindleFormat.Mobi, book.Format);
        Assert.Equal(3, book.Sections.Count);
    }

    [Theory]
    [InlineData("%PDF-1.7")]
    [InlineData("")]
    [InlineData("TPZ0")]
    public void Another_file_is_refused(string start)
    {
        byte[] file = Encoding.ASCII.GetBytes(start.PadRight(start.Length == 0 ? 0 : 200));

        Assert.ThrowsAny<FileFormatException>(() => KindleBook.Open(ByteSource.FromMemory(file)));
    }

    private static string Page(KindleBook book, int index) =>
        Encoding.UTF8.GetString(book.ReadResource(book.Sections[index].Path));

    private static KindleBook Open(string name, KindleOptions? options = null) =>
        KindleBook.Open(ByteSource.FromMemory(Read(name)), options);

    private static byte[] Read(string name) =>
        File.ReadAllBytes(RepositoryFiles.Path($"tests/assets/verification/fuzz/kindle-read/seeds/{name}"));
}
