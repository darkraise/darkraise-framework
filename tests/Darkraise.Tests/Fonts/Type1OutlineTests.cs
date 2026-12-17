using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.Type1Builder;

namespace Darkraise.Tests.Fonts;

/// <summary>The Type 1 charstring operators, accented letters and flexes, and how damaged programs fail.</summary>
public sealed class Type1OutlineTests
{
    // The first four subroutines every font has, which hand a flex and the change of hints to PostScript.
    private static readonly (int, byte[])[] StandardSubroutines =
    [
        (0, Code("3 0 callothersubr pop pop setcurrentpoint return")),
        (1, Code("0 1 callothersubr return")),
        (2, Code("0 2 callothersubr return")),
        (3, Code("return")),
        (4, Code("1 3 callothersubr pop callsubr return")),
        (5, Code("10 20 hstem return")),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // Each program starts at 100,0, the side bearing, with a width of 600.
    [Theory]
    [InlineData("10 20 rmoveto 5 6 rlineto closepath", "M 110 20 L 115 26 Z")]
    [InlineData("10 hmoveto 5 hlineto 6 vlineto closepath", "M 110 0 L 115 0 L 115 6 Z")]
    [InlineData("10 vmoveto -5 hlineto closepath", "M 100 10 L 95 10 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 rrcurveto closepath", "M 100 0 C 101 2 104 6 109 12 Z")]
    [InlineData("0 hmoveto 1 2 3 4 vhcurveto closepath", "M 100 0 C 100 1 102 4 106 4 Z")]
    [InlineData("0 hmoveto 1 2 3 4 hvcurveto closepath", "M 100 0 C 101 0 103 3 103 7 Z")]
    [InlineData(
        "0 hmoveto 108 hlineto 1131 vlineto -108 hlineto -1131 vlineto closepath",
        "M 100 0 L 208 0 L 208 1131 L 100 1131 L 100 0 Z"
    )]
    [InlineData("0 hmoveto 100000 hlineto closepath", "M 100 0 L 100100 0 Z")]
    [InlineData("0 hmoveto 5 2 div hlineto closepath", "M 100 0 L 102.5 0 Z")]
    // A closed contour does not move the point back to where it started.
    [InlineData("0 hmoveto 10 hlineto closepath 5 vmoveto 1 hlineto closepath", "M 100 0 L 110 0 Z M 110 5 L 111 5 Z")]
    // Drawing on after it starts a contour there, and a contour left open is closed.
    [InlineData("0 hmoveto 10 hlineto closepath 5 vlineto", "M 100 0 L 110 0 Z M 110 0 L 110 5 Z")]
    [InlineData("0 hmoveto 10 hlineto 5 vmoveto 1 hlineto", "M 100 0 L 110 0 Z M 110 5 L 111 5 Z")]
    [InlineData("5 hlineto closepath", "M 100 0 L 105 0 Z")]
    // Only the last operands count.
    [InlineData("7 7 10 20 rmoveto 5 hlineto closepath", "M 110 20 L 115 20 Z")]
    [InlineData("7 8 setcurrentpoint 1 hmoveto 5 hlineto closepath", "M 8 8 L 13 8 Z")]
    public void Every_drawing_operator_moves_the_point(string program, string expected)
    {
        Assert.Equal(expected, Outline(Glyph($"100 600 hsbw {program} endchar"), 1));
        // Other interpreters let a program stop without its last operator, so this one does.
        Assert.Equal(expected, Outline(Glyph($"100 600 hsbw {program}"), 1));
    }

    [Theory]
    [InlineData("10 20 hstem 10 20 vstem")]
    [InlineData("1 2 3 4 5 6 hstem3 1 2 3 4 5 6 vstem3")]
    [InlineData("dotsection")]
    [InlineData("1 2 #0F")]
    [InlineData("5 1 3 callothersubr pop callsubr")]
    [InlineData("5 4 callsubr")]
    // Counter hints, whose operands nothing takes back.
    [InlineData("1 2 3 4 4 12 callothersubr 1 2 2 13 callothersubr")]
    public void Hints_are_read_past(string hints)
    {
        Assert.Equal("M 10 0 L 15 0 Z", Outline(Glyph($"0 600 hsbw {hints} 10 hmoveto 5 hlineto closepath endchar"), 1));
    }

    [Fact]
    public void An_unknown_PostScript_procedure_gives_back_what_it_was_passed()
    {
        Assert.Equal(
            "M 10 20 L 15 20 Z",
            Outline(Glyph("0 600 hsbw 10 20 2 99 callothersubr pop pop rmoveto 5 hlineto closepath endchar"), 1)
        );
    }

    [Theory]
    [InlineData("50 600 hsbw endchar", 600, 50)]
    [InlineData("50 -60 600 1000 sbw endchar", 600, 50)]
    [InlineData("101 2 div 1201 2 div hsbw endchar", 600.5f, 50.5f)]
    [InlineData("endchar", 0, 0)]
    [InlineData("", 0, 0)]
    // Damage before the widths leaves none, and damage after them does not matter to them.
    [InlineData("div 50 600 hsbw endchar", 0, 0)]
    [InlineData("50 600 hsbw div", 600, 50)]
    public void The_program_states_the_advance_and_the_side_bearing(string program, float advance, float bearing)
    {
        FontInstance instance = Glyph(program).DefaultInstance;

        Assert.Equal((advance, bearing), (instance.GetAdvanceWidth(1), instance.GetLeftSideBearing(1)));
        Assert.Equal((0, 0), (instance.GetAdvanceWidth(9), instance.GetLeftSideBearing(9)));
        Assert.Null(instance.GetAdvanceHeight(1));
        Assert.Null(instance.GetVerticalOrigin(1));
    }

    [Fact]
    public void A_vertical_side_bearing_moves_the_first_point()
    {
        Assert.Equal("M 60 -60 L 65 -60 Z", Outline(Glyph("50 -60 600 0 sbw 10 hmoveto 5 hlineto closepath endchar"), 1));
    }

    [Fact]
    public void A_flex_is_two_curves()
    {
        const string flex =
            "1 callsubr 50 0 rmoveto 2 callsubr -40 1 rmoveto 2 callsubr 20 2 rmoveto 2 callsubr 20 hmoveto 2 callsubr "
            + "20 hmoveto 2 callsubr 20 -2 rmoveto 2 callsubr 10 -1 rmoveto 2 callsubr 50 {0} 200 0 callsubr ";

        Assert.Equal(
            "M 100 200 C 110 201 130 203 150 203 C 170 203 190 201 200 200 L 200 190 Z",
            Outline(Glyph($"0 600 hsbw 100 200 rmoveto {Flex(200)} -10 vlineto closepath endchar"), 1)
        );
        // It may begin a contour too.
        Assert.Equal(
            "M 0 0 C 10 1 30 3 50 3 C 70 3 90 1 100 0 Z",
            Outline(
                Glyph(
                    $"0 600 hsbw {Flex(100).Replace(" 200 0 callsubr", " 0 0 callsubr", StringComparison.Ordinal)} closepath endchar"
                ),
                1
            )
        );

        static string Flex(int endX) => string.Format(System.Globalization.CultureInfo.InvariantCulture, flex, endX);
    }

    // The accent's origin lies at the offset, plus the letter's side bearing and less the one the operator names.
    [Fact]
    public void An_accented_letter_is_drawn_from_its_parts()
    {
        FontFace face = Load(
            new Type1Builder
            {
                Subroutines = StandardSubroutines,
                Glyphs =
                [
                    (".notdef", Code("0 250 hsbw endchar")),
                    ("acute", Code("30 333 hsbw 0 500 rmoveto 5 hlineto closepath 1 2 setcurrentpoint 3 hlineto endchar")),
                    ("A", Code("20 700 hsbw 0 hmoveto 5 vlineto closepath endchar")),
                    ("Aacute", Code("20 710 hsbw 30 130 180 65 194 seac")),
                    ("again", Code("20 710 hsbw 30 130 180 65 194 seac 1 hlineto")),
                ],
            }
        );

        Assert.Equal("M 20 0 L 20 5 Z M 150 680 L 155 680 Z M 121 182 L 124 182 Z", Outline(face, 3));
        Assert.Equal(Outline(face, 3), Outline(face, 4));
        Assert.Equal((710, 20), (face.DefaultInstance.GetAdvanceWidth(3), face.DefaultInstance.GetLeftSideBearing(3)));
    }

    [Theory]
    [InlineData("0 600 hsbw 0 0 0 65 66 seac")]
    [InlineData("0 600 hsbw 0 0 0 66 65 seac")]
    // A code the Standard Encoding has no glyph for, and numbers that are no code.
    [InlineData("0 600 hsbw 0 0 0 65 128 seac")]
    [InlineData("0 600 hsbw 0 0 0 65 256 seac")]
    [InlineData("0 600 hsbw 0 0 0 -1 65 seac")]
    [InlineData("0 600 hsbw 0 0 65 65 seac")]
    // An accented letter that is a part of one: this one is A itself.
    [InlineData("0 600 hsbw 0 0 0 65 65 seac")]
    // Operands that are missing, and operators the format does not have.
    [InlineData("0 600 hsbw rmoveto")]
    [InlineData("0 600 hsbw 1 2 3 4 5 rrcurveto")]
    [InlineData("600 hsbw")]
    [InlineData("0 600 hsbw 5 div hlineto")]
    [InlineData("0 600 hsbw 5 0 div hlineto")]
    [InlineData("0 600 hsbw #02")]
    [InlineData("0 600 hsbw #0C05")]
    [InlineData("0 600 hsbw #0C")]
    [InlineData("0 600 hsbw #FF0000")]
    [InlineData("0 600 hsbw #F7")]
    // Calls that lead nowhere.
    [InlineData("0 600 hsbw callsubr")]
    [InlineData("0 600 hsbw 6 callsubr")]
    [InlineData("0 600 hsbw -1 callsubr")]
    [InlineData("0 600 hsbw pop")]
    [InlineData("0 600 hsbw 1 2 99 callothersubr")]
    [InlineData("0 600 hsbw -1 99 callothersubr")]
    [InlineData("0 600 hsbw 5 1 99 callothersubr pop pop")]
    // A flex that is not started, that has too few points, that is ended twice and that has too many points.
    [InlineData("0 600 hsbw 2 callsubr")]
    [InlineData("0 600 hsbw 50 0 0 0 callsubr")]
    [InlineData("0 600 hsbw 1 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 50 0 0 0 callsubr")]
    [InlineData(
        "0 600 hsbw 1 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 50 0 0 0 callsubr "
            + "50 0 0 0 callsubr"
    )]
    [InlineData("0 600 hsbw 1 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr 2 callsubr")]
    // A flex whose contour is closed before it ends.
    [InlineData(
        "0 600 hsbw 1 callsubr 2 callsubr 2 callsubr 2 callsubr closepath 2 callsubr 2 callsubr 2 callsubr 2 callsubr "
            + "50 0 0 0 callsubr"
    )]
    public void A_damaged_program_sends_nothing(string program)
    {
        FontFace face = Load(
            new Type1Builder
            {
                Subroutines = StandardSubroutines,
                Glyphs =
                [
                    (".notdef", Code("0 250 hsbw 10 hmoveto 5 hlineto closepath endchar")),
                    ("A", Code($"0 600 hsbw 10 hmoveto 5 hlineto closepath {program}")),
                ],
            }
        );
        var sink = new OutlineRecorder();

        var raised = Assert.Throws<MalformedFileException>(() => face.DefaultInstance.GetOutline(1, sink, Token));

        Assert.StartsWith("Glyph 1 is damaged: ", raised.Message, StringComparison.Ordinal);
        Assert.Empty(sink.Steps);
        Assert.Equal("M 10 0 L 15 0 Z", Outline(face, 0));
    }

    [Fact]
    public void The_stack_holds_48_operands()
    {
        string full = string.Join(' ', Enumerable.Repeat("1", 48));

        Assert.Equal("M 1 0 L 2 0 Z", Outline(Glyph($"0 600 hsbw {full} hmoveto 1 hlineto endchar"), 1));
        Assert.Throws<MalformedFileException>(() => Outline(Glyph($"0 600 hsbw {full} 1 hmoveto endchar"), 1));
    }

    [Fact]
    public void Each_limit_stops_the_glyph_that_passes_it()
    {
        (int, byte[])[] nested = [(0, Code("1 callsubr return")), (1, Code("2 callsubr return")), (2, Code("5 hlineto return"))];
        // Fifteen steps: six here, and three in each subroutine.
        byte[] program = Code("0 600 hsbw 0 callsubr endchar");

        Assert.Equal("M 0 0 L 5 0 Z", Draw(new FontLimits { MaxSubroutineDepth = 3 }));
        Assert.Throws<ImageLimitExceededException>(() => Draw(new FontLimits { MaxSubroutineDepth = 2 }));
        Assert.Equal("M 0 0 L 5 0 Z", Draw(new FontLimits { MaxPointsPerGlyph = 2 }));
        Assert.Throws<ImageLimitExceededException>(() => Draw(new FontLimits { MaxPointsPerGlyph = 1 }));
        Assert.Equal("M 0 0 L 5 0 Z", Draw(new FontLimits { MaxGlyphWork = 15 }));
        Assert.Throws<ImageLimitExceededException>(() => Draw(new FontLimits { MaxGlyphWork = 14 }));

        string Draw(FontLimits limits) =>
            Outline(Load(new Type1Builder { Subroutines = nested, Glyphs = [(".notdef", program)] }, limits), 0);
    }

    // Thirty bytes of calls, each ten times the one below, would run ten thousand million steps.
    [Fact]
    public void Calls_that_multiply_stop_at_the_work_limit()
    {
        (int, byte[])[] multiplying =
        [
            .. Enumerable
                .Range(0, 9)
                .Select(i => (i, Code(string.Concat(Enumerable.Repeat($"{i + 1} callsubr ", 10)) + "return"))),
            (9, Code("return")),
        ];
        var font = new Type1Builder { Subroutines = multiplying, Glyphs = [(".notdef", []), ("A", Code("0 callsubr endchar"))] };

        FontFace face = Load(font);
        Assert.Throws<ImageLimitExceededException>(() => Outline(face, 1));
        Assert.Equal(0, face.DefaultInstance.GetAdvanceWidth(1));

        // Reading the widths runs the programs too, so many such glyphs stop the load.
        var many = new Type1Builder
        {
            Subroutines = multiplying,
            Glyphs = [.. Enumerable.Range(0, 20).Select(i => ($"g{i}", Code("0 callsubr endchar")))],
        };
        Assert.Throws<ImageLimitExceededException>(() => Load(many, new FontLimits { MaxDecompressedBytes = 10_000_000 }));
    }

    [Fact]
    public void A_cancelled_token_stops_the_outline()
    {
        FontFace face = Glyph("0 600 hsbw endchar");
        var sink = new OutlineRecorder();

        Assert.Throws<OperationCanceledException>(() =>
            face.DefaultInstance.GetOutline(1, sink, new CancellationToken(canceled: true))
        );
    }

    // The program as glyph 1.
    private static FontFace Glyph(string program) =>
        Load(
            new Type1Builder
            {
                Subroutines = StandardSubroutines,
                Glyphs = [(".notdef", Code("0 250 hsbw endchar")), ("A", Code(program))],
            }
        );

    private static FontFace Load(Type1Builder font, FontLimits? limits = null) =>
        FontFile.Load(font.Build(), new FontLoadOptions { Limits = limits ?? FontLimits.Default }, Token).Faces[0];

    private static string Outline(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        FontBounds? box = face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        Assert.Equal(sink.Steps.Count == 0, box is null);
        return sink.ToString();
    }
}
