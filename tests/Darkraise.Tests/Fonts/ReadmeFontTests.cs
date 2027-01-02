using System.Globalization;
using System.Text;
using Darkraise.Imaging.Testing;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>The samples of the module's README compile, run and are the ones below.</summary>
public sealed class ReadmeFontTests
{
    private static string Root => Path.GetFullPath(Path.Combine(VerificationAssets.Locate().Root, "..", "..", ".."));

    [Fact]
    [Trait("Category", "Conformance")]
    public void Fonts_sample()
    {
        AssertTheReadmeShows("# Darkraise.Text.Fonts", "fonts");
        string path = Corpus("small-sans-ttf");
        // README:fonts
        FontFile font = FontFile.Read(File.ReadAllBytes(path));
        FontFace face = font.Faces[0];
        string title = $"{face.Names.Family} {face.Names.Subfamily}, weight {face.Style.WeightClass}";

        FontInstance instance = face.DefaultInstance;
        float em = face.UnitsPerEm;
        FontMetrics metrics = instance.Metrics;
        float lineHeight = (metrics.Ascender - metrics.Descender + metrics.LineGap) / em;

        float width = 0;
        var outline = new SvgPath();
        if (face.CharacterMap is { } map && map.TryGetGlyph('A', out ushort glyph))
        {
            width = instance.GetAdvanceWidth(glyph) / em;
            instance.GetOutline(glyph, outline);
        }
        // README:end

        Assert.Equal("Noto Sans Regular, weight 400", title);
        Assert.Equal(1.362f, lineHeight, 0.001f);
        Assert.Equal(0.639f, width, 0.001f);
        Assert.StartsWith("M", outline.ToString(), StringComparison.Ordinal);
        Assert.EndsWith("Z", outline.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Outlines_sample()
    {
        AssertTheReadmeShows("## Outlines", "outlines");
        var path = new SvgPath();

        path.MoveTo(1.5f, 2);
        path.LineTo(3, 4);
        path.QuadraticTo(5, 6, 7, 8);
        path.CubicTo(1, 2, 3, 4, 5, 6);
        path.Close();

        Assert.Equal("M1.5 -2L3 -4Q5 -6 7 -8C1 -2 3 -4 5 -6Z", path.ToString());
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Hinting_sample()
    {
        AssertTheReadmeShows("## Hinting", "hinting");
        FontInstance font = FontFile.Read(File.ReadAllBytes(Corpus("small-sans-ttf"))).Faces[0].DefaultInstance;
        const ushort glyphId = 1;
        var sink = new SvgPath();
        // README:hinting
        HintedFont? hinted = font.Hint(13);
        FontBounds? box = hinted?.GetOutline(glyphId, sink);
        // README:end

        Assert.Equal(Math.Round(box!.Value.YMax), box.Value.YMax);
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Variable_fonts_sample()
    {
        AssertTheReadmeShows("## Variable fonts", "variable-fonts");
        FontFace face = FontFile.Read(File.ReadAllBytes(Corpus("small-flex"))).Faces[0];
        // README:variable-fonts
        string[] axes =
        [
            .. face.Axes.Select(axis => $"{axis.Tag} from {axis.Minimum} to {axis.Maximum}, usually {axis.Default}"),
        ];
        FontInstance semiBold = face.CreateInstance(new FontVariation("wght", 650), new FontVariation("wdth", 85));
        FontInstance named = face.CreateInstance([.. face.NamedInstances[0].Variations]);
        // README:end

        Assert.Contains("wght from 100 to 1000, usually 400", axes);
        Assert.NotSame(face.DefaultInstance, semiBold);
        Assert.NotEqual(semiBold.GetAdvanceWidth(1), named.GetAdvanceWidth(1));
    }

    private static string Corpus(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        return VerificationAssets.Path(Path.Combine("conformance", "fonts", row.File));
    }

    // The first C# block after the heading equals the lines between the marker and "// README:end" below, each without its
    // indentation.
    private static void AssertTheReadmeShows(string heading, string marker)
    {
        string[] readme = File.ReadAllLines(Path.Combine(Root, "src", "Darkraise", "Text", "Fonts", "README.md"));
        string[] source = File.ReadAllLines(Path.Combine(Root, "tests", "Darkraise.Tests", "Fonts", "ReadmeFontTests.cs"));

        Assert.Equal(
            Between(source, 0, $"// README:{marker}", "// README:end"),
            Between(readme, Array.IndexOf(readme, heading), "```csharp", "```")
        );

        static string[] Between(string[] lines, int from, string first, string last)
        {
            Assert.True(from >= 0, "the README has no such heading");
            int start = Array.FindIndex(lines, from, line => line.Trim() == first) + 1;
            Assert.True(start > 0, $"there is no {first}");
            return [.. lines[start..Array.FindIndex(lines, start, line => line.Trim() == last)].Select(line => line.Trim())];
        }
    }

    // README:outlines
    internal sealed class SvgPath : IGlyphOutlineSink
    {
        private readonly StringBuilder _path = new();

        public void MoveTo(float x, float y) => Add($"M{x} {-y}");

        public void LineTo(float x, float y) => Add($"L{x} {-y}");

        public void QuadraticTo(float controlX, float controlY, float x, float y) => Add($"Q{controlX} {-controlY} {x} {-y}");

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            Add($"C{control1X} {-control1Y} {control2X} {-control2Y} {x} {-y}");

        public void Close() => _path.Append('Z');

        public override string ToString() => _path.ToString();

        private void Add(FormattableString step) => _path.Append(step.ToString(CultureInfo.InvariantCulture));
    }
    // README:end
}
