using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>What Type 2 charstrings draw, and how damaged and endless ones stop.</summary>
public sealed class CffOutlineTests
{
    private static readonly byte[] Empty = Code("endchar");

    // Standard strings 34 and 125, the letter and the accent of the accented glyphs.
    private static readonly byte[] LetterAndAcute = [0, .. Words(34, 125, 200)];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("10 20 rmoveto 1 2 3 4 rlineto", "M 10 20 L 11 22 L 14 26 Z")]
    [InlineData("10 hmoveto 1 2 3 hlineto", "M 10 0 L 11 0 L 11 2 L 14 2 Z")]
    [InlineData("10 vmoveto 1 2 3 vlineto", "M 0 10 L 0 11 L 2 11 L 2 14 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 1 1 1 1 1 1 rrcurveto", "M 0 0 C 1 2 4 6 9 12 C 10 13 11 14 12 15 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 rcurveline", "M 0 0 C 1 2 4 6 9 12 L 16 20 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 rlinecurve", "M 0 0 L 1 2 C 4 6 9 12 16 20 Z")]
    [InlineData("0 hmoveto 1 2 3 4 vvcurveto", "M 0 0 C 0 1 2 4 2 8 Z")]
    [InlineData("0 hmoveto 9 1 2 3 4 1 2 3 4 vvcurveto", "M 0 0 C 9 1 11 4 11 8 C 11 9 13 12 13 16 Z")]
    [InlineData("0 hmoveto 1 2 3 4 hhcurveto", "M 0 0 C 1 0 3 3 7 3 Z")]
    [InlineData("0 hmoveto 9 1 2 3 4 1 2 3 4 hhcurveto", "M 0 0 C 1 9 3 12 7 12 C 8 12 10 15 14 15 Z")]
    [InlineData("0 hmoveto 1 2 3 4 hvcurveto", "M 0 0 C 1 0 3 3 3 7 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 hvcurveto", "M 0 0 C 1 0 3 3 8 7 Z")]
    [InlineData("0 hmoveto 1 2 3 4 1 2 3 4 hvcurveto", "M 0 0 C 1 0 3 3 3 7 C 3 8 5 11 9 11 Z")]
    [InlineData("0 hmoveto 1 2 3 4 1 2 3 4 5 hvcurveto", "M 0 0 C 1 0 3 3 3 7 C 3 8 5 11 9 16 Z")]
    [InlineData("0 hmoveto 1 2 3 4 vhcurveto", "M 0 0 C 0 1 2 4 6 4 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 vhcurveto", "M 0 0 C 0 1 2 4 6 9 Z")]
    [InlineData("0 hmoveto 1 2 3 4 1 2 3 4 vhcurveto", "M 0 0 C 0 1 2 4 6 4 C 7 4 9 7 9 11 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 1 1 1 1 1 1 50 flex", "M 0 0 C 1 2 4 6 9 12 C 10 13 11 14 12 15 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 hflex", "M 0 0 C 1 0 3 3 7 3 C 12 3 18 0 25 0 Z")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 9 hflex1", "M 0 0 C 1 2 4 6 9 6 C 15 6 22 14 31 0 Z")]
    [InlineData("0 hmoveto 10 1 10 1 10 1 10 1 10 1 7 flex1", "M 0 0 C 10 1 20 2 30 3 C 40 4 50 5 57 0 Z")]
    [InlineData("0 hmoveto 1 10 1 10 1 10 1 10 1 10 7 flex1", "M 0 0 C 1 10 2 20 3 30 C 4 40 5 50 0 57 Z")]
    [InlineData("1 2 rmoveto 5 hlineto 1 2 rmoveto 5 vlineto", "M 1 2 L 6 2 Z M 7 4 L 7 9 Z")]
    [InlineData("1 2 rmoveto", "M 1 2 Z")]
    public void Every_drawing_operator_moves_the_point(string program, string expected)
    {
        Assert.Equal(expected, Outline(program + " endchar").Text);
    }

    [Theory]
    [InlineData("-107 107", "L -107 0 L -107 107")]
    [InlineData("108 -108", "L 108 0 L 108 -108")]
    [InlineData("1131 -1131", "L 1131 0 L 1131 -1131")]
    [InlineData("32767 -32768", "L 32767 0 L 32767 -32768")]
    [InlineData("1.5 -0.25", "L 1.5 0 L 1.5 -0.25")]
    [InlineData("3 4 add", "L 7 0")]
    [InlineData("3 4 sub", "L -1 0")]
    [InlineData("3 4 mul", "L 12 0")]
    [InlineData("7 2 div", "L 3.5 0")]
    [InlineData("3 neg", "L -3 0")]
    [InlineData("-3 abs", "L 3 0")]
    [InlineData("9 sqrt", "L 3 0")]
    [InlineData("1 2 drop", "L 1 0")]
    [InlineData("5 dup", "L 5 0 L 5 5")]
    [InlineData("1 2 exch", "L 2 0 L 2 1")]
    [InlineData("7 8 9 1 index", "L 7 0 L 7 8 L 16 8 L 16 16")]
    [InlineData("7 8 -1 index", "L 7 0 L 7 8 L 15 8")]
    [InlineData("1 2 3 3 1 roll", "L 3 0 L 3 1 L 5 1")]
    [InlineData("1 2 3 3 -1 roll", "L 2 0 L 2 3 L 3 3")]
    [InlineData("1 2 3 2 5 roll", "L 1 0 L 1 3 L 3 3")]
    [InlineData("1 2 0 1 roll", "L 1 0 L 1 2")]
    [InlineData("6 7 1 2 ifelse", "L 6 0")]
    [InlineData("6 7 2 2 ifelse", "L 6 0")]
    [InlineData("6 7 2 1 ifelse", "L 7 0")]
    [InlineData("3 3 eq", "L 1 0")]
    [InlineData("3 4 eq", "L 0 0")]
    [InlineData("2 5 and", "L 1 0")]
    [InlineData("2 0 and", "L 0 0")]
    [InlineData("0 5 or", "L 1 0")]
    [InlineData("0 0 or", "L 0 0")]
    [InlineData("0 not", "L 1 0")]
    [InlineData("5 not", "L 0 0")]
    [InlineData("42 3 put 3 get", "L 42 0")]
    [InlineData("9 get", "L 0 0")]
    [InlineData("random", "L 0.5 0")]
    [InlineData("5 dotsection 6", "L 6 0")]
    public void Numbers_and_arithmetic_leave_their_result(string calculation, string expected)
    {
        Assert.Equal($"M 0 0 {expected} Z", Outline($"0 hmoveto {calculation} hlineto endchar").Text);
    }

    // Nine stems need two mask bytes, here ones that would end the glyph if they were read as operators. The last five
    // stems come without their own operator.
    [Theory]
    [InlineData("1 2 1 2 1 2 1 2 hstemhm 1 2 1 2 1 2 1 2 1 2 hintmask #0E0E 3 4 rmoveto 5 hlineto cntrmask #0E0E 6 vlineto")]
    [InlineData("1 2 1 2 1 2 1 2 hstem 1 2 1 2 1 2 1 2 1 2 vstem 3 4 rmoveto 5 hlineto hintmask #0E0E 6 vlineto")]
    public void Hints_are_read_past(string program)
    {
        Assert.Equal("M 3 4 L 8 4 L 8 10 Z", Outline(program + " endchar").Text);
    }

    [Theory]
    [InlineData("endchar", 200)]
    [InlineData("5 endchar", 105)]
    [InlineData("-5.5 endchar", 94.5)]
    [InlineData("10 hmoveto endchar", 200)]
    [InlineData("5 10 hmoveto endchar", 105)]
    [InlineData("5 10 vmoveto endchar", 105)]
    [InlineData("5 1 2 rmoveto endchar", 105)]
    [InlineData("1 2 rmoveto 7 endchar", 200)]
    [InlineData("1 2 hstem 7 10 hmoveto endchar", 200)]
    [InlineData("5 1 2 hstem endchar", 105)]
    [InlineData("5 1 2 vstemhm endchar", 105)]
    [InlineData("5 1 2 hintmask #80 endchar", 105)]
    [InlineData("0 0 65 194 endchar", 200)]
    [InlineData("5 0 0 65 194 endchar", 105)]
    [InlineData("2 3 add 10 hmoveto endchar", 105)]
    [InlineData("-107 callsubr 10 hmoveto endchar", 105)]
    [InlineData("drop", 200)]
    [InlineData("32767 dup mul dup mul dup mul dup mul 10 hmoveto endchar", 0)] // past a float's range
    public void The_width_comes_before_the_first_operands(string program, float expected)
    {
        FontFace face = Load(
            new CffBuilder
            {
                Glyphs = [Empty, Code(program), Empty],
                Charset = [0, .. Words(34, 125)],
                Private = Code("200 #14 100 #15"),
                Subroutines = [Code("5 return")],
            }
        );

        Assert.Equal(expected, face.DefaultInstance.GetAdvanceWidth(1));
        Assert.Equal(200, face.DefaultInstance.GetAdvanceWidth(0));
        Assert.Equal(0, face.DefaultInstance.GetAdvanceWidth(3));
    }

    [Fact]
    public void Subroutines_share_the_point_and_the_operands()
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty, Code("1 2 rmoveto 5 -107 callsubr 7 -106 callgsubr 1 hlineto")],
            Subroutines = [Code("hlineto -107 callgsubr return")],
            // The last ends the glyph from inside.
            GlobalSubroutines = [Code("6 vlineto"), Code("hlineto endchar")],
        };

        Assert.Equal("M 1 2 L 6 2 L 6 8 L 13 8 Z", Outline(Load(font), 1).Text);
    }

    [Theory]
    [InlineData(1_239, -107)]
    [InlineData(1_240, -1_131)]
    [InlineData(33_899, -1_131)]
    [InlineData(33_900, -32_768)]
    public void Subroutine_numbers_start_below_zero_by_the_size_of_the_list(int count, int first)
    {
        byte[][] subroutines = [.. Enumerable.Repeat(Code("return"), count)];
        subroutines[0] = Code("5 hlineto return");
        subroutines[^1] = Code("6 hlineto return");
        var font = new CffBuilder
        {
            Glyphs = [Empty, Code($"0 hmoveto {first} callgsubr {first + count - 1} callgsubr endchar")],
            GlobalSubroutines = subroutines,
        };

        Assert.Equal("M 0 0 L 5 0 L 11 0 Z", Outline(Load(font), 1).Text);
    }

    // The letter's two stems must not be counted for the accent, whose mask is one byte.
    [Fact]
    public void An_accented_letter_is_drawn_from_its_parts()
    {
        var font = new CffBuilder
        {
            Glyphs =
            [
                Empty,
                Code("1 2 1 2 1 2 1 2 1 2 1 2 1 2 1 2 hstemhm hintmask #FF 10 hmoveto 5 hlineto endchar"),
                Code("1 2 hstemhm hintmask #80 1 2 rmoveto 3 vlineto endchar"),
                Code("30 40 65 194 endchar"),
            ],
            Charset = LetterAndAcute,
        };

        (string text, FontBounds? box) = Outline(Load(font), 3);

        Assert.Equal("M 10 0 L 15 0 Z M 31 42 L 31 45 Z", text);
        Assert.Equal(new FontBounds(10, 0, 31, 45), box);
    }

    [Theory]
    [InlineData("0 0 65 200 endchar")] // dieresis, which the font does not hold
    [InlineData("0 0 65 0 endchar")] // a code that stands for nothing
    [InlineData("0 0 65 256 endchar")]
    [InlineData("0 0 -1 65 endchar")]
    public void An_accented_letter_needs_both_its_parts(string program)
    {
        var font = new CffBuilder { Glyphs = [Empty, Empty, Empty, Code(program)], Charset = LetterAndAcute };

        Assert.Throws<MalformedFileException>(() => Outline(Load(font), 3));
    }

    [Fact]
    public void An_accented_letter_is_no_part_of_another_one()
    {
        var font = new CffBuilder
        {
            Glyphs = [Empty, Code("0 0 194 194 endchar"), Empty, Code("0 0 65 194 endchar")],
            Charset = LetterAndAcute,
        };

        Assert.NotNull(Load(font));
        Assert.Null(Outline(Load(font), 1).Box);
        Assert.Throws<MalformedFileException>(() => Outline(Load(font), 3));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1 2 rmoveto")]
    [InlineData("1 2 rmoveto return")]
    [InlineData("5 hlineto endchar")]
    [InlineData("1 2 3 4 rrcurveto endchar")]
    [InlineData("rmoveto endchar")]
    [InlineData("1 2 3 4 rmoveto endchar")]
    [InlineData("1 2 3 hmoveto endchar")]
    [InlineData("0 hmoveto 1 rlineto endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 rrcurveto endchar")]
    [InlineData("0 hmoveto 1 2 rcurveline endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 rlinecurve endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 9 rlinecurve endchar")]
    [InlineData("0 hmoveto 1 2 hhcurveto endchar")]
    [InlineData("0 hmoveto 1 2 3 vvcurveto endchar")]
    [InlineData("0 hmoveto 1 2 3 hvcurveto endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 vhcurveto endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 hflex endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 1 2 3 4 5 6 flex endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 hflex1 endchar")]
    [InlineData("0 hmoveto 1 2 3 4 5 6 7 8 9 10 flex1 endchar")]
    [InlineData("0 hmoveto 5 hlineto 0 hmoveto 5 hlineto add endchar")]
    [InlineData("1 add endchar")]
    [InlineData("drop endchar")]
    [InlineData("1 0 div endchar")]
    [InlineData("-1 sqrt endchar")]
    [InlineData("1 32 put endchar")]
    [InlineData("-1 get endchar")]
    [InlineData("1 1 index endchar")]
    [InlineData("1 2 3 1 roll endchar")]
    [InlineData("1 -1 1 roll endchar")]
    [InlineData("callsubr endchar")]
    [InlineData("0 callsubr endchar")]
    [InlineData("0 callgsubr endchar")]
    [InlineData("-108 callgsubr endchar")]
    [InlineData("#00 endchar")]
    [InlineData("#02 endchar")]
    [InlineData("#09 endchar")]
    [InlineData("#0D endchar")]
    [InlineData("#0F endchar")]
    [InlineData("#10 endchar")]
    [InlineData("#11 endchar")]
    [InlineData("#0C01 endchar")]
    [InlineData("#0C08 endchar")]
    [InlineData("#0C26 endchar")]
    [InlineData("#0C")]
    [InlineData("#1C01")]
    [InlineData("#FF000000")]
    [InlineData("1 2 hstem hintmask")]
    [InlineData("32767 dup mul dup mul dup mul dup mul hmoveto endchar")]
    [InlineData("32767 dup mul dup mul dup mul dup mul dup mul dup mul dup mul dup mul hmoveto endchar")]
    public void A_damaged_program_sends_nothing(string program)
    {
        FontInstance instance = Load(
            new CffBuilder { Glyphs = [Code("1 2 rmoveto endchar"), Code(program)], GlobalSubroutines = [Code("return")] }
        ).DefaultInstance;
        var sink = new OutlineRecorder();

        MalformedFileException failure = Assert.Throws<MalformedFileException>(() => instance.GetOutline(1, sink, Token));

        Assert.Empty(sink.Steps);
        Assert.StartsWith("Glyph 1 is damaged: ", failure.Message, StringComparison.Ordinal);
        Assert.Throws<MalformedFileException>(() => instance.GetLeftSideBearing(1));
        Assert.NotNull(instance.GetOutline(0, sink, Token));
    }

    [Fact]
    public void The_stack_holds_48_operands()
    {
        string full = string.Join(' ', Enumerable.Repeat("1", 48));

        Assert.Equal(25, Outline($"0 hmoveto {full} rlineto endchar").Text.Split('L', 'M').Length - 1);
        Assert.Throws<MalformedFileException>(() => Outline($"0 hmoveto {full} 1 rlineto endchar"));
    }

    [Fact]
    public void Each_limit_stops_the_glyph_that_passes_it()
    {
        // Subroutine i calls the next one, and the last draws.
        CffBuilder Nested(int depth) =>
            new()
            {
                Glyphs = [Empty, Code("0 hmoveto -107 callgsubr endchar")],
                GlobalSubroutines =
                [
                    .. Enumerable.Range(1, depth - 1).Select(next => Code($"{next - 107} callgsubr return")),
                    Code("5 hlineto return"),
                ],
            };

        Assert.Equal("M 0 0 L 5 0 Z", Outline(Load(Nested(10)), 1).Text);
        Assert.Throws<LimitExceededException>(() => Outline(Load(Nested(11)), 1));
        Assert.NotNull(Outline(Load(Nested(2), new FontLimits { MaxSubroutineDepth = 2 }), 1).Box);
        Assert.Throws<LimitExceededException>(() => Outline(Load(Nested(3), new FontLimits { MaxSubroutineDepth = 2 }), 1));

        // Five numbers and operators besides the end, and two points.
        var line = new CffBuilder { Glyphs = [Empty, Code("0 0 rmoveto 5 hlineto endchar")] };
        Assert.NotNull(Outline(Load(line, new FontLimits { MaxGlyphWork = 6, MaxPointsPerGlyph = 2 }), 1).Box);
        Assert.Throws<LimitExceededException>(() => Outline(Load(line, new FontLimits { MaxGlyphWork = 5 }), 1));
        Assert.Throws<LimitExceededException>(() => Outline(Load(line, new FontLimits { MaxPointsPerGlyph = 1 }), 1));
    }

    // Ten levels that each call the next one ten times would take 10^10 steps.
    private static CffBuilder Endless(int glyphs, string before) =>
        new()
        {
            Glyphs = [.. Enumerable.Repeat(Code(before + " -107 callgsubr endchar"), glyphs)],
            GlobalSubroutines =
            [
                .. Enumerable
                    .Range(1, 9)
                    .Select(next => Code(string.Join(' ', Enumerable.Repeat($"{next - 107} callgsubr", 10)) + " return")),
                Code("1 drop return"),
            ],
        };

    [Fact]
    public void Calls_that_multiply_stop_at_the_work_limit()
    {
        FontInstance instance = Load(Endless(2, "1 0 hmoveto")).DefaultInstance;

        Assert.Equal(1, instance.GetAdvanceWidth(0));
        Assert.Throws<LimitExceededException>(() => instance.GetOutline(0, new OutlineRecorder(), Token));
        Assert.Throws<LimitExceededException>(() => instance.GetLeftSideBearing(0));
    }

    // A width is read when it is asked for, and all of a font's share what they may cost.
    [Fact]
    public void Widths_that_take_endless_work_leave_the_default_to_the_others()
    {
        var limits = new FontLimits { MaxGlyphWork = 10_000, MaxDecompressedBytes = 1_000_000 };
        CffBuilder font = Endless(200, "");
        font.Glyphs[^1] = Code("7 0 hmoveto endchar");

        Assert.Equal(7, Load(font, limits).DefaultInstance.GetAdvanceWidth(199));
        FontInstance instance = Load(font, limits).DefaultInstance;
        Assert.All(Enumerable.Range(0, 200), glyph => Assert.Equal(0, instance.GetAdvanceWidth((ushort)glyph)));
    }

    [Fact]
    public void A_cancelled_token_stops_the_outline_and_the_load()
    {
        using var source = new CancellationTokenSource();
        byte[] font = Endless(2, "0 hmoveto").Build();
        FontInstance instance = Load(font).DefaultInstance;
        var sink = new OutlineRecorder();
        // The outline's first buffer is asked for at its first point, and the rest of the program then has to notice.
        AllocationHook.Requested = _ => source.Cancel();
        try
        {
            Assert.Throws<OperationCanceledException>(() => instance.GetOutline(0, sink, source.Token));
            using var load = new CancellationTokenSource();
            AllocationHook.Requested = _ => load.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                FontFile.Read(font, new FontReadOptions { Format = FontFormat.Cff }, load.Token)
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Empty(sink.Steps);
    }

    [Fact]
    public void The_vertical_origin_comes_from_the_top_edge_without_VORG()
    {
        var font = new CffBuilder { Glyphs = [Code("0 700 rmoveto 5 hlineto endchar"), Empty, Code("add"), Empty] };
        SfntBuilder tables = font.Wrap()
            .Set("vhea", Header(500, -500, 0, 4))
            .Set("vmtx", Words(1000, 50, 1000, 40, 1000, 30, 1000, 20));
        FontInstance instance = FontFile.Read(tables.Build(), cancellationToken: Token).Faces[0].DefaultInstance;

        Assert.Equal(750, instance.GetVerticalOrigin(0));
        Assert.Equal(40, instance.GetVerticalOrigin(1));
        Assert.Throws<MalformedFileException>(() => instance.GetVerticalOrigin(2));
        Assert.Null(instance.GetVerticalOrigin(4));
        Assert.Null(FontFile.Read(font.Wrap().Build(), cancellationToken: Token).Faces[0].DefaultInstance.GetVerticalOrigin(0));
    }

    [Fact]
    public void A_font_alone_takes_its_side_bearings_from_the_outlines()
    {
        FontInstance instance = Load(new CffBuilder { Glyphs = [Code("-30 hmoveto 50 hlineto endchar"), Empty] }).DefaultInstance;

        Assert.Equal(-30, instance.GetLeftSideBearing(0));
        Assert.Equal(0, instance.GetLeftSideBearing(1));
        Assert.Equal(0, instance.GetLeftSideBearing(2));
        Assert.Null(instance.GetAdvanceHeight(0));
        Assert.Null(instance.GetTopSideBearing(0));
        Assert.Null(instance.GetVerticalOrigin(0));
        Assert.Null(instance.GetOutline(2, new OutlineRecorder(), Token));
    }

    private static FontFace Load(CffBuilder font, FontLimits? limits = null) => Load(font.Build(), limits);

    private static FontFace Load(byte[] font, FontLimits? limits = null) =>
        FontFile.Read(font, new FontReadOptions { Format = FontFormat.Cff, Limits = limits ?? FontLimits.Default }, Token).Faces[
            0
        ];

    private static (string Text, FontBounds? Box) Outline(string program) =>
        Outline(Load(new CffBuilder { Glyphs = [Empty, Code(program)] }), 1);

    private static (string Text, FontBounds? Box) Outline(FontFace face, int glyph)
    {
        var sink = new OutlineRecorder();
        FontBounds? box = face.DefaultInstance.GetOutline((ushort)glyph, sink, Token);
        return (sink.ToString(), box);
    }
}
