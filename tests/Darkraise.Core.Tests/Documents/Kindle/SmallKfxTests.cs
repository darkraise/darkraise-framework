using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.Kindle;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Tests.IO;

namespace Darkraise.Tests.Documents.Kindle;

// Small files made here: some ask for much work or memory and would run for minutes without the limits.
public sealed class SmallKfxTests
{
    private const int Story = 900,
        Shared = 901,
        Texts = 902;

    [Fact]
    public void A_part_in_itself_is_shown_once()
    {
        byte[] again = List(Enumerable.Repeat(Symbol(Shared), 1000));

        using KindleBook book = Open(List([Symbol(Shared)]), (608, Shared, Struct((159, Symbol(270)), (146, again))));

        Assert.Contains("<body><div /></body>", Page(book));
    }

    [Fact]
    public void Elements_that_stand_too_deep_are_refused()
    {
        byte[] element = Struct((159, Symbol(270)));
        for (int i = 0; i < 1000; i++)
            element = Struct((159, Symbol(270)), (146, List([element])));

        Assert.Throws<MalformedFileException>(() => Open(List([element])));
    }

    [Fact]
    public void A_long_text_that_many_elements_share_is_refused()
    {
        byte[] element = Struct((159, Symbol(269)), (145, Struct((4, Symbol(Texts)), (403, Integer(0)))));

        Assert.Throws<ImageLimitExceededException>(() =>
            Open(List(Enumerable.Repeat(element, 10_000)), (145, Texts, Struct((146, List([Text(new string('a', 100_000))])))))
        );
    }

    [Fact]
    public void Looks_that_overlap_without_end_make_a_document_of_a_bounded_length()
    {
        IEnumerable<byte[]> looks = Enumerable
            .Range(0, 10_000)
            .Select(i => Struct((143, Integer(i)), (144, Integer(9_000)), (756, Text("r"))));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text(new string('a', 20_000))), (142, List(looks)))])
        );

        Assert.InRange(Page(book).Length, 20_000, 4_000_000);
    }

    [Fact]
    public void Parts_that_lie_on_each_other_are_refused()
    {
        byte[] file = FileOf(List([]), []);
        // The second entry of the index gets the place of the first and the length of the file.
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(18 + 24 + 8), 0);
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(18 + 24 + 16), file.Length);

        var error = Assert.Throws<MalformedFileException>(() => KindleBook.Open(ByteSource.FromMemory(file)));

        Assert.Contains("longer than the file", error.Message);
    }

    [Theory]
    [InlineData(0, 5, 0, 5, "<b class=\"s950\"><ruby>abcde<rt>r</rt></ruby></b>f")]
    [InlineData(0, 3, 2, 3, "<b class=\"s950\">ab</b><ruby><b class=\"s950\">c</b>de<rt>r</rt></ruby>f")]
    [InlineData(2, 4, 1, 3, "a<ruby>b<b class=\"s950\">cd</b><rt>r</rt></ruby><b class=\"s950\">ef</b>")]
    public void A_reading_is_over_its_text(int boldAt, int boldLength, int at, int length, string line)
    {
        byte[] bold = Struct((143, Integer(boldAt)), (144, Integer(boldLength)), (157, Symbol(950))),
            reading = Struct((143, Integer(at)), (144, Integer(length)), (756, Text("r")));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text("abcdef")), (142, List([bold, reading])))]),
            (157, 950, Struct((13, Symbol(361))))
        );

        Assert.Contains($"<p>{line}</p>", Page(book));
    }

    [Fact]
    public void A_reading_stands_beside_the_look_of_its_text()
    {
        byte[] both = Struct((143, Integer(0)), (144, Integer(1)), (157, Symbol(950)), (756, Text("r")));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text("a")), (142, List([both])))]),
            (157, 950, Struct((13, Symbol(361))))
        );

        Assert.Contains("<p><ruby><b class=\"s950\">a</b><rt>r</rt></ruby></p>", Page(book));
    }

    [Fact]
    public void A_link_that_begins_in_another_one_goes_on_behind_it()
    {
        byte[] Link(int at, int length, int to) => Struct((143, Integer(at)), (144, Integer(length)), (179, Symbol(to)));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text("over")), (142, List([Link(0, 3, 970), Link(2, 2, 971)])))]),
            (266, 970, Struct((186, Text("https://a.org/b c")))),
            (266, 971, Struct((186, Text("https://b.org/"))))
        );

        Assert.Contains("<a href=\"https://a.org/b%20c\">ove</a><a href=\"https://b.org/\">r</a>", Page(book));
    }

    [Fact]
    public void A_list_in_a_line_makes_blocks_of_what_is_around_it()
    {
        byte[] list = Struct((159, Symbol(276)), (601, Symbol(283)), (146, List([Text("item")])));

        using KindleBook book = Open(List([Struct((159, Symbol(269)), (146, List([Text("a "), list, Text(" b")])))]));

        Assert.Contains("<div>a <ul><li>item</li></ul> b</div>", Page(book));
    }

    [Fact]
    public void A_language_is_told_where_it_changes()
    {
        byte[] english = Struct((143, Integer(3)), (144, Integer(3)), (157, Symbol(951)));

        using KindleBook book = Open(
            List([Struct((159, Symbol(269)), (145, Text("ja yes")), (157, Symbol(950)), (142, List([english])))]),
            (157, 950, Struct((10, Text("de")))),
            (157, 951, Struct((10, Text("en")))),
            (258, 348, Struct((10, Text("en"))))
        );

        Assert.Contains("<p lang=\"de\" xml:lang=\"de\">ja <span lang=\"en\" xml:lang=\"en\">yes</span></p>", Page(book));
    }

    // 375 is from right to left, 376 from left to right. An EPUB may not say so in its style sheets.
    [Fact]
    public void A_direction_is_told_where_it_changes_and_not_in_the_style_sheet()
    {
        byte[] inside = Struct((143, Integer(3)), (144, Integer(3)), (157, Symbol(951)));
        byte[] line = Struct((159, Symbol(269)), (145, Text("ja yes")), (157, Symbol(950)), (142, List([inside])));
        byte[] own = Struct((159, Symbol(269)), (145, Text("own")), (192, Symbol(376)));
        byte[] plain = Struct((159, Symbol(269)), (145, Text("plain")), (157, Symbol(951)));

        using KindleBook book = Open(
            List([Struct((159, Symbol(270)), (157, Symbol(950)), (146, List([line, own]))), plain]),
            (157, 950, Struct((192, Symbol(375)))),
            (157, 951, Struct((192, Symbol(376))))
        );

        Assert.Contains(
            "<div dir=\"rtl\"><p>ja <span dir=\"ltr\">yes</span></p><p dir=\"ltr\">own</p></div><p>plain</p>",
            Page(book)
        );
        Assert.DoesNotContain(
            "direction",
            string.Concat(book.Resources.Select(one => Encoding.UTF8.GetString(book.ReadResource(one.Path))))
        );
        var file = new MemoryStream();
        EpubWriter.Write(book, file);
        EpubValidationReport report = EpubValidator.Validate(new MemoryStream(file.ToArray()));
        Assert.True(report.IsValid, string.Join('\n', report.Findings));
    }

    [Fact]
    public void The_parts_of_a_table_are_in_the_order_of_html()
    {
        byte[] Rows(int kind, string text) =>
            Struct((159, Symbol(kind)), (146, List([Struct((159, Symbol(279)), (146, List([Text(text)])))])));

        using KindleBook book = Open(
            List([Struct((159, Symbol(278)), (146, List([Rows(455, "foot"), Rows(454, "body"), Rows(151, "head")])))])
        );

        Assert.Contains("<table><thead><tr><th>head<", Page(book));
        Assert.Contains("</thead><tbody><tr><td>body</td></tr></tbody><tfoot>", Page(book));
    }

    [Fact]
    public void Links_lead_to_the_first_of_the_elements_with_the_same_number()
    {
        byte[] text = Struct((155, Integer(5)), (159, Symbol(269)), (145, Text("abcdef")));
        byte[] targets = List(Enumerable.Range(0, 5).Select(i => Struct((246, Struct((155, Integer(5)), (143, Integer(i)))))));

        using KindleBook book = Open(
            List([text, text]),
            (389, 348, List([Struct((392, List([Struct((235, Symbol(212)), (247, targets))])))]))
        );

        Assert.Equal(5, Page(book).Split(" id=\"e5").Length - 1);
    }

    [Fact]
    public void A_long_title_does_not_make_each_document_long()
    {
        using KindleBook book = Open(List([]), (258, 348, Struct((153, Text(new string('t', 100_000))))));

        Assert.Equal(100_000, book.Metadata.Title!.Length);
        Assert.InRange(Page(book).Length, 1000, 1500);
    }

    [Fact]
    public void A_long_text_of_many_small_pieces_is_written_in_a_moment()
    {
        byte[] marks = Struct((159, Symbol(269)), (145, Text(string.Concat(Enumerable.Repeat("a\uFFFC", 1_000_000)))));

        using KindleBook book = Open(List([marks]));

        Assert.InRange(Page(book).Length, 1_000_000, 1_001_000);
    }

    [Fact]
    public void The_opening_can_be_stopped()
    {
        byte[] file = FileOf(List([Struct((159, Symbol(270)))]), []);

        Assert.True(StoppingByteSource.CountStops(file, (source, token) => KindleBook.Open(source, null, token)) > 5);
    }

    private static string Page(KindleBook book) => Encoding.UTF8.GetString(book.ReadResource(book.Sections[0].Path));

    private static KindleBook Open(byte[] elements, params (int Kind, int Name, byte[] Value)[] more) =>
        KindleBook.Open(ByteSource.FromMemory(FileOf(elements, more)));

    private static byte[] FileOf(byte[] elements, (int Kind, int Name, byte[] Value)[] more)
    {
        (int Kind, int Name, byte[] Value)[] parts =
        [
            (260, 899, Struct((141, List([Struct((159, Symbol(269)), (176, Symbol(Story)))])))),
            (259, Story, Struct((146, elements))),
            .. more,
        ];
        var bodies = new MemoryStream();
        byte[] index = new byte[parts.Length * 24];
        for (int i = 0; i < parts.Length; i++)
        {
            (int kind, int name, byte[] value) = parts[i];
            Span<byte> entry = index.AsSpan(i * 24);
            BinaryPrimitives.WriteInt32LittleEndian(entry, name);
            BinaryPrimitives.WriteInt32LittleEndian(entry[4..], kind);
            BinaryPrimitives.WriteInt64LittleEndian(entry[8..], bodies.Length);
            BinaryPrimitives.WriteInt64LittleEndian(entry[16..], value.Length + 10);
            bodies.Write([.. "ENTY"u8, 1, 0, 10, 0, 0, 0, .. value]);
        }

        byte[] info = Struct((413, Integer(18)), (414, Integer(index.Length)));
        byte[] header = [.. "CONT"u8, 2, 0, .. new byte[12]];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(6), 18 + index.Length + info.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(10), 18 + index.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(14), info.Length);
        return [.. header, .. index, .. info, .. bodies.ToArray()];
    }

    private static byte[] Struct(params (int Name, byte[] Value)[] fields) =>
        Tagged(13, [.. fields.SelectMany(field => Number(field.Name).Concat(field.Value))]);

    private static byte[] List(IEnumerable<byte[]> items) => Tagged(11, [.. items.SelectMany(item => item)]);

    private static byte[] Text(string text) => Tagged(8, Encoding.UTF8.GetBytes(text));

    private static byte[] Symbol(int number) => Tagged(7, [(byte)(number >> 8), (byte)number]);

    private static byte[] Integer(int number) => Tagged(2, [(byte)(number >> 16), (byte)(number >> 8), (byte)number]);

    private static byte[] Tagged(int kind, byte[] body) => [(byte)(kind << 4 | 14), .. Number(body.Length), .. body];

    private static byte[] Number(int number) =>
        [(byte)(number >> 21 & 127), (byte)(number >> 14 & 127), (byte)(number >> 7 & 127), (byte)(number & 127 | 128)];
}
