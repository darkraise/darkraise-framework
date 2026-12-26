using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// The kern formats HarfBuzz's suites hold no case of (text shaping plan, owner choice 1): OpenType version 0 format 2
/// and Apple version 1 format 3, in synthetic fonts whose expectations are worked out from the tables. Glyphs 1, 2 and 3
/// are A, B and C, 510, 520 and 530 units wide; a pair's kerning goes half to the first glyph's advance and half to the
/// second glyph's advance and offset, as hb_kern_machine_t shares it.
/// </summary>
public sealed class KernTableTests
{
    [Fact]
    public void OpenType_format_2_kerns_by_the_class_matrix()
    {
        // Rows are byte offsets from the subtable (the array at 30, four bytes a row), columns byte offsets in a row.
        byte[] subtable =
        [
            .. Words(0, 38, 0x0201),
            .. Words(4, 14, 22, 30),
            .. Words(1, 2, 30, 34),
            .. Words(2, 2, 0, 2),
            .. Words(-40, -20, -60, 0),
        ];
        ShapingFont font = Font([.. Words(0, 1), .. subtable]);

        Assert.Empty(font.Warnings);
        Assert.Equal([(490f, 0f), (500f, -20f), (530f, 0f)], Shape(font, "ABC"));
        Assert.Equal([(490f, 0f), (490f, -30f)], Shape(font, "BB"));
        Assert.Equal([(520f, 0f), (510f, 0f)], Shape(font, "BA"));
    }

    [Fact]
    public void Apple_format_3_kerns_by_the_compact_classes()
    {
        // Two values (0 and -50), A the only left glyph of class 1 and C the only right one; the pair of classes 1 and 1
        // takes value 1.
        byte[] subtable =
        [
            .. Long(30),
            0x00,
            0x03,
            .. Words(0),
            .. Words(4),
            2,
            2,
            2,
            0,
            .. Words(0, -50),
            0,
            1,
            0,
            0,
            0,
            0,
            0,
            1,
            0,
            0,
            0,
            1,
        ];
        ShapingFont font = Font([.. Long(0x00010000), .. Long(1), .. subtable]);

        Assert.Empty(font.Warnings);
        Assert.Equal([(485f, 0f), (505f, -25f)], Shape(font, "AC"));
        Assert.Equal([(530f, 0f), (510f, 0f)], Shape(font, "CA"));
    }

    [Fact]
    public void A_state_machine_subtable_is_skipped_with_a_warning()
    {
        byte[] machine = [.. Long(12), 0x00, 0x01, .. Words(0), .. Words(0, 0)];
        ShapingFont font = Font([.. Long(0x00010000), .. Long(1), .. machine]);

        Assert.Contains(font.Warnings, warning => warning.Table == "kern" && warning.Reason.Contains("format 1"));
        Assert.Equal([(510f, 0f), (530f, 0f)], Shape(font, "AC"));
    }

    [Fact]
    public void A_subtable_longer_than_the_table_drops_it()
    {
        ShapingFont font = Font([.. Words(0, 1), .. Words(0, 400, 0x0001)]);

        Assert.Contains(font.Warnings, warning => warning.Table == "kern");
        Assert.Equal([(510f, 0f), (530f, 0f)], Shape(font, "AC"));
    }

    [Fact]
    public void A_cross_stream_subtable_is_skipped_with_a_warning()
    {
        ShapingFont font = Font([.. Words(0, 1), .. Words(0, 20, 0x0005), .. Words(1, 0, 0, 0), .. Words(1, 3, -100)]);

        Assert.Contains(font.Warnings, warning => warning.Table == "kern");
        Assert.Equal([(510f, 0f), (530f, 0f)], Shape(font, "AC"));
    }

    [Fact]
    public void A_font_with_only_morx_and_kerx_shapes_as_without_them()
    {
        byte[] junk = [.. Words(2, 0), .. Long(1), .. Words(0xFFFF, 0xFFFF)];

        ShapingFont font = Font(null, ("morx", junk), ("kerx", junk));

        Assert.Empty(font.Warnings);
        Assert.Equal(Shape(Font(null), "ABC"), Shape(font, "ABC"));
    }

    [Fact]
    public void A_GPOS_kern_feature_takes_precedence_over_the_kern_table()
    {
        byte[] kern = [.. Words(0, 1), .. Words(0, 20, 0x0001), .. Words(1, 0, 0, 0), .. Words(1, 3, -100)];
        byte[] gpos = Table([("kern", [0])], new Lookup(3, 0, Cursive(99, 0, 0)));

        Assert.Equal([(460f, 0f), (480f, -50f)], Shape(Font(kern), "AC"));
        Assert.Equal([(510f, 0f), (530f, 0f)], Shape(Font(kern, ("GPOS", gpos)), "AC"));
    }

    private static ShapingFont Font(byte[]? kern, params (string Tag, byte[] Data)[] tables)
    {
        // A Mac Roman cmap mapping A, B and C to glyphs 1, 2 and 3.
        var roman = new byte[256];
        roman['A'] = 1;
        roman['B'] = 2;
        roman['C'] = 3;
        SfntBuilder builder = new SfntBuilder().Glyphs([], [], [], []).Set("cmap", Cmap((1, 0, [.. Words(0, 262, 0), .. roman])));
        if (kern is not null)
        {
            builder.Set("kern", kern);
        }

        foreach ((string tag, byte[] data) in tables)
        {
            builder.Set(tag, data);
        }

        byte[] font = builder.Build();
        return ShapingFont.Create(FontFile.Load(font).Faces[0].DefaultInstance);
    }

    private static (float Advance, float Offset)[] Shape(ShapingFont font, string text)
    {
        GlyphRun run = TextShaper.Shape(
            font,
            text,
            0,
            text.Length,
            new ShapingOptions { Direction = ShapingDirection.LeftToRight, Script = UnicodeScript.Latin }
        );
        return [.. run.Glyphs.ToArray().Select(glyph => (glyph.XAdvance, glyph.XOffset))];
    }
}
