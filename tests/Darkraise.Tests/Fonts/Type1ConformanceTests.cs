using System.Globalization;
using System.Text.Json;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Type1;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every Type1 font, as PFA, as PFB and as PDF embeds it, gives fontTools' outline, control box and advance of every
/// glyph and fontTools' reading of its dictionary, encoding and names.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class Type1ConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        FontCorpus
            .Cases.Where(row => row.Faces.Count > 0 && row.File.Split('.')[^1] is "pfa" or "pfb" or "t1")
            .Select(row => new TheoryDataRow<string>(row.Id));

    [Fact]
    public void The_cases_hold_every_Type1_font()
    {
        Assert.Equal(
            ["heros-pfa", "heros-pfb", "heros-stream", "small-heros-pfa", "synth-type1-seac"],
            Cases().Select(row => row.Data).Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_glyph_gives_its_reading(string id)
    {
        (FontFace face, JsonElement reading) = Load(id);
        float tolerance = FontCorpus.Tolerance("type1");

        OutlineReading.CheckDefault(reading, face, _ => tolerance, id, Token);
        Assert.Equal(
            reading.GetProperty("locations")[0].GetProperty("advances").EnumerateArray().Select(width => width.GetSingle()),
            Glyphs(face).Select(face.DefaultInstance.GetAdvanceWidth)
        );
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_font_describes_itself(string id)
    {
        (FontFace face, JsonElement reading) = Load(id);
        using IByteSource source = ByteSource.FromMemory(FontCorpus.Read(FontCorpus.Case(id).File));
        FontInfo info = Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token));

        Assert.Equal("Type1", reading.GetProperty("format").GetString());
        Assert.Equal((FontFormat.Type1, FontFormat.Type1), (face.Format, info.Format));
        Assert.Equal(reading.GetProperty("unitsPerEm").GetInt32(), face.UnitsPerEm);
        FontMatrix matrix = face.FontMatrix;
        Assert.Equal(Doubles(reading, "fontMatrix"), [matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F]);
        FontBounds bounds = face.Bounds;
        Assert.Equal(Doubles(reading, "bounds"), [bounds.XMin, bounds.YMin, bounds.XMax, bounds.YMax]);
        JsonElement names = reading.GetProperty("names");
        JsonElement fontInfo = reading.GetProperty("type1").GetProperty("fontInfo");
        foreach (FontNames actual in (FontNames[])[face.Names, info.Names])
        {
            Assert.Equal(names.GetProperty("family").GetString(), actual.Family);
            Assert.Equal(names.GetProperty("fullName").GetString(), actual.FullName);
            Assert.Equal(names.GetProperty("postScriptName").GetString(), actual.PostScriptName);
            Assert.Equal(fontInfo.GetProperty("version").GetString(), actual.Version);
        }

        PostScriptDescription description = Font(face).Dictionary.Description;
        Assert.Equal(names.GetProperty("weight").GetString(), description.Weight);
        Assert.Equal(fontInfo.GetProperty("UnderlinePosition").GetDouble(), description.UnderlinePosition);
        Assert.Equal(fontInfo.GetProperty("UnderlineThickness").GetDouble(), description.UnderlineThickness);
        JsonElement style = reading.GetProperty("style");
        Assert.Equal(style.GetProperty("italicAngle").GetDouble(), description.ItalicAngle);
        Assert.Equal(style.GetProperty("isFixedPitch").GetBoolean(), face.Style.IsMonospaced);
        Assert.Equal(face.Style, info.Style);
        Assert.Empty(face.Warnings);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_names_and_the_encoding_give_their_reading(string id)
    {
        (FontFace face, JsonElement reading) = Load(id);
        JsonElement expected = reading.GetProperty("type1");
        Type1Font font = Font(face);

        Assert.Equal(
            reading.GetProperty("glyphNames").EnumerateArray().Select(name => name.GetString()),
            Glyphs(face).Select(face.GetGlyphName)
        );
        Assert.Equal(expected.GetProperty("subrs").GetInt32(), font.Subroutines.Count);
        Assert.Equal(expected.GetProperty("lenIV").GetInt32(), font.ProgramPadding);
        CharacterMap map = Assert.Single(face.CharacterMaps);
        Assert.Same(map, face.CharacterMap);
        Assert.Equal(
            expected
                .GetProperty("unicodeMap")
                .EnumerateArray()
                .Select(entry => new CharacterMapping(entry[0].GetInt32(), entry[1].GetUInt16())),
            map.EnumerateMappings(Token)
        );
        JsonElement encoding = expected.GetProperty("encoding");
        if (encoding.ValueKind == JsonValueKind.String)
        {
            Assert.Equal("StandardEncoding", encoding.GetString());
            Assert.Same(Type1Encoding.Standard, font.Dictionary.Encoding);
            return;
        }

        Assert.Equal(
            encoding.EnumerateObject().ToDictionary(entry => entry.Name, entry => entry.Value.GetString()),
            Enumerable
                .Range(0, 256)
                .Where(code => font.Dictionary.Encoding![code] is not null)
                .ToDictionary(code => code.ToString(CultureInfo.InvariantCulture), code => font.Dictionary.Encoding![code])
        );
    }

    // The foundry's own file states where each outline starts. That is the box's left edge, but for ten glyphs with
    // control points left of their curves.
    [Fact]
    public void The_side_bearings_are_the_left_edges()
    {
        (FontFace face, JsonElement reading) = Load("heros-pfb");
        JsonElement[] boxes = [.. reading.GetProperty("locations")[0].GetProperty("boxes").EnumerateArray()];

        float[] differences =
        [
            .. Glyphs(face)
                .Where(glyph => boxes[glyph].ValueKind != JsonValueKind.Null)
                .Select(glyph => face.DefaultInstance.GetLeftSideBearing(glyph) - boxes[glyph][0].GetSingle()),
        ];

        Assert.All(differences, difference => Assert.InRange(difference, -0.99f, 8));
        Assert.Equal(10, differences.Count(difference => difference >= 1));
    }

    private static IEnumerable<ushort> Glyphs(FontFace face) =>
        Enumerable.Range(0, face.GlyphCount).Select(glyph => (ushort)glyph);

    private static Type1Font Font(FontFace face) => ((Type1Face)face.Data).Font;

    private static (FontFace Face, JsonElement Reading) Load(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        using JsonDocument reading = FontCorpus.ReadReference(Assert.Single(row.Faces).Reference);
        return (Assert.Single(FontCorpus.LoadFont(row, Token).Faces), reading.RootElement.Clone());
    }

    private static IEnumerable<double> Doubles(JsonElement owner, string name) =>
        owner.GetProperty(name).EnumerateArray().Select(value => value.GetDouble());
}
