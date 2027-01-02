using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Cff;
using Darkraise.Text.Fonts.Subsetting;
using Xunit;
using static Darkraise.Tests.Fonts.CffBuilder;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

public sealed class FontSubsetterTests
{
    private static readonly byte[] Empty = Code("endchar");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Glyphs_are_numbered_in_the_order_asked_with_their_parts_at_the_end()
    {
        byte[] whole = Composite(0, Part(2, 1, 0, 0), Part(2, 3, 5, 0));
        FontInstance font = Load(new SfntBuilder().Glyphs([], Square(10), whole, Square(30), Square(40)));

        FontSubset subset = FontSubsetter.Create(font, [4, 2, 4, 0], Token);

        Assert.Equal([0, 4, 2, 1, 3], subset.Glyphs);
        Assert.True(subset.TryGetGlyph(2, out ushort id));
        Assert.Equal(2, id);
        Assert.False(subset.TryGetGlyph(5, out _));
        FontInstance read = FontFile.Read(subset.Data).Faces[0].DefaultInstance;
        Assert.Equal(Outline(font, 2), Outline(read, 2));
        Assert.Equal(Outline(font, 4), Outline(read, 1));
        Assert.Equal([500, 540, 520, 510, 530], Enumerable.Range(0, 5).Select(glyph => read.GetAdvanceWidth((ushort)glyph)));
    }

    [Fact]
    public void Instructions_and_the_strings_of_the_makers_stay_and_the_rest_goes()
    {
        SfntBuilder builder = new SfntBuilder()
            .Glyphs([], Square(10))
            .Set("fpgm", [1, 2, 3])
            .Set("GSUB", [1, 2, 3])
            .Set("post", Post(0x30000))
            .Set(
                "name",
                Names(
                    (3, 1, 0x409, 0, Utf16("Copyright")),
                    (3, 1, 0x409, 19, Utf16("Sample")),
                    (1, 0, 0, 0, "Copyright"u8.ToArray())
                )
            );

        FontFace face = FontFile.Read(FontSubsetter.Create(Load(builder), [1], Token).Data).Faces[0];

        Assert.True(face.TryGetTable("fpgm", out ReadOnlyMemory<byte> program));
        Assert.Equal([1, 2, 3], program.ToArray());
        Assert.False(face.TryGetTable("GSUB", out _));
        Assert.False(face.TryGetTable("cmap", out _));
        Assert.True(face.TryGetTable("name", out ReadOnlyMemory<byte> names));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16BigEndian(names.Span[2..]));
        Assert.Equal("Copyright", Encoding.BigEndianUnicode.GetString(names.Span[18..]));
        Assert.True(face.TryGetTable("head", out ReadOnlyMemory<byte> head));
        Assert.Equal(54, head.Length);
    }

    // The checksum of the whole file with the adjustment in it is a fixed number.
    [Fact]
    public void The_file_s_checksum_is_right()
    {
        ReadOnlySpan<byte> file = FontSubsetter.Create(Load(new SfntBuilder().Glyphs([], Square(10))), [1], Token).Data.Span;

        uint sum = 0;
        for (; file.Length > 0; file = file[4..])
            sum += BinaryPrimitives.ReadUInt32BigEndian(file);

        Assert.Equal(0xB1B0AFBA, sum);
    }

    [Fact]
    public void Subroutines_are_put_in_and_hints_stay()
    {
        var builder = new CffBuilder
        {
            Name = "Subset",
            Glyphs =
            [
                Empty,
                Code("200 1 2 1 2 hstemhm 1 2 1 2 1 2 1 2 1 2 1 2 1 2 -107 callsubr 10 hmoveto 5 -106 callsubr"),
                Empty,
            ],
            Subroutines = [Code("hintmask #FF80 return"), Code("hlineto -107 callgsubr"), Code("return")],
            GlobalSubroutines = [Code("6 vlineto endchar")],
            Private = Code("1 2 #06 600 #14 700 #15"),
            Strings = ["Notice of the makers"],
            Top = Code("391 #01"),
        };
        FontInstance font = LoadCff(builder.Build());

        FontSubset subset = FontSubsetter.Create(font, [1], Token);

        CffFont read = ((CffFace)LoadCff(subset.Data.ToArray()).Face.Data).Font;
        Assert.Equal(
            Code("200 1 2 1 2 hstemhm 1 2 1 2 1 2 1 2 1 2 1 2 1 2 hintmask #FF80 10 hmoveto 5 hlineto 6 vlineto endchar"),
            read.CharStrings[1].ToArray()
        );
        Assert.Equal(0, read.GlobalSubroutines.Count);
        Assert.Equal(0, read.Parts[0].Subroutines.Count);
        // The place of the subroutines is gone from the private dictionary, and the hint zones are not.
        Assert.Equal(Code("1 2 #06 600 #14 700 #15"), read.GetPrivateDict(read.Parts[0].Dict).ToArray());
        Assert.Equal("Subset", Encoding.ASCII.GetString(read.GetNameBytes()));
        Assert.Equal("Notice of the makers", read.GetString(read.Top.Notice));
        Assert.True(read.Top.IsCidKeyed);
        Assert.Equal(900, font.GetAdvanceWidth(1));
        Assert.Equal(900, LoadCff(subset.Data.ToArray()).GetAdvanceWidth(1));
    }

    // Each selects its own private dictionary and matrix; the second one is not needed.
    [Fact]
    public void The_dictionaries_a_subset_uses_go_with_it()
    {
        byte[] program = Code("0 hmoveto 100 hlineto 100 vlineto endchar");
        var builder = new CffBuilder
        {
            Glyphs = [program, program, program, program],
            Top = [.. Code("391 392 0"), 12, 30],
            Strings = ["Adobe", "Identity"],
            Charset = [2, .. Words(1, 2)],
            Parts =
            [
                (Matrix("0.001", "0", "0", "0.001", "0", "0"), []),
                (Matrix("0.004", "0", "0", "0.004", "0", "0"), []),
                (Matrix("0.002", "0", "0", "0.002", "0", "0"), []),
            ],
            Selection = [0, 0, 1, 2, 0],
        };
        FontInstance font = LoadCff(builder.Build());

        FontInstance read = LoadCff(FontSubsetter.Create(font, [2, 3], Token).Data.ToArray());

        Assert.Equal(2, ((CffFace)read.Face.Data).Font.Parts.Length);
        Assert.Equal(Outline(font, 0), Outline(read, 0));
        Assert.Equal(Outline(font, 2), Outline(read, 1));
        Assert.Equal(Outline(font, 3), Outline(read, 2));
        Assert.NotEqual(Outline(read, 1), Outline(read, 2));
    }

    [Fact]
    public void A_program_that_calculates_becomes_its_outline()
    {
        var builder = new CffBuilder
        {
            Glyphs = [Empty, Code("0 hmoveto 5 3 mul 1.5 rlineto 700 -2000 rlineto 1 2 3 4 5 6 rrcurveto endchar")],
        };

        FontInstance read = LoadCff(FontSubsetter.Create(LoadCff(builder.Build()), [1], Token).Data.ToArray());

        Assert.Equal("M 0 0 L 15 1.5 L 715 -1998.5 C 716 -1996.5 719 -1992.5 724 -1986.5 Z", Outline(read, 1));
    }

    [Fact]
    public void A_glyph_the_font_lacks_is_refused()
    {
        FontInstance font = Load(new SfntBuilder().Glyphs([], Square(10)));

        Assert.Throws<ArgumentOutOfRangeException>(() => FontSubsetter.Create(font, [2], Token));
    }

    [Fact]
    public void A_font_without_outlines_is_refused()
    {
        FontInstance font = Load(new SfntBuilder().Remove("glyf").Remove("loca"));

        Assert.Throws<UnsupportedFormatException>(() => FontSubsetter.Create(font, [], Token));
    }

    [Fact]
    public void A_glyph_without_metrics_stays_where_it_is()
    {
        byte[] square = Simple([3], (100, 0, true), (100, 10, true), (110, 10, true), (110, 0, true));
        foreach (string table in (string[])["hhea", "hmtx"])
        {
            FontInstance font = Load(new SfntBuilder().Glyphs([], square).Remove(table));

            FontSubset subset = FontSubsetter.Create(font, [1], Token);

            ushort place = (ushort)subset.Glyphs.ToList().IndexOf(1);
            Assert.Equal(Outline(font, 1), Outline(Load(subset.Data), place));
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(9)]
    public void A_glyph_cut_short_without_metrics_is_put_in(int length)
    {
        FontInstance font = Load(new SfntBuilder().Glyphs([], new byte[length]).Remove("hmtx"));

        FontSubset subset = FontSubsetter.Create(font, [1], Token);

        Assert.Contains((ushort)1, subset.Glyphs);
    }

    [Fact]
    public void A_damaged_glyph_is_named()
    {
        FontInstance missing = Load(new SfntBuilder().Glyphs([], Composite(0, Part(2, 9, 0, 0)))),
            cut = Load(new SfntBuilder().Glyphs([], Composite(0, Part(2, 0, 0, 0))[..12]));

        string first = Assert.Throws<MalformedFileException>(() => FontSubsetter.Create(missing, [1], Token)).Message,
            second = Assert.Throws<MalformedFileException>(() => FontSubsetter.Create(cut, [1], Token)).Message;

        Assert.Contains("Glyph 1", first);
        Assert.Contains("Glyph 1", second);
    }

    // Each subroutine calls the next one eight times.
    [Fact]
    public void Subroutines_that_multiply_are_refused()
    {
        byte[][] subroutines =
        [
            .. Enumerable.Range(0, 9).Select(i => Code(string.Concat(Enumerable.Repeat($"{i + 1 - 107} callsubr ", 8)))),
            Code("1 hlineto"),
        ];
        var builder = new CffBuilder { Glyphs = [Empty, Code("0 hmoveto -107 callsubr endchar")], Subroutines = subroutines };

        Assert.Throws<LimitExceededException>(() => FontSubsetter.Create(LoadCff(builder.Build()), [1], Token));
    }

    // Every glyph runs the same subroutine, which writes nothing and stays under the limit of one glyph.
    [Fact]
    public void The_work_of_all_glyphs_together_is_limited()
    {
        byte[] idle = Code(string.Concat(Enumerable.Repeat("-106 callsubr ", 4_000)));
        byte[] glyph = Code(string.Concat(Enumerable.Repeat("-107 callsubr ", 50)));
        var builder = new CffBuilder { Glyphs = [.. Enumerable.Repeat(glyph, 2_000)], Subroutines = [idle, Code("return")] };
        FontInstance font = Load(builder.Wrap());
        ushort[] glyphs = [.. Enumerable.Range(0, 2_000).Select(id => (ushort)id)];

        Assert.Equal(2, FontSubsetter.Create(font, [1], Token).Glyphs.Count);
        Assert.Throws<LimitExceededException>(() => FontSubsetter.Create(font, glyphs, Token));
    }

    [Fact]
    public void A_glyph_can_be_composed_of_others_or_of_none()
    {
        FontInstance font = Load(new SfntBuilder().Glyphs([], Square(10), Square(30)));

        FontInstance read = Compose(font, FontSubsetFormat.TrueType, out FontSubset subset);

        Assert.Equal([0, 2, 0, 0, 1], subset.Glyphs);
        Assert.Equal(700, read.GetAdvanceWidth(2));
        Assert.Equal("M 5 -7 L 5 23 L 35 23 L 35 -7 Z M -4 100 L -4 110 L 6 110 L 6 100 Z", Outline(read, 2));
        Assert.Equal(250, read.GetAdvanceWidth(3));
        Assert.Equal("", Outline(read, 3));
        Assert.Equal(Outline(font, 2), Outline(read, 1));
    }

    [Fact]
    public void A_composed_glyph_of_a_variable_font_is_written_from_the_outlines()
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path("conformance/fonts/cases/small/roboto-flex-small.ttf"));
        FontFace face = FontFile.Read(file).Faces[0];
        FontInstance font = face.CreateInstance([new FontVariation(face.Axes[0].Tag, face.Axes[0].Maximum)]);

        FontInstance read = Compose(font, FontSubsetFormat.TrueType, out _);

        string[] parts = [Outline(read, 1), Outline(read, 2)];
        Assert.True(parts[1].Length > parts[0].Length);
        Assert.Equal(700, read.GetAdvanceWidth(2));
        Assert.Equal("", Outline(read, 3));
    }

    [Fact]
    public void A_composed_glyph_of_a_postscript_font_stands_beside_those_that_are_copied()
    {
        var builder = new CffBuilder
        {
            Glyphs = [Empty, Code("10 hmoveto 5 hlineto 6 vlineto endchar"), Code("20 hmoveto 7 hlineto 8 vlineto endchar")],
            Private = Code("600 #14 700 #15"),
        };
        FontInstance font = LoadCff(builder.Build());

        FontInstance read = Compose(font, FontSubsetFormat.Cff, out _);

        Assert.Equal(Outline(font, 2), Outline(read, 1));
        Assert.Equal(font.GetAdvanceWidth(2), read.GetAdvanceWidth(1));
        Assert.Equal("M 25 -7 L 32 -7 L 32 1 Z M 6 100 L 11 100 L 11 106 Z", Outline(read, 2));
        Assert.Equal(700, read.GetAdvanceWidth(2));
        Assert.Equal("", Outline(read, 3));
        Assert.Equal(250, read.GetAdvanceWidth(3));
    }

    // Glyph 2, one of 2 and 1 moved, and a blank.
    private static FontInstance Compose(FontInstance font, FontSubsetFormat format, out FontSubset subset)
    {
        var composed = new Dictionary<int, ComposedGlyph>
        {
            [1] = new(700, [new GlyphPart(2, 5, -7), new GlyphPart(1, -4, 100)]),
            [2] = new(250, []),
        };
        subset = FontSubsetter.Create(font, [2, 0, 0], composed, Token);
        Assert.Equal(format, subset.Format);
        return format == FontSubsetFormat.Cff ? LoadCff(subset.Data.ToArray()) : Load(subset.Data);
    }

    private static byte[] Square(int size) => Simple([3], (0, 0, true), (0, size, true), (size, size, true), (size, 0, true));

    private static FontInstance Load(ReadOnlyMemory<byte> file) => FontFile.Read(file).Faces[0].DefaultInstance;

    private static FontInstance Load(SfntBuilder builder) => FontFile.Read(builder.Build()).Faces[0].DefaultInstance;

    private static FontInstance LoadCff(byte[] font) =>
        FontFile.Read(font, new FontReadOptions { Format = FontFormat.Cff }).Faces[0].DefaultInstance;

    private static string Outline(FontInstance font, ushort glyph)
    {
        var outline = new OutlineRecorder();
        font.GetOutline(glyph, outline, Token);
        return outline.ToString();
    }
}
