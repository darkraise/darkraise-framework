using System.Text;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Fonts.Subsetting;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>Text from right to left in files that are written here and read back, and in those that others write.</summary>
public sealed class PdfRightToLeftTests
{
    // PostScript outlines, with letters of every script.
    private const string Wide = "text-rendering-tests/FDArrayTest257.otf";

    // TrueType outlines whose letters are composed of several glyphs, each at a height of its own.
    private const string Slanted = "in-house/NotoNastaliqUrdu-Regular.ttf";

    private const string Composite =
        "/Type/Font/Subtype/Type0/BaseFont/A/Encoding/Identity-H"
        + "/DescendantFonts[<</Subtype/CIDFontType2/BaseFont/A/CIDSystemInfo<</Registry(Adobe)/Ordering(Identity)/Supplement 0>>/DW 500>>]";

    private static readonly SolidPaint s_black = new(new ColorRgba(0, 0, 0, 255));

    public static TheoryData<string, string> Lines { get; } =
        new()
        {
            { Wide, "שלום עולם" },
            { Wide, "בְּרֵאשִׁית בָּרָא אֱלֹהִים" },
            { Wide, "פָּרָשָׁה 12 (חֵלֶק א) 3.5" },
            { Wide, "השָׁלוֹם two words וְעוֹד" },
            { Wide, "The word שָׁלוֹם means peace, 12 times" },
            { Wide, "The words שלום עולם (here) stay" },
            { Wide, "The word לָכֶםִ ends with a mark" },
            { Wide, "السلام عليكم ولا إله إلا الله" },
            { Wide, "بِسْمِ ٱللَّهِ ٱلرَّحْمَٰنِ ٱلرَّحِيمِ" },
            { Wide, "هذا كلام PDF reader للاختبار" },
            { Wide, "سنة 2024 (الأولى) ١٢٣ كتاب" },
            { Wide, "כֻּלּוֹ. וְעוֹדָהּ, מַשִּׁיחוֹ" },
            { Wide, "كان عيناً. ثم علةٍ، وشعاعاً: فلا" },
            { Wide, "בשנת 2014. ואז עמוד 12, שורה 3:" },
            { Wide, "השעה 12:30, ועוד 3,500.25 בסך הכל." },
            { Wide, "الجين p53 أو 3D هنا، وC++ أيضاً" },
            { Wide, "בכתובת read/957 כאן, ב-5 ימים" },
            { Slanted, "السلام عليكم ولا إله إلا الله" },
            { Slanted, "الأولاد لا يلعبون" },
            { Slanted, "لا" },
            { Slanted, "بِسْمِ اللَّهِ الرَّحْمٰنِ الرَّحِيمِ" },
            { Slanted, "لَا إِلٰهَ إِلَّا" },
            { Slanted, "یہ کتاب ۱۲۳ (نئی) ہے" },
        };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [MemberData(nameof(Lines))]
    public void A_line_reads_back_as_it_was(string font, string line) =>
        Assert.Equal(line, Assert.Single(PdfWritten.ReadTexts(Write(line, (line.Length, Load(font), 15)))).TrimEnd());

    [Fact]
    public void A_line_of_several_fonts_with_small_capitals_stays_one_line()
    {
        const string Line = "السلام عليكم שָׁלוֹם ABC ولا إله";
        int hebrew = Line.IndexOf('\u05E9', StringComparison.Ordinal),
            capitals = Line.IndexOf('B', StringComparison.Ordinal),
            arabic = Line.LastIndexOf('\u0648');

        byte[] file = Write(
            Line,
            (hebrew, Load(Slanted), 15),
            (capitals, Load(Wide), 15),
            (arabic, Load(Wide), 11),
            (Line.Length, Load(Slanted), 15)
        );

        Assert.Equal(Line, Assert.Single(PdfWritten.ReadTexts(file)).TrimEnd());
    }

    [Theory]
    [InlineData(ShapingDirection.RightToLeft)]
    [InlineData(ShapingDirection.LeftToRight)]
    public void A_ligature_reads_back_in_order_and_is_drawn_once(ShapingDirection direction)
    {
        ShapingFont font = PdfWritten.Load();
        ShapedGlyph glyph = Shape(font, "W")[0];
        byte[] ligature = Write(font, "\u0644\u0627", [glyph with { Cluster = 0 }], direction);
        byte[] plain = Write(font, "W", [glyph with { Cluster = 0 }], ShapingDirection.LeftToRight);

        if (direction == ShapingDirection.RightToLeft)
            Assert.Equal("\u0644\u0627", Assert.Single(PdfWritten.ReadTexts(ligature)));
        AssertAlike(plain, ligature);
    }

    [Fact]
    public void Marks_are_drawn_where_the_shaper_puts_them()
    {
        ShapingFont font = PdfWritten.Load();
        ShapedGlyph letter = Shape(font, "W")[0],
            mark = Shape(font, "o")[0] with { XAdvance = 0 };
        ShapedGlyph[] glyphs =
        [
            mark with
            {
                Cluster = 1,
                XOffset = 300,
                YOffset = 700,
            },
            mark with
            {
                Cluster = 1,
                XOffset = 100,
                YOffset = -500,
            },
            letter with
            {
                Cluster = 1,
            },
            letter with
            {
                Cluster = 0,
            },
        ];
        const string Text = "\u05D0\u05D1\u05B8\u05C1";

        byte[] file = Write(font, Text, glyphs, ShapingDirection.RightToLeft);

        Assert.Equal(Text, Assert.Single(PdfWritten.ReadTexts(file)));
        AssertAlike(Write(font, Text, glyphs, ShapingDirection.LeftToRight), file);
    }

    [Fact]
    public void A_letter_with_very_many_marks_is_written_as_well()
    {
        ShapingFont font = PdfWritten.Load();
        ShapedGlyph letter = Shape(font, "W")[0] with { Cluster = 0 };
        string text = "\u05D0" + new string('\u05B8', 5000);
        ShapedGlyph[] glyphs = [.. Enumerable.Repeat(letter with { XAdvance = 0 }, 5000), letter];

        string read = Assert.Single(PdfWritten.ReadTexts(Write(font, text, glyphs, ShapingDirection.RightToLeft)));

        Assert.Equal(text.Order(), read.Order());
    }

    [Fact]
    public void A_font_holds_so_many_composed_glyphs_and_no_more()
    {
        var writer = new FontWriter(PdfWritten.Load().Instance, new PdfReference(null, 1, 0));
        int count = 0;
        while (writer.GetCode(new ComposedGlyph(count, []), "a") is not null)
            count++;

        Assert.InRange(count, 10_000, ushort.MaxValue);
        Assert.NotNull(writer.GetCode(new ComposedGlyph(0, []), "a"));
    }

    // What Chrome writes: each run marked as shown backwards, marks as texts of their own, and clusters replaced.
    [Theory]
    [InlineData("/ReversedChars BMC <0001> Tj 5 0 Td <0002> Tj 5 0 Td <0003> Tj EMC", "\u05D0\u05D1\u05D2")]
    [InlineData("/ReversedChars BMC <0005> Tj 5 0 Td <0003> Tj EMC", "\u05D0\u0644\u0627")]
    [InlineData("<0005> Tj", "\u0644\u0627")]
    [InlineData("/Span<</ActualText<FEFF06440627>>> BDC <0005> Tj EMC", "\u0644\u0627")]
    [InlineData("/ReversedChars BMC <0006> Tj 5 0 Td <0003> Tj 5 0 Td <0007> Tj EMC", "(\u05D0)")]
    [InlineData(
        "/ReversedChars BMC <0001> Tj /Span<</ActualText<FEFF05D105B8>>> BDC 7 4 Td <0004> Tj -2 -4 Td <0002> Tj EMC 5 0 Td <0003> Tj EMC",
        "\u05D0\u05D1\u05B8\u05D2"
    )]
    [InlineData(
        "/ReversedChars BMC /Span<</ActualText<FEFF05D105B805C1>>> BDC 2 4 Td <0004> Tj -2 -4 Td <0002> Tj EMC 5 0 Td <0003> Tj EMC",
        "\u05D0\u05D1\u05B8\u05C1"
    )]
    [InlineData(
        "/Span<</ActualText<FEFF05D105B8>>> BDC 2 4 Td /F 4 Tf <0004> Tj -2 -4 Td /F 10 Tf <0002> Tj EMC"
            + " /ReversedChars BMC 5 0 Td <0001> Tj 5 0 Td <0003> Tj EMC",
        "\u05D0\u05D2\u05D1\u05B8"
    )]
    [InlineData(
        "<0003> Tj /ReversedChars BMC /Span<</ActualText<FEFF05D105B8>>> BDC 8 4 Td /F 4 Tf <0004> Tj -3 -4 Td /F 10 Tf <0002> Tj EMC"
            + " 5 0 Td <0001> Tj EMC",
        "\u05D2\u05D1\u05B8\u05D0"
    )]
    public void Runs_that_are_marked_as_shown_backwards_are_turned_round(string content, string expected) =>
        Assert.Equal(expected, Read($"BT /F 10 Tf 50 500 Td {content} ET"));

    [Fact]
    public void A_run_on_a_line_that_is_turned_stays_one() =>
        Assert.Equal(
            "\u05D0\u05D1\u05D2\u05D1\u05D2",
            Read(
                "BT /F 10 Tf 0 1 -1 0 50 500 Tm /ReversedChars BMC <0001> Tj 5 0 Td <0002> Tj 5 0 Td <0001> Tj 5 0 Td <0002> Tj"
                    + " 5 0 Td <0003> Tj EMC ET"
            )
        );

    [Theory]
    [InlineData("05D00020003100320020003A", "\u05D0 12 :")]
    [InlineData("002805D00029", "(\u05D0)")]
    [InlineData("0028D802DD000029", "(\uD802\uDD00)")]
    [InlineData("05D0000A05D1", "\u05D0 \u05D1")]
    public void What_the_file_says_in_place_of_glyphs_keeps_its_order(string text, string expected) =>
        Assert.Equal(
            $"\u05D0{expected}\u05D1",
            Read(
                $"BT /F 10 Tf 50 500 Td <0002> Tj /Span<</ActualText<FEFF{text}>>> BDC 5 0 Td <000100010001> Tj EMC 15 0 Td /ReversedChars BMC <0003> Tj EMC ET"
            )
        );

    [Fact]
    public void A_number_behind_a_word_that_is_shown_with_it_is_read_with_it() =>
        Assert.Equal(
            "\u05D1 e 1 \u05D2",
            Read("BT /F 10 Tf 50 500 Td <0001000A> Tj 10 0 Td <0008000A000B> Tj 15 0 Td <000A0002> Tj ET")
        );

    [Fact]
    public void A_mark_stays_with_its_letter_from_left_to_right_too() =>
        Assert.Equal("\u05D0 e\u0301 \u05D1", Read("BT /F 10 Tf 50 500 Td <0002000A00080009000A0003> Tj ET"));

    [Theory]
    [InlineData("/ReversedChars BMC /Span<</ActualText()>> BDC <0001> Tj EMC EMC", "\u05D2")]
    [InlineData("/ReversedChars BMC /Span<</ActualText<FEFF0001>>> BDC <0001> Tj EMC EMC", "")]
    [InlineData("/ReversedChars BMC /Span<</ActualText<FEFFD800>>> BDC <0001> Tj EMC 5 0 Td <0002> Tj EMC", "\u05D1")]
    [InlineData(
        "/Span<</ActualText<FEFF05D0>>> BDC /ReversedChars BMC <0001> Tj EMC /ReversedChars BMC 5 0 Td <0002> Tj EMC EMC",
        "\u05D0"
    )]
    [InlineData("/ReversedChars BMC <00010002> Tj 0 -30 Td <00020003> Tj EMC", "\u05D1\u05D2\n\u05D0\u05D1")]
    [InlineData("/ReversedChars BMC /ReversedChars BMC <0001> Tj 5 0 Td <0002> Tj", "\u05D1\u05D2")]
    public void Marks_that_make_no_sense_do_no_harm(string content, string expected) =>
        Assert.Equal(expected, Read($"BT /F 10 Tf 50 500 Td {content} ET"));

    [Fact]
    public void A_long_run_with_a_long_replacement_is_read_once()
    {
        string marks = string.Concat(Enumerable.Repeat("/A BMC 0.01 0 Td <0001> Tj EMC ", 20_000));
        string replacement = string.Concat(Enumerable.Repeat("05D005B8", 20_000));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        string text = Read(
            $"BT /F 10 Tf 50 500 Td /ReversedChars BMC {marks} /Span<</ActualText<FEFF{replacement}>>> BDC {marks} EMC EMC ET",
            stop.Token
        );

        Assert.Equal(20_000, text.Count(letter => letter == '\u05B8'));
    }

    private static ShapingFont Load(string font) => PdfWritten.Load($"../../shaping/cases/{font}");

    private static byte[] Write(string line, params (int End, ShapingFont Font, float Size)[] parts)
    {
        var styles = new List<TextStyleRun>();
        int from = 0;
        foreach ((int end, ShapingFont font, float size) in parts)
        {
            styles.Add(new TextStyleRun(from, end - from, new FontFallback([font]), size, [], null));
            from = end;
        }

        TextBlock block = TextBlock.Create(line, styles, BidiDirection.Auto, Token);
        return PdfWritten.Write(
            "right-to-left",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(600, 100);
                TextLine only = Assert.Single(block.BreakLines(float.MaxValue, LineOverflow.Overflow, Token));
                page.DrawText(line, only, new PointD(20, 50), s_black);
            }
        );
    }

    private static byte[] Write(ShapingFont font, string text, ShapedGlyph[] glyphs, ShapingDirection direction) =>
        PdfWritten.Write(
            "right-to-left-glyphs",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(120, 80);
                var run = new GlyphRun(font, direction, UnicodeScript.Hebrew, 0, text.Length, glyphs);
                page.DrawText(text, run, new PointD(20, 50), 30, s_black);
            }
        );

    private static ShapedGlyph[] Shape(ShapingFont font, string text)
    {
        var style = new TextStyleRun(0, text.Length, new FontFallback([font]), 10, [], null);
        TextLine line = TextBlock
            .Create(text, [style], BidiDirection.LeftToRight, Token)
            .BreakLines(float.MaxValue, LineOverflow.Overflow, Token)[0];
        return line.Runs[0].Run.Glyphs.ToArray();
    }

    // Edges differ a little where a place was rounded to the font's units.
    private static void AssertAlike(byte[] expectedFile, byte[] actualFile)
    {
        using PixelBuffer expected = PdfWritten.Render(expectedFile, scale: 2);
        using PixelBuffer actual = PdfWritten.Render(actualFile, scale: 2);
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        int shown = 0,
            apart = 0;
        for (int y = 0; y < expected.Height; y++)
        {
            ReadOnlySpan<byte> first = expected.GetRow(0, y),
                second = actual.GetRow(0, y);
            for (int x = 0; x < first.Length; x++)
            {
                shown += first[x] < 64 ? 1 : 0;
                apart += Math.Abs(second[x] - first[x]) > 24 ? 1 : 0;
                Assert.InRange(second[x] - first[x], -64, 64);
            }
        }

        Assert.True(shown > 500);
        Assert.InRange(apart, 0, shown / 50);
    }

    private static string Read(string content, CancellationToken cancellationToken = default)
    {
        const string Map =
            "11 beginbfchar <0001> <05D2> <0002> <05D1> <0003> <05D0> <0004> <05B8> <0005> <06440627> <0006> <0029> <0007> <0028> "
            + "<0008> <0065> <0009> <0301> <000A> <0020> <000B> <0031> endbfchar";
        using PdfDocument document = PdfDocument.Open(
            PdfFiles.Show(content, "/Font<</F 5 0 R>>", $"<<{Composite}/ToUnicode 6 0 R>>", PdfFiles.Stream("", Map)),
            cancellationToken: cancellationToken
        );
        return document.Pages[0].GetText(cancellationToken).Text;
    }
}
