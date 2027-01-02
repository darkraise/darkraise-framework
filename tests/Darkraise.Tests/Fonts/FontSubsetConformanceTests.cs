using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Subsetting;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// A subset of each font of the corpus, read back, has the outlines and advances the font has for the same glyphs, at its
/// default and at the far end of its axes. A variable TrueType font is written at whole units.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class FontSubsetConformanceTests
{
    private const int MaxGlyphs = 400;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        FontCorpus
            .Cases.Where(row => row.Class is not ("malformed" or "w3c-woff" or "w3c-woff2"))
            .Select(row => new TheoryDataRow<string>(row.Id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_subset_draws_as_its_font(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        foreach (FontFace face in FontCorpus.LoadFont(row, Token).Faces)
        {
            Check(face.DefaultInstance, isExact: true);
            if (face.Axes.Count > 0)
            {
                FontVariation[] farthest = [.. face.Axes.Select(axis => new FontVariation(axis.Tag, axis.Maximum))];
                Check(face.CreateInstance(farthest), face.Format != FontFormat.TrueType);
            }
        }
    }

    private static void Check(FontInstance font, bool isExact)
    {
        int step = Math.Max(1, font.Face.GlyphCount / MaxGlyphs);
        ushort[] glyphs =
        [
            .. Enumerable
                .Range(0, font.Face.GlyphCount)
                .Where(glyph => glyph % step == 0)
                .Select(glyph => (ushort)glyph)
                .Reverse(),
        ];

        FontSubset subset = FontSubsetter.Create(font, glyphs, Token);

        bool isTrueType = font.Face.Format == FontFormat.TrueType;
        Assert.Equal(isTrueType ? FontSubsetFormat.TrueType : FontSubsetFormat.Cff, subset.Format);
        FontFace read = FontFile
            .Read(subset.Data, new FontReadOptions { Format = isTrueType ? null : FontFormat.Cff }, Token)
            .Faces[0];
        Assert.Empty(read.Warnings);
        Assert.Equal(subset.Glyphs.Count, read.GlyphCount);
        // A step in a CFF program counts in 65,536ths.
        float tolerance =
            !isExact ? 0.501f
            : isTrueType ? 0
            : 0.001f;
        foreach (ushort glyph in glyphs)
        {
            Assert.True(subset.TryGetGlyph(glyph, out ushort id));
            OutlineRecorder expected = new(),
                actual = new();
            font.GetOutline(glyph, expected, Token);
            read.DefaultInstance.GetOutline(id, actual, Token);
            string name = $"glyph {glyph}";
            Assert.Equal(font.GetAdvanceWidth(glyph), read.DefaultInstance.GetAdvanceWidth(id), Math.Max(tolerance, 1e-3f));
            Assert.True(expected.Steps.Count == actual.Steps.Count, $"{name}: {expected}\n{actual}");
            foreach (
                ((char Operator, float[] Values) wanted, (char Operator, float[] Values) given) in expected.Steps.Zip(
                    actual.Steps
                )
            )
            {
                Assert.True(wanted.Operator == given.Operator, $"{name}: {expected}\n{actual}");
                Assert.All(wanted.Values.Zip(given.Values), pair => Assert.Equal(pair.First, pair.Second, tolerance));
            }
        }
    }
}
