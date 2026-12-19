using System.Text;
using Darkraise.Tests.Fonts;
using static Darkraise.Tests.Fonts.SfntBuilder;
using static Darkraise.Tests.Shaping.LayoutTables;

namespace Darkraise.Tests.Shaping;

// The inputs of the text targets' stores: the costliest the targets' limits admit, found by measurement, and the
// synthetic fonts of their seeds. Measured in Release on the dev host (2026-12-18), the costliest candidates:
// text-shaping 480 ms for the variable font of 256 glyphs of 49,990 points with a context of 3,000 records (105 ms
// without the context, 61, 78 and 121 ms with 1,000, 2,000 and 6,000 records, 400 ms for the context alone); text-paragraph
// 1,334 ms for 262,144 one-letter paragraphs (1,139 ms alternating Latin and Hebrew letters, 805 ms Latin, Greek and
// Cyrillic, 302 ms nested isolates, at most 212 ms for embeddings, marks, words, flags and Latin).
internal static class ShapingPeakInputs
{
    private const int CodeUnits = 524_288;

    // Every code to glyph 1.
    private static byte[] EveryCode => Cmap((3, 10, Groups(13, (0, 0x10FFFF, 1))));

    public static byte[] Font() =>
        FontPeakInputs
            .VariableTrueTypeFont()
            .Set("cmap", EveryCode)
            .Set("GSUB", Contexts(3_000))
            .Set("GPOS", Table([("kern", [0]), ("curs", [0])], new Lookup(3, 0, Cursive(1, 10, 10))))
            .Build();

    public static byte[] Paragraphs() => Encoding.Unicode.GetBytes(string.Concat(Enumerable.Repeat("a\u2029", CodeUnits / 2)));

    // The synthetic seeds of text-shaping, by file name; the commit-gate corpus fonts give every lookup type.
    public static IReadOnlyList<(string Name, byte[] Font)> Seeds { get; } =
    [
        ("synth-contexts.ttf", Synthetic(Contexts(2_000))),
        ("synth-nesting.ttf", Synthetic(Nesting(64))),
        ("synth-long-context.ttf", Synthetic(Gsub(new Lookup(5, 0, Context(1, 64, (0, 1))), new Lookup(1, 0, Single((1, 2)))))),
        ("synth-cursive.ttf", Synthetic(Table([("curs", [0])], new Lookup(3, 0, Cursive(1, 10, 10))), "GPOS")),
        ("synth-multiple.ttf", Synthetic(Gsub(new Lookup(2, 0, Multiple((1, [.. Enumerable.Repeat(2, 100)])))))),
        ("synth-shared-features.ttf", Synthetic(SharedFeatures(8, 1_000))),
    ];

    public static byte[] ParagraphSeed() =>
        Encoding.Unicode.GetBytes(
            "Hello \u05E9\u05DC\u05D5\u05DD \u2067\u0627\u0644\u0639\u0631\u0628\u064A\u0629\u2069 e\u0301 \U0001F1EB\U0001F1F7 "
                + "\U0001F469\u200D\U0001F4BB \u0915\u094D\u0937 \u0E01\u0E33 \u202Babc\u202C 12,5%\r\n\u2029(\u05D0[b)\u05D1]"
        );

    private static byte[] Contexts(int records) =>
        Table(
            [("ccmp", [0]), ("liga", [0]), ("vert", [0])],
            new Lookup(5, 0, Context(1, 1, [.. Enumerable.Repeat((0, 1), records)])),
            new Lookup(1, 0, Single((1, 1)))
        );

    // Lookup i calls lookup i + 1 at the glyph, and the last substitutes it.
    private static byte[] Nesting(int depth) =>
        Gsub([
            .. Enumerable.Range(0, depth - 1).Select(i => new Lookup(5, 0, Context(1, 1, (0, i + 1)))),
            new Lookup(1, 0, Single((1, 2))),
        ]);

    // Features that share one Feature table of `lookups` lookup indices.
    private static byte[] SharedFeatures(int features, int lookups)
    {
        int[] shared = new int[lookups];
        return Table([.. Enumerable.Range(1, features).Select(i => ($"ss{i:D2}", shared))], new Lookup(1, 0, Single((1, 2))));
    }

    private static byte[] Gsub(params Lookup[] lookups) => Table([("ccmp", [0])], lookups);

    // Glyphs 1 and 2 without outlines; every code maps to glyph 1.
    private static byte[] Synthetic(byte[] table, string tag = "GSUB") =>
        new SfntBuilder().Glyphs([], [], []).Set("cmap", EveryCode).Set(tag, table).Build();
}
