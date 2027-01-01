using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Xunit;
using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.VariationBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

/// <summary>
/// Damaged fonts (shaping plan D11): a table cut anywhere is left out or repaired when the font is created, never thrown
/// from there, and shaping over it throws only <see cref="LimitExceededException"/> or
/// <see cref="MalformedFileException"/>; a glyph whose metric cannot be read fails the call with the latter.
/// </summary>
public sealed class ShapingMalformedTests
{
    private static readonly byte[] Square = Simple([3], (0, 0, true), (100, 0, true), (100, 100, true), (0, 100, true));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string> Tables() => ["GSUB", "GPOS", "GDEF"];

    [Theory]
    [MemberData(nameof(Tables))]
    public void A_table_cut_at_any_length_shapes_or_fails_as_documented(string tag)
    {
        byte[] whole = Whole(tag);
        for (int length = 0; length <= whole.Length; length++)
        {
            ShapingFont font = LineFonts.Create([(0x61, 0x63, 500)], null, (tag, whole[..length]));
            try
            {
                ShapingLimitsTests.Shape(font, "abcabc");
                ShapingLimitsTests.Shape(font, "cba", new ShapingOptions { Direction = ShapingDirection.RightToLeft });
            }
            catch (FileFormatException error) when (error is LimitExceededException or MalformedFileException) { }
        }
    }

    [Fact]
    public void Random_bytes_as_layout_tables_are_left_out_or_shaped()
    {
        var random = new Random(1);
        for (int i = 0; i < 200; i++)
        {
            byte[] noise = new byte[random.Next(2, 400)];
            random.NextBytes(noise);
            noise[0] = 0;
            noise[1] = 1;
            ShapingFont font = LineFonts.Create([(0x61, 0x63, 500)], null, ("GSUB", noise), ("GPOS", noise), ("GDEF", noise));
            try
            {
                ShapingLimitsTests.Shape(font, "abcabc");
            }
            catch (FileFormatException error) when (error is LimitExceededException or MalformedFileException) { }
        }
    }

    // Away from the default the advance comes from the outline's phantom points, which a cut glyph does not hold.
    [Fact]
    public void A_damaged_variable_glyph_s_advance_fails_the_call()
    {
        byte[] variations = Variations(new GlyphVariation([1], Points(4, 5), Deltas((0, 0), (40, 0))));
        byte[] font = new SfntBuilder()
            .Glyphs([], Square[..^3])
            .Set("cmap", Cmap((3, 10, Groups(12, (0x61, 0x61, 1)))))
            .Set("fvar", Fvar(("wght", 100, 400, 900)))
            .Set("gvar", Gvar(1, [], [], variations))
            .Build();
        FontFace face = FontFile.Read(font, cancellationToken: Token).Faces[0];

        Assert.Single(
            ShapingLimitsTests.Shape(ShapingFont.Create(face.DefaultInstance, cancellationToken: Token), "a").Glyphs.ToArray()
        );
        ShapingFont heavy = ShapingFont.Create(face.CreateInstance(new FontVariation("wght", 900)), cancellationToken: Token);
        Assert.Throws<MalformedFileException>(() => ShapingLimitsTests.Shape(heavy, "a"));
    }

    // With vmtx and TrueType outlines, and no VORG, the origin is the glyph's top phantom point.
    [Fact]
    public void A_damaged_glyph_s_vertical_origin_without_VORG_fails_the_call()
    {
        byte[] font = new SfntBuilder()
            .Glyphs([], [0, 1, 0, 0, 0, 0])
            .Set("cmap", Cmap((3, 10, Groups(12, (0x61, 0x61, 1)))))
            .Set("vhea", Header(500, -500, 0, 2))
            .Set("vmtx", Words(1_000, 680, 1_000, 680))
            .Build();
        ShapingFont shaping = ShapingFont.Create(
            FontFile.Read(font, cancellationToken: Token).Faces[0].DefaultInstance,
            cancellationToken: Token
        );

        Assert.Single(ShapingLimitsTests.Shape(shaping, "a").Glyphs.ToArray());
        Assert.Throws<MalformedFileException>(() =>
            ShapingLimitsTests.Shape(shaping, "a", new ShapingOptions { Direction = ShapingDirection.TopToBottom })
        );
    }

    // Tables of most lookup types over glyphs 1 to 3, so that a cut reaches each kind of structure.
    private static byte[] Whole(string tag) =>
        tag switch
        {
            "GSUB" => Table(
                [("ccmp", [0]), ("liga", [2])],
                new Lookup(5, 0, Context(1, 2, (0, 1), (1, 3))),
                new Lookup(1, 0, Single((1, 2), (2, 3))),
                new Lookup(2, 0, Multiple((3, [1, 2]))),
                new Lookup(1, 0, Single((3, 1)))
            ),
            "GPOS" => Table(
                [("curs", [0, 1]), ("kern", [2])],
                new Lookup(3, 0, Cursive(1, 500, 10)),
                new Lookup(3, 1, Cursive(2, 300, -10)),
                new Lookup(7, 0, Context(3, 1, (0, 0)))
            ),
            _ => ShapingLimitsTests.Gdef(4),
        };
}
