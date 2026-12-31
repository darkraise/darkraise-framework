using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Pdf;
using Darkraise.Pdf.Text;
using Xunit;

namespace Darkraise.Tests.Pdf;

public sealed class PdfTextTests
{
    private const string Composite =
        "/Type/Font/Subtype/Type0/BaseFont/A/Encoding/Identity-H"
        + "/DescendantFonts[<</Subtype/CIDFontType2/BaseFont/A/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/DW 500>>]";

    [Fact]
    public void A_character_has_its_place_its_size_and_the_box_of_its_glyph()
    {
        PdfPageText text = Read("BT /F 10 Tf 2 0 0 2 100 200 Tm (Hi) Tj ET");

        Assert.Equal("Hi", text.Text);
        PdfCharacter second = text.Characters[1];
        Assert.Equal(PdfCharacterOrigin.Shown, second.Origin);
        // Helvetica's H is 722 units wide.
        Assert.Equal(114.44, second.X, 0.001);
        Assert.Equal(200, second.Y, 0.001);
        Assert.Equal(20, second.FontSize, 0.001);
        Assert.InRange(second.Bounds.Left, 114.44, 117);
        Assert.InRange(second.Bounds.Top, 213, 216);
    }

    [Theory]
    [InlineData("(ab) Tj 40 0 Td (cd) Tj", "ab cd")]
    [InlineData("(ab) Tj 10.6 0 Td (cd) Tj", "abcd")]
    [InlineData("(ab) Tj 0 -12 Td (cd) Tj", "ab\ncd")]
    [InlineData("[(ab) -600 (cd)] TJ", "ab cd")]
    [InlineData("[(ab) -20 (cd)] TJ", "abcd")]
    [InlineData("12 TL (ab) ' (cd) '", "ab\ncd")]
    [InlineData("12 TL 1 2 (ab) \" T* (cd) Tj", "ab\ncd")]
    [InlineData("0 -12 TD (ab) Tj T* (cd) Tj", "ab\ncd")]
    [InlineData("3 Tr (ab) Tj", "ab")]
    public void Gaps_become_blanks_and_line_breaks(string content, string expected) =>
        Assert.Equal(expected, Read($"BT /F 10 Tf 50 500 Td {content} ET").Text);

    [Fact]
    public void A_hyphen_that_breaks_a_word_is_no_part_of_the_text()
    {
        PdfPageText text = Read("BT /F 10 Tf 50 500 Td (exam-) Tj 0 -12 Td (ple) Tj ET");

        Assert.Equal("example", text.Text);
        PdfCharacter hyphen = Assert.Single(text.Characters, character => character.Origin == PdfCharacterOrigin.LineEndHyphen);
        Assert.Equal('-', hyphen.Value.Value);
        Assert.Equal(4, hyphen.TextIndex);
        Assert.Equal("example", Assert.Single(text.GetBlocks(TestContext.Current.CancellationToken)).Text);
    }

    [Fact]
    public void Text_that_is_shown_twice_to_look_bold_counts_once() =>
        Assert.Equal("bold", Read("BT /F 10 Tf 50 500 Td (bold) Tj 0.2 0 Td (bold) Tj ET").Text);

    [Fact]
    public void Replacement_text_stands_for_what_is_shown()
    {
        PdfPageText text = Read("/Span<</ActualText(fish)>> BDC BT /F 10 Tf 50 500 Td (x) Tj ET EMC");

        Assert.Equal("fish", text.Text);
        Assert.All(text.Characters, character => Assert.Equal(PdfCharacterOrigin.Replacement, character.Origin));
    }

    [Fact]
    public void Hebrew_is_read_from_the_right()
    {
        // Shown from left to right: gimel, bet, alef.
        const string Map = "3 beginbfchar <0001> <05D2> <0002> <05D1> <0003> <05D0> endbfchar";
        PdfPageText text = Read(
            "BT /F 10 Tf 50 500 Td <000100020003> Tj ET",
            "/Font<</F 5 0 R>>",
            $"<<{Composite}/ToUnicode 6 0 R>>",
            PdfFiles.Stream("", Map)
        );

        Assert.Equal("\u05D0\u05D1\u05D2", text.Text);
    }

    [Fact]
    public void A_glyph_may_stand_for_several_characters_or_one_beyond_the_first_plane()
    {
        const string Map = "2 beginbfchar <0001> <006600660069> <0002> <D83DDE00> endbfchar";
        PdfPageText text = Read(
            "BT /F 10 Tf 50 500 Td <00010002> Tj ET",
            "/Font<</F 5 0 R>>",
            $"<<{Composite}/ToUnicode 6 0 R>>",
            PdfFiles.Stream("", Map)
        );

        Assert.Equal("ffi\U0001F600", text.Text);
        Assert.Equal(4, text.Characters.Count);
        Assert.Equal(text.Characters[0].Bounds, text.Characters[2].Bounds);
        Assert.Equal(3, text.Characters[3].TextIndex);
    }

    [Fact]
    public void Characters_of_a_drawn_font_have_their_names()
    {
        PdfPageText text = Read(
            "BT /F 10 Tf 50 500 Td (ab) Tj ET",
            "/Font<</F 5 0 R>>",
            "<</Type/Font/Subtype/Type3/FontBBox[0 0 1000 1000]/FontMatrix[.001 0 0 .001 0 0]/FirstChar 97/LastChar 98"
                + "/Widths[1000 1000]/Encoding<</Differences[97/eacute/f_l]>>/CharProcs<</eacute 6 0 R/f_l 6 0 R>>>>",
            PdfFiles.Stream("", "1000 0 0 0 1000 1000 d1 0 0 1000 1000 re f")
        );

        Assert.Equal("\u00E9fl", text.Text);
        Assert.Equal(new PdfRectangle(50, 500, 60, 510), text.Characters[0].Bounds);
    }

    [Fact]
    public void Text_of_forms_is_placed_where_the_form_is()
    {
        PdfPageText text = Read(
            "1 0 0 1 100 0 cm /X Do",
            "/XObject<</X 5 0 R>>",
            PdfFiles.Stream(
                "/Type/XObject/Subtype/Form/BBox[0 0 600 800]/Matrix[1 0 0 1 0 300]/Resources<</Font<</F<</Type/Font/Subtype/Type1/BaseFont/Courier>>>>/XObject<</X 5 0 R>>>>",
                "BT /F 10 Tf 5 5 Td (in) Tj ET /X Do"
            )
        );

        Assert.Equal("in", text.Text);
        Assert.Equal((105.0, 305.0), (text.Characters[0].X, text.Characters[0].Y));
    }

    [Fact]
    public void Vertical_text_without_glyphs_is_read_down_its_columns()
    {
        PdfPageText text = Read(
            "BT /F 30 Tf 1 0 0 1 100 500 Tm <30423044> Tj 1 0 0 1 200 500 Tm <30463048> Tj ET",
            "/Font<</F<</Type/Font/Subtype/Type0/BaseFont/A/Encoding/UniJIS-UTF16-V/DescendantFonts[<</Subtype/CIDFontType0"
                + "/BaseFont/A/CIDSystemInfo<</Registry(Adobe)/Ordering(Japan1)/Supplement 6>>/DW 1000>>]>>>>"
        );

        Assert.Equal("\u3042\u3044\n\u3046\u3048", text.Text);
        // The first column is the one at the right.
        Assert.Equal(
            ["\u3046\u3048", "\u3042\u3044"],
            text.GetBlocks(TestContext.Current.CancellationToken).SelectMany(block => block.Lines).Select(line => line.Text)
        );
    }

    [Theory]
    [InlineData("BT /F 10 Tf 50 500 Td (a) Tj")]
    [InlineData("BT /F 10 Tf 50 500 Td (a) Tj ET Q Q ( Tj")]
    [InlineData("/None Do BT /None 5 Tf /F 10 Tf x y Td 50 500 Td (a) Tj ET EMC")]
    [InlineData("BI /W 1 /H 1 /BPC 8 /CS /G ID \u0001 EI BT /F 10 Tf 50 500 Td (a) Tj ET")]
    public void Damaged_contents_show_what_is_whole(string content) => Assert.Equal("a", Read(content).Text);

    [Fact]
    public void An_unpacked_picture_of_impossible_size_takes_what_is_left() =>
        Assert.Equal(
            "a",
            Read(
                "BT /F 10 Tf 50 500 Td (a) Tj ET BI /W 2147483647 /H 2147483647 /BPC 16 /CS /CMYK ID aaaa EI "
                    + "BT /F 10 Tf 50 400 Td (b) Tj ET"
            ).Text
        );

    [Fact]
    public void A_page_without_contents_has_no_text()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Create());
        PdfPageText text = document.Pages[0].GetText(TestContext.Current.CancellationToken);

        Assert.Equal("", text.Text);
        Assert.Empty(text.Characters);
        Assert.Empty(text.GetBlocks(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Contents_past_the_limit_are_refused()
    {
        string content = string.Concat(Enumerable.Repeat("BT /F 10 Tf (aaaaaaaaaa) Tj ET ", 1000));
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(content),
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 100_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].GetText(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Replacement_text_counts_each_time_it_is_named()
    {
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(
                string.Concat(Enumerable.Repeat("/Span/M BDC EMC ", 1000)),
                $"/Properties<</M<</ActualText({new string('a', 30_000)})>>>>"
            ),
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 10_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].GetText(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Replacement_text_that_is_not_seen_is_looked_through_once()
    {
        string pairs = string.Concat(Enumerable.Repeat("/Span/E BDC 3 0 Td (a) Tj EMC 3 0 Td (b) Tj ", 8000));
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(
                $"/Span/M BDC BT /F 1 Tf {pairs}ET EMC",
                "/Font<</F<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>>>"
                    + $"/Properties<</M<</ActualText({new string('\u0001', 10_000_000)})>>/E<</ActualText()>>>>"
            )
        );

        // To look through it for each pair takes most of a minute.
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        Assert.DoesNotContain("b", document.Pages[0].GetText(stop.Token).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Blocks_that_take_too_long_to_find_are_refused()
    {
        // Each text has a line and a column of its own, so that there is a gap for each of them.
        string content = string.Concat(
            Enumerable
                .Range(0, 3000)
                .Select(i => string.Create(CultureInfo.InvariantCulture, $"1 0 0 1 {i * 9} {-i * 9} Tm (a) Tj "))
        );
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show($"BT /F 5 Tf {content} ET"),
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 40_000_000 } }
        );

        PdfPageText text = document.Pages[0].GetText(TestContext.Current.CancellationToken);

        Assert.Throws<ImageLimitExceededException>(() => text.GetBlocks(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Widths_that_a_font_repeats_count_each_time()
    {
        string widths = string.Concat(Enumerable.Repeat("0 5 0 R ", 1000));
        string font = Composite.Replace("/DW 500", $"/W[{widths}]", StringComparison.Ordinal);
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(
                "BT /F 10 Tf <0001> Tj ET",
                $"/Font<</F<<{font}>>>>",
                $"[{string.Concat(Enumerable.Repeat("1 ", 10_000))}]"
            ),
            new PdfOpenOptions { Limits = new PdfLimits { MaxContentBytes = 20_000_000 } }
        );

        Assert.Throws<ImageLimitExceededException>(() => document.Pages[0].GetText(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Fonts_do_not_count_for_the_whole_document()
    {
        const int Fonts = 200;
        string fonts = string.Concat(Enumerable.Range(0, Fonts).Select(i => $"/F{i}<<{Composite}>>"));
        string content = string.Concat(Enumerable.Range(0, Fonts).Select(i => $"/F{i} 10 Tf <0041> Tj "));
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show($"BT {content} ET", $"/Font<<{fonts}>>"),
            new PdfOpenOptions { Limits = new PdfLimits { MaxStructureBytes = 1_000_000 } }
        );

        Assert.Equal(Fonts, document.Pages[0].GetText(TestContext.Current.CancellationToken).Characters.Count);
    }

    [Theory]
    [InlineData("/Contents 4 0 R/Resources<</Font<</F<</Subtype/Type1/BaseFont/Helvetica>>>>>>", "")]
    [InlineData("/Contents 5 0 R/Resources<</Font<</F<</Subtype/Type1/BaseFont/Helvetica/ToUnicode 4 0 R>>>>>>", "A")]
    [InlineData(
        "/Contents 5 0 R/Resources<</Font<</F<</Subtype/TrueType/BaseFont/Arial/FontDescriptor<</FontFile2 4 0 R>>>>>>>>",
        "A"
    )]
    public void A_stream_with_an_unknown_filter_is_as_if_it_were_missing(string page, string expected)
    {
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Write(
                PdfFiles.Catalog,
                PdfFiles.Pages,
                $"<</Type/Page/Parent 2 0 R{page}>>",
                PdfFiles.Stream("/Filter/Foo", "BT /F 10 Tf (B) Tj ET"),
                PdfFiles.Stream("", "BT /F 10 Tf (A) Tj ET")
            )
        );

        Assert.Equal(expected, document.Pages[0].GetText(TestContext.Current.CancellationToken).Text);
    }

    [Fact]
    public void Reading_can_be_stopped()
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show("BT /F 10 Tf (a) Tj ET"));

        Assert.Throws<OperationCanceledException>(() => document.Pages[0].GetText(new CancellationToken(true)));
    }

    [Fact]
    public void Two_columns_are_read_one_after_the_other()
    {
        // The lines are written from the top to the bottom across both.
        PdfPageText text = Read(
            WriteLines(
                (50, 740, "A heading above both of the columns of this page of text"),
                (50, 700, "The first column begins here and has"),
                (320, 700, "The second column stands beside it"),
                (50, 688, "three lines of text that belong to"),
                (320, 688, "and is read when the first one has"),
                (50, 676, "one another."),
                (320, 676, "come to its end.")
            )
        );

        Assert.Equal(
            [
                "A heading above both of the columns of this page of text",
                "The first column begins here and has\nthree lines of text that belong to\none another.",
                "The second column stands beside it\nand is read when the first one has\ncome to its end.",
            ],
            text.GetBlocks(TestContext.Current.CancellationToken).Select(block => block.Text)
        );
    }

    [Fact]
    public void An_indented_line_after_a_finished_sentence_begins_a_paragraph()
    {
        PdfPageText text = Read(
            WriteLines(
                (50, 700, "One paragraph of two lines, which"),
                (50, 688, "ends here."),
                (65, 676, "Another one begins with an"),
                (50, 664, "indented line, and goes on.")
            )
        );

        Assert.Equal(
            ["One paragraph of two lines, which\nends here.", "Another one begins with an\nindented line, and goes on."],
            text.GetBlocks(TestContext.Current.CancellationToken).Select(block => block.Text)
        );
    }

    [Fact]
    public void Words_know_their_characters()
    {
        PdfPageText text = Read(WriteLines((50, 700, "one two"), (50, 688, "three")));

        PdfTextBlock block = Assert.Single(text.GetBlocks(TestContext.Current.CancellationToken));
        PdfTextWord[] words = [.. block.Lines.SelectMany(line => line.Words)];
        Assert.Equal(["one", "two", "three"], words.Select(word => word.Text));
        Assert.Equal([0, 4, 8], words.Select(word => word.FirstCharacter));
        Assert.All(words, word => Assert.Equal(10, word.FontSize, 0.001));
        Assert.Equal(block.Bounds, PdfRectangle.Union(words.Select(word => word.Bounds)));
    }

    private static string WriteLines(params (int X, int Y, string Text)[] lines) =>
        string.Concat(
            lines.Select(line =>
                string.Create(CultureInfo.InvariantCulture, $"BT /F 10 Tf {line.X} {line.Y} Td ({line.Text}) Tj ET\n")
            )
        );

    private static PdfPageText Read(string content, string? resources = null, params string[] objects)
    {
        using PdfDocument document = PdfDocument.Open(PdfFiles.Show(content, resources, objects));
        return document.Pages[0].GetText(TestContext.Current.CancellationToken);
    }
}
