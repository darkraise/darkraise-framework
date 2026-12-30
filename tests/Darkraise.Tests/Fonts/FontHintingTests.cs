using System.Globalization;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.TrueType;
using Darkraise.Text.Fonts.TrueType.Hinting;
using Xunit;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary><see cref="HintedFont"/> against FreeType's points (<c>tools/graphics/hinting_reference.py</c>).</summary>
public sealed class FontHintingTests
{
    // Four corners in font units, 1,000 to the em.
    private static readonly byte[] Square = Simple([3], (100, 0, true), (600, 0, true), (600, 480, true), (100, 480, true));

    // MDAP[round] of point 2, whose freedom is up and down.
    private static readonly byte[] MoveTop = [0x00, 0xB0, 2, 0x2F];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<int> Runs => [.. Enumerable.Range(0, File.ReadAllLines(Reference("runs.txt")).Length)];

    [Theory]
    [MemberData(nameof(Runs))]
    public void Every_point_is_freetypes(int run)
    {
        string[] f = File.ReadAllLines(Reference("runs.txt"))[run].Split(' ');
        string path = f[0].Contains('/', StringComparison.Ordinal)
            ? $"conformance/fonts/cases/{f[0]}"
            : $"graphics/hinting/{f[0]}";
        FontFace face = FontFile.Load(File.ReadAllBytes(VerificationAssets.Path(path)), cancellationToken: Token).Faces[0];
        FontVariation[] variations =
            f[2] == "-"
                ? []
                :
                [
                    .. f[2]
                        .Split(',')
                        .Select(axis => new FontVariation(axis[..4], float.Parse(axis[5..], CultureInfo.InvariantCulture))),
                ];
        FontInstance font = variations.Length == 0 ? face.DefaultInstance : face.CreateInstance(variations);

        HintedFont hinted = font.Hint(int.Parse(f[1], CultureInfo.InvariantCulture) / 64.0, Token)!;

        string[] expected = Expected(run);
        string[] actual =
        [
            .. expected.Select(line =>
            {
                ushort id = ushort.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
                return Describe(id, hinted.Load(id, Token));
            }),
        ];
        Assert.NotEmpty(expected);
        if (face.Axes.Count == 0 || variations.Length == 0)
        {
            Assert.Equal(expected, actual);
            return;
        }

        // FreeType adds up a point's variations in 65,536ths, so a tie may be rounded the other way.
        int[] wanted = [.. expected.SelectMany(Numbers)],
            found = [.. actual.SelectMany(Numbers)];
        Assert.Equal(wanted.Length, found.Length);
        int[] off = [.. wanted.Zip(found, (a, b) => Math.Abs(a - b)).Where(value => value != 0)];
        Assert.True(
            off.All(value => value == 1) && off.Length <= 2,
            $"{off.Length} numbers differ, by up to {off.Append(0).Max()}"
        );
    }

    [Fact]
    public void A_glyph_is_the_same_whatever_was_hinted_before_it()
    {
        FontInstance font = FontFile
            .Load(File.ReadAllBytes(Reference("programs-native.ttf")), cancellationToken: Token)
            .Faces[0]
            .DefaultInstance;
        HintedFont used = font.Hint(13, Token)!;
        int[] ids = [.. Enumerable.Range(0, font.Face.GlyphCount)];

        string[] alone = [.. ids.Select(id => One(font.Hint(13, Token)!, id))];

        Assert.Equal(alone, ids.Select(id => One(used, id)));
        Assert.Equal(alone.Reverse(), ids.Reverse().Select(id => One(used, id)));

        static string One(HintedFont hinted, int id) => Describe((ushort)id, hinted.Load((ushort)id, Token));
    }

    [Fact]
    public void A_program_moves_a_glyph_to_the_pixels_and_its_width_stays()
    {
        FontInstance font = Font(MoveTop);
        HintedFont hinted = font.Hint(10, Token)!;
        var recorder = new OutlineRecorder();

        FontBounds? box = hinted.GetOutline(1, recorder, Token);

        // The top of the square lies at 4.8 pixels, and only its right corner is moved.
        Assert.Equal("M 1 0 L 6 0 L 6 5 L 1 4.796875 Z", recorder.ToString());
        Assert.Equal(new FontBounds(1, 0, 6, 5), box);
        Assert.Equal(5.09375f, hinted.GetAdvanceWidth(1, Token));
        Assert.Equal(font, hinted.Font);
        Assert.Equal(10, hinted.Size);
        Assert.Null(hinted.GetOutline(0, recorder, Token));
        Assert.Null(hinted.GetOutline(9, recorder, Token));
        Assert.Equal(0, hinted.GetAdvanceWidth(9, Token));
    }

    // What fails in a glyph's program ends it there, and the glyph keeps what was done to it.
    [Theory]
    [InlineData("2F", "nothing on the stack")]
    [InlineData("B0052B", "no such function")]
    [InlineData("B0002B", "a function that calls itself")]
    [InlineData("B8", "a push past the end")]
    [InlineData("A5", "no such instruction")]
    [InlineData("58", "an open branch")]
    [InlineData("B0FF2F", "no such point")]
    [InlineData("B9FFFF7FFF42", "a store past the last one")]
    [InlineData("B9FFFF7FFF44", "a control value past the last one")]
    [InlineData("B0001C", "a jump to itself")]
    [InlineData("B8800017", "a loop of less than one")]
    [InlineData("B1000062", "a division by zero")]
    public void A_glyph_with_a_wrong_program_is_still_drawn(string program, string why)
    {
        HintedFont hinted = Font([.. MoveTop, .. Convert.FromHexString(program)]).Hint(10, Token)!;
        var recorder = new OutlineRecorder();

        hinted.GetOutline(1, recorder, Token);

        Assert.True(recorder.ToString() == "M 1 0 L 6 0 L 6 5 L 1 4.796875 Z", $"{why}: {recorder}");
    }

    [Fact]
    public void A_program_that_never_ends_is_stopped()
    {
        // PUSHW -3, JMPR.
        byte[] endless = [0xB8, 0xFF, 0xFD, 0x1C];
        FontInstance font = Font([.. MoveTop, .. endless]);
        HintedFont hinted = font.Hint(10, Token)!;
        var recorder = new OutlineRecorder();

        hinted.GetOutline(1, recorder, Token);

        Assert.Equal("M 1 0 L 6 0 L 6 5 L 1 4.796875 Z", recorder.ToString());
        Assert.Null(Font(MoveTop, prepare: endless).Hint(10, Token));
        Assert.Null(Font(MoveTop, font: endless).Hint(10, Token));
        Assert.Throws<OperationCanceledException>(() => font.Hint(10, new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => hinted.GetOutline(1, recorder, new CancellationToken(true)));
    }

    [Fact]
    public void A_program_past_the_fonts_limit_is_refused()
    {
        byte[] endless = [0xB8, 0xFF, 0xFD, 0x1C];
        var limits = new FontLimits { MaxGlyphWork = 100 };
        FontInstance font = Font(endless, limits: limits);
        HintedFont hinted = font.Hint(10, Token)!;
        var recorder = new OutlineRecorder();

        Assert.Throws<ImageLimitExceededException>(() => hinted.GetOutline(1, recorder, Token));
        Assert.Equal("", recorder.ToString());
        Assert.NotNull(font.GetOutline(1, recorder, Token));
        Assert.Throws<ImageLimitExceededException>(() => Font(MoveTop, prepare: endless, limits: limits).Hint(10, Token));
    }

    // Contours may end at the same point, so that few points have many of them.
    [Fact]
    public void Contours_without_points_count_as_work()
    {
        const int Contours = 30_000;
        byte[] program = [.. Enumerable.Repeat((byte)0x30, 1_000)];
        byte[] glyph = [.. Words(Contours, 0, 0, 0, 0), .. new byte[2 * Contours], .. Words(program.Length), .. program, 0x31];
        HintedFont hinted = Load(glyph).Hint(10, Token)!;

        Assert.Throws<ImageLimitExceededException>(() => hinted.GetOutline(1, new OutlineRecorder(), Token));
    }

    [Fact]
    public void An_instruction_a_font_defines_finds_nothing_of_the_glyph_before()
    {
        // The glyph leaves 77 on the stack's first place, calls instruction 0x92 and puts its top at what that left there.
        byte[] program = [0x00, 0xB0, 77, 0x21, 0x92, 0xB0, 2, 0x23, 0x48];
        HintedFont hinted = Font(program, font: [0xB0, 0x92, 0x89, 0x2D]).Hint(10, Token)!;
        var recorder = new OutlineRecorder();

        hinted.GetOutline(1, recorder, Token);

        Assert.Equal("M 1 0 L 6 0 L 6 0 L 1 4.796875 Z", recorder.ToString());
    }

    [Fact]
    public void A_font_that_knows_whole_sizes_alone_says_which_it_took()
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path("conformance/fonts/cases/small/roboto-flex-small.ttf"));
        FontInstance font = FontFile.Load(file, cancellationToken: Token).Faces[0].DefaultInstance;

        Assert.Equal(14, font.Hint(13.5, Token)!.Size);
        Assert.Equal(13.5, Font(MoveTop).Hint(13.5, Token)!.Size);
    }

    [Fact]
    public void A_font_without_sound_programs_is_not_hinted()
    {
        Assert.Null(Font(MoveTop, font: [0xA5]).Hint(10, Token));
        Assert.Null(Font(MoveTop, prepare: [0xA5]).Hint(10, Token));

        // INSTCTRL: from here on no glyph is hinted.
        Assert.Null(Font(MoveTop, prepare: [0xB1, 1, 1, 0x8E]).Hint(10, Token));
        byte[] postScript = File.ReadAllBytes(VerificationAssets.Path("conformance/fonts/cases/small/noto-sans-small.otf"));
        Assert.Null(FontFile.Load(postScript, cancellationToken: Token).Faces[0].DefaultInstance.Hint(10, Token));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.49)]
    [InlineData(2049)]
    [InlineData(double.NaN)]
    public void A_size_out_of_range_is_refused(double size) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Font(MoveTop).Hint(size, Token));

    // Glyph 1 is the square with a program; function 0 calls itself.
    internal static FontInstance Font(byte[] program, byte[]? font = null, byte[]? prepare = null, FontLimits? limits = null)
    {
        const int Header = 12;
        byte[] glyph = [.. Square[..Header], .. Words(program.Length), .. program, .. Square[(Header + 2)..]];
        return Load(glyph, font, prepare, limits);
    }

    internal static FontInstance Load(byte[] glyph, byte[]? font = null, byte[]? prepare = null, FontLimits? limits = null)
    {
        byte[] file = new SfntBuilder()
            .Glyphs([], glyph)
            .Set("maxp", Words(1, 0, 2, 4, 1, 0, 0, 2, 4, 4, 4, 1, 16, 64, 0, 0))
            .Set("fpgm", font ?? [0xB0, 0, 0x2C, 0xB0, 0, 0x2B, 0x2D])
            .Set("prep", prepare ?? [])
            .Set("cvt ", Words(100, 200))
            .Build();
        FontLoadOptions options = limits is null ? new() : new() { Limits = limits };
        return FontFile.Load(file, options, Token).Faces[0].DefaultInstance;
    }

    private static string Describe(ushort id, HintedGlyph glyph)
    {
        // FreeType's advance is in whole pixels.
        int advance = ((int)(glyph.Advance * 64) + 32) & -64;
        var text = new StringBuilder(string.Create(CultureInfo.InvariantCulture, $"G {id} {advance} {glyph.Points.Length}"));
        foreach (TrueTypePoint point in glyph.Points)
        {
            text.Append(
                CultureInfo.InvariantCulture,
                $" {(int)(point.X * 64)},{(int)(point.Y * 64)},{(point.IsOnCurve ? 1 : 0)}"
            );
        }

        text.Append(" |");
        foreach (int end in glyph.Ends)
        {
            text.Append(CultureInfo.InvariantCulture, $" {end}");
        }

        return text.ToString();
    }

    private static IEnumerable<int> Numbers(string line) =>
        line.Split(' ', ',')
            .Where(part => part is not ("G" or "|"))
            .Select(part => int.Parse(part, CultureInfo.InvariantCulture));

    private static string[] Expected(int run)
    {
        using var reader = new StreamReader(
            new GZipStream(File.OpenRead(Reference("glyphs.txt.gz")), CompressionMode.Decompress)
        );
        var lines = new List<string>();
        int at = -1;
        while (at <= run && reader.ReadLine() is { } line)
        {
            if (line[0] == 'F')
            {
                at++;
            }
            else if (at == run)
            {
                lines.Add(line);
            }
        }

        return [.. lines];
    }

    private static string Reference(string file) => VerificationAssets.Path($"graphics/hinting/{file}");
}
