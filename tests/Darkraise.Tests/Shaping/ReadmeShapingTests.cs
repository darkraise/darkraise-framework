using Darkraise.Imaging.Testing;
using Darkraise.Tests.Fonts;
using Darkraise.Tests.Unicode;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Shaping;

/// <summary>The samples of the module's README compile, run and are the ones below.</summary>
public sealed class ReadmeShapingTests
{
    [Fact]
    [Trait("Category", "Conformance")]
    public void Shaping_sample()
    {
        Readme.AssertShows("Shaping", "# Text shaping", "ReadmeShapingTests.cs", "shaping");
        string path = Corpus();
        // README:shaping
        FontFace face = FontFile.Load(File.ReadAllBytes(path)).Faces[0];
        ShapingFont font = ShapingFont.Create(face.DefaultInstance);
        GlyphRun run = TextShaper.Shape(font, "office", 0, 6, new ShapingOptions { Features = [FontFeature.Parse("liga=0")] });
        var glyphs = new List<string>();
        foreach (ShapedGlyph glyph in run.Glyphs.Span)
            glyphs.Add($"{glyph.GlyphId} at {glyph.Cluster}: +{glyph.XAdvance}");
        // README:end

        Assert.Equal(6, glyphs.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5], run.Glyphs.ToArray().Select(glyph => glyph.Cluster));
        Assert.All(run.Glyphs.ToArray(), glyph => Assert.True(glyph.GlyphId != 0 && glyph.XAdvance > 0));
        Assert.True(
            TextShaper.Shape(font, "office", 0, 6, ShapingOptions.Default).Glyphs.Length < 6,
            "the font has no ffi ligature"
        );
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Lines_sample()
    {
        Readme.AssertShows("Shaping", "## Lines", "ReadmeShapingTests.cs", "lines");
        ShapingFont font = ShapingFont.Create(FontFile.Load(File.ReadAllBytes(Corpus())).Faces[0].DefaultInstance);
        // README:lines
        var fonts = new FontFallback([font]);
        string text = "Shaping turns text into glyphs, and a block breaks them into lines.";
        TextBlock block = TextBlock.Create(text, [new TextStyleRun(0, text.Length, fonts, 16, [], null)], BidiDirection.Auto);
        var lines = new List<string>();
        foreach (TextLine line in block.BreakLines(width: 160))
            lines.Add($"{text.Substring(line.Start, line.Length)} ({line.Width:F1} wide)");
        // README:end

        Assert.True(lines.Count > 1, string.Join("\n", lines));
        Assert.All(block.BreakLines(160), line => Assert.InRange(line.Width, 0, 160));
        Assert.Equal(text, string.Concat(block.BreakLines(160).Select(line => text.Substring(line.Start, line.Length))));
    }

    private static string Corpus()
    {
        FontCorpusCase row = FontCorpus.Case("noto-sans-ttf");
        FontCorpus.Require(row);
        return VerificationAssets.Path(Path.Combine("conformance", "fonts", row.File));
    }
}
