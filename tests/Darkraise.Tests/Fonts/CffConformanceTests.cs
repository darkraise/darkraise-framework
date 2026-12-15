using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Cff;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every CFF face, in an sfnt font, in a collection and alone, gives fontTools' outline and control box of every glyph and
/// fontTools' reading of its dictionaries, charset, encoding and subroutine lists.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class CffConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        SfntConformanceTests
            .Cases()
            .Select(row => FontCorpus.Case(row.Data))
            .Where(row =>
                row.Class is "otc" or "cff" or "cid-cff"
                || row.Id
                    is "synth-cff-operators"
                        or "noto-sans-otf-woff"
                        or "noto-sans-otf-woff2"
                        or "noto-sans-jp-cid-woff"
                        or "noto-sans-jp-cid-woff2"
            )
            .Concat(BareRows())
            .Select(row => new TheoryDataRow<string>(row.Id));

    public static IEnumerable<TheoryDataRow<string>> BareCases() => BareRows().Select(row => new TheoryDataRow<string>(row.Id));

    [Fact]
    public void The_cases_hold_every_CFF_face()
    {
        Assert.Equal(
            [
                "noto-sans-cff-bare",
                "noto-sans-jp-cid",
                "noto-sans-jp-cid-woff",
                "noto-sans-jp-cid-woff2",
                "noto-sans-jp-otc",
                "noto-sans-otf",
                "noto-sans-otf-woff",
                "noto-sans-otf-woff2",
                "small-jp-cid",
                "small-sans-cff-bare",
                "small-sans-otf",
                "synth-cff-operators",
                "synth-cid-fd-matrix-bare",
            ],
            Cases().Select(row => row.Data).Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_glyph_gives_its_reading(string id)
    {
        float tolerance = FontCorpus.Tolerance("cff");
        foreach ((FontFace face, CffFont _, JsonElement reading) in Faces(id))
            OutlineReading.CheckDefault(reading, face, _ => tolerance, id, Token);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_dictionaries_and_lists_give_their_reading(string id)
    {
        foreach ((FontFace face, CffFont font, JsonElement reading) in Faces(id))
        {
            JsonElement expected = reading.GetProperty("cff");
            int[] glyphs = [.. Enumerable.Range(0, face.GlyphCount)];
            Assert.Equal(expected.GetProperty("globalSubrs").GetInt32(), font.GlobalSubroutines.Count);
            JsonElement dict = expected.GetProperty("fontDict");
            Assert.Equal(Doubles(dict, "defaultWidthX"), font.Parts.ToArray().Select(part => part.Private.DefaultWidth));
            Assert.Equal(Doubles(dict, "nominalWidthX"), font.Parts.ToArray().Select(part => part.Private.NominalWidth));
            if (expected.TryGetProperty("cids", out JsonElement cids))
            {
                Assert.Equal(cids.EnumerateArray().Select(cid => (int?)cid.GetInt32()), glyphs.Select(font.Charset.GetId));
                Assert.All(glyphs, glyph => Assert.Null(face.GetGlyphName((ushort)glyph)));
                Assert.Equal(
                    expected.GetProperty("fdIndex").EnumerateArray().Select(index => index.GetInt32()),
                    glyphs.Select(font.GetPartIndex)
                );
                JsonElement[] parts = [.. expected.GetProperty("fdArray").EnumerateArray()];
                Assert.Equal(parts.Select(part => part.GetProperty("fontName").GetString()), PartNames(font));
                Assert.Equal(parts.Select(part => part.GetProperty("localSubrs").GetInt32()), SubroutineCounts(font));
            }
            else
            {
                Assert.Equal(
                    expected.GetProperty("charset").EnumerateArray().Select(name => name.GetString()),
                    glyphs.Select(glyph => face.GetGlyphName((ushort)glyph))
                );
                Assert.Equal([expected.GetProperty("localSubrs").GetInt32()], SubroutineCounts(font));
            }

            // The programs repeat the widths hmtx gives.
            float[] widths = font.ReadWidths(new LoadContext(FontLimits.Default, Token));
            Assert.Equal(
                reading.GetProperty("locations")[0].GetProperty("advances").EnumerateArray().Select(width => width.GetSingle()),
                widths
            );
        }
    }

    [Theory]
    [MemberData(nameof(BareCases))]
    public void A_font_that_stands_alone_describes_itself(string id)
    {
        (FontFace face, CffFont font, JsonElement reading) = Faces(id).Single();
        using IByteSource source = ByteSource.FromMemory(FontCorpus.Read(FontCorpus.Case(id).File));
        FontInfo info = Assert.Single(
            FontFile.ReadInfo(source, new FontLoadOptions { Format = FontFormat.Cff }, CancellationToken.None)
        );

        Assert.Equal(FontFormat.Cff, face.Format);
        Assert.Equal(FontFormat.Cff, info.Format);
        Assert.Equal(reading.GetProperty("unitsPerEm").GetInt32(), face.UnitsPerEm);
        FontMatrix matrix = face.FontMatrix;
        Assert.Equal(Doubles(reading, "fontMatrix"), [matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F]);
        FontBounds bounds = face.Bounds;
        Assert.Equal(Doubles(reading, "bounds"), [bounds.XMin, bounds.YMin, bounds.XMax, bounds.YMax]);
        FontMetrics metrics = face.DefaultInstance.Metrics;
        Assert.Equal((bounds.YMax, bounds.YMin, 0), (metrics.Ascender, metrics.Descender, metrics.LineGap));
        JsonElement names = reading.GetProperty("names");
        foreach (FontNames actual in (FontNames[])[face.Names, info.Names])
        {
            Assert.Equal(names.GetProperty("family").GetString(), actual.Family);
            Assert.Equal(names.GetProperty("fullName").GetString(), actual.FullName);
            Assert.Equal(names.GetProperty("postScriptName").GetString(), actual.PostScriptName);
        }

        Assert.Equal(names.GetProperty("weight").GetString(), font.Describe().Weight);
        JsonElement style = reading.GetProperty("style");
        Assert.Equal(style.GetProperty("italicAngle").GetDouble() != 0, face.Style.IsItalic);
        Assert.Equal(style.GetProperty("isFixedPitch").GetInt32() != 0, face.Style.IsMonospaced);
        Assert.Equal(face.Style, info.Style);
        Assert.Empty(face.CharacterMaps);
        Assert.Equal(
            reading.GetProperty("locations")[0].GetProperty("advances").EnumerateArray().Select(width => width.GetSingle()),
            Enumerable.Range(0, face.GlyphCount).Select(glyph => face.DefaultInstance.GetAdvanceWidth((ushort)glyph))
        );
        CheckEncoding(face, font, reading.GetProperty("cff"));
    }

    [Fact]
    public void A_list_past_the_end_fails_the_load()
    {
        FontCorpusCase row = FontCorpus.Case("malformed-cff-charstrings-past-end");
        FontCorpus.Require(row);

        Exception? raised = Record.Exception(() =>
            FontFile.Load(FontCorpus.Read(row.File), new FontLoadOptions { Format = FontFormat.Cff })
        );

        Assert.Equal("load", row.Expect!.Value.GetProperty("stage").GetString());
        Assert.Equal(row.Expect!.Value.GetProperty("exception").GetString(), raised?.GetType().Name);
    }

    [Theory]
    [InlineData("malformed-cff-subr-out-of-range")]
    [InlineData("malformed-cff-subr-recursion")]
    public void A_damaged_glyph_fails_alone(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;
        Assert.Equal("glyph", expect.GetProperty("stage").GetString());
        int damaged = expect.GetProperty("glyph").GetInt32();
        FontInstance instance = FontCorpus.LoadFont(row, Token).Faces[0].DefaultInstance;
        var sink = new OutlineRecorder();

        Exception? raised = Record.Exception(() => instance.GetOutline((ushort)damaged, sink));

        Assert.Equal(
            expect.GetProperty("exception").GetString(),
            Assert.IsAssignableFrom<FileFormatException>(raised).GetType().Name
        );
        Assert.Empty(sink.Steps);
        Assert.Null(instance.GetOutline(0, sink, Token));
    }

    private static IEnumerable<FontCorpusCase> BareRows() => FontCorpus.Cases.Where(row => row.IsBareCff && row.Faces.Count > 0);

    private static IEnumerable<(FontFace Face, CffFont Font, JsonElement Reading)> Faces(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        FontFile font = FontCorpus.LoadFont(row, Token);
        Assert.Equal(row.Faces.Count, font.Faces.Count);
        for (int i = 0; i < row.Faces.Count; i++)
        {
            FontFace face = font.Faces[i];
            CffFont cff = face.Data is CffFace alone ? alone.Font : face.Sfnt.Cff!;
            using JsonDocument reading = FontCorpus.ReadReference(row.Faces[i].Reference);
            yield return (face, cff, reading.RootElement.Clone());
        }
    }

    private static void CheckEncoding(FontFace face, CffFont font, JsonElement expected)
    {
        if (!expected.TryGetProperty("encoding", out JsonElement encoding))
        {
            Assert.Null(font.Encoding);
            return;
        }

        Dictionary<string, string?> actual = Enumerable
            .Range(0, 256)
            .Where(code => font.Encoding!.GetGlyph((byte)code) != 0)
            .ToDictionary(
                code => code.ToString(System.Globalization.CultureInfo.InvariantCulture),
                code => face.GetGlyphName((ushort)font.Encoding!.GetGlyph((byte)code))
            );
        if (encoding.ValueKind == JsonValueKind.String)
        {
            // The subset holds .notdef, exclam, A, a and eacute, which the Standard Encoding has no code for.
            Assert.Equal("StandardEncoding", encoding.GetString());
            Assert.Equal(
                new Dictionary<string, string?>
                {
                    ["33"] = "exclam",
                    ["65"] = "A",
                    ["97"] = "a",
                },
                actual
            );
            return;
        }

        Assert.Equal(encoding.EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetString()), actual);
    }

    private static IEnumerable<string?> PartNames(CffFont font) =>
        font.Parts.ToArray().Select(part => font.GetString(part.Dict.FontName));

    private static IEnumerable<int> SubroutineCounts(CffFont font) => font.Parts.ToArray().Select(part => part.Subroutines.Count);

    private static IEnumerable<double> Doubles(JsonElement owner, string name) =>
        owner.GetProperty(name).EnumerateArray().Select(value => value.GetDouble());
}
