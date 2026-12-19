using static Darkraise.Tests.Fonts.GlyphBuilder;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Fonts.VariationBuilder;

namespace Darkraise.Tests.Fonts;

// The fonts of at most 1 MiB that cost the most to read under the limits of the fuzz targets: 256 glyphs that each take
// nearly the 100,000 steps allowed.
internal static class FontPeakInputs
{
    private const int Glyphs = 256;

    // Every run of a PostScript glyph: 24 contours of one point, in 48 steps. Contours cost more than lines and curves.
    private static string Contours => Repeat(24, "1 hmoveto");

    // The costliest of all. Nothing states how the metrics vary, so each is measured on the outline, and the maps hold
    // every code in ranges that a lookup has to search.
    public static byte[] VariableCff2() =>
        new Cff2Builder
        {
            Glyphs = [.. Enumerable.Repeat(CffBuilder.Code($"0 hmoveto {Repeat(50, "-107 callgsubr")}"), Glyphs)],
            GlobalSubroutines = [CffBuilder.Code(Repeat(40, Contours))],
            Store = Store(
                [
                    [(0, 1, 1)],
                ],
                (
                    [0],
                    1,
                    false,
                    [
                        [0],
                    ]
                )
            ),
        }
            .Wrap()
            .Set("fvar", Fvar(("wght", 100, 400, 900)))
            .Set("vhea", Header(500, -500, 0, 1))
            .Set("vmtx", Words([1_000, .. new int[Glyphs]]))
            .Set("cmap", Maps(4_000))
            .Build();

    // A point costs two steps, and then the variation passes the limit on the way.
    public static byte[] VariableTrueType() => VariableTrueTypeFont().Build();

    public static SfntBuilder VariableTrueTypeFont()
    {
        const int points = 49_990;
        byte[] zeros = [.. Enumerable.Repeat((byte)0xBF, (points + 4) / 64), (byte)(0x80 | (((points + 4) % 64) - 1))];
        byte[] variation = Variations(new GlyphVariation([1], AllPoints, [.. zeros, .. zeros]));
        return new SfntBuilder()
            .Glyphs([.. Enumerable.Repeat(Repeated(points), Glyphs)])
            .Set("fvar", Fvar(("wght", 100, 400, 900)))
            .Set("gvar", Gvar(1, [], isLong: true, [.. Enumerable.Repeat(variation, Glyphs)]));
    }

    // The glyphs past the 256 draw nothing and keep the load busy, which runs each program up to its width.
    public static byte[] Cff() =>
        new CffBuilder
        {
            Glyphs =
            [
                .. Enumerable.Repeat(CffBuilder.Code($"0 hmoveto {Repeat(50, "-107 callgsubr")} endchar"), Glyphs),
                .. Enumerable.Repeat(CffBuilder.Code($"{Repeat(50, "-106 callgsubr")} endchar"), 160),
            ],
            GlobalSubroutines =
            [
                CffBuilder.Code($"{Repeat(40, Contours)} return"),
                CffBuilder.Code($"{Repeat(990, "1 drop")} return"),
            ],
        }.Build();

    public static byte[] Type1() =>
        new Type1Builder
        {
            Subroutines = [(0, Type1Builder.Code($"{Repeat(40, Contours)} return"))],
            Glyphs =
            [
                .. Enumerable
                    .Range(0, Glyphs)
                    .Select(i =>
                        (
                            i == 0 ? ".notdef" : $"g{i}",
                            Type1Builder.Code($"0 500 hsbw 0 hmoveto {Repeat(50, "0 callsubr")} endchar")
                        )
                    ),
            ],
        }.Build();

    // The points of 80 glyphs and the tables rebuilt from them come to 16 of the 16 MiB a run may unpack; the other glyphs
    // name those.
    public static byte[] Woff2()
    {
        const int drawn = 80;
        const int points = 49_900;
        (int, byte[])[] zigzag = [.. Enumerable.Range(0, points).Select(i => (i % 2, (byte[])[1]))];
        var glyphs = new TransformedGlyf { IsLong = true };
        for (int i = 0; i < Glyphs; i++)
        {
            if (i < drawn)
                glyphs.Simple([points], zigzag);
            else
                glyphs.Composite(Part(Offsets, i % drawn, 0, 0), [0, 0, 1, 1]);
        }

        return new Woff2Builder { Tables = glyphs.Font(length: drawn * ((2 * points) + 64)) }.Build();
    }

    // Formats 12 and 13 over every code.
    private static byte[] Maps(int groups)
    {
        int codes = 0x110000 / groups;
        (long, long, long)[] ranges =
        [
            .. Enumerable.Range(0, groups).Select(i => ((long)i * codes, ((long)(i + 1) * codes) - 1, 1L)),
        ];
        return Cmap((3, 10, Groups(13, ranges)), (0, 6, Groups(12, ranges)));
    }

    private static string Repeat(int count, string code) => string.Join(' ', Enumerable.Repeat(code, count));
}
