using System.Text.Json;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every sfnt and collection case gives fontTools' reading of every cmap subtable and its choice of the best one, and the
/// TrueType ones fontTools' glyph names.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class CharacterMapConformanceTests
{
    public static IEnumerable<TheoryDataRow<string>> Cases() => SfntConformanceTests.Cases();

    [Fact]
    public void The_cases_hold_every_format_fontTools_writes()
    {
        var formats = new HashSet<int>();
        foreach (TheoryDataRow<string> row in Cases())
        {
            FontCorpusCase font = FontCorpus.Case(row.Data);
            FontCorpus.Require(font);
            foreach (FontCorpusFace face in font.Faces)
            {
                using JsonDocument reading = FontCorpus.ReadReference(face.Reference);
                formats.UnionWith(
                    reading.RootElement.GetProperty("cmaps").EnumerateArray().Select(map => map.GetProperty("format").GetInt32())
                );
            }
        }

        Assert.Equal([0, 2, 4, 6, 12, 13, 14], formats.Order());
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_character_map_gives_its_reading(string id)
    {
        foreach ((FontFace face, JsonElement reading) in Faces(id))
        {
            JsonElement[] expected = [.. reading.GetProperty("cmaps").EnumerateArray()];
            Assert.Equal(expected.Length, face.CharacterMaps.Count);
            JsonElement best = reading.GetProperty("bestCmap");
            Assert.Same(best.ValueKind == JsonValueKind.Null ? null : face.CharacterMaps[best.GetInt32()], face.CharacterMap);
            for (int i = 0; i < expected.Length; i++)
            {
                CharacterMap map = face.CharacterMaps[i];
                Assert.Equal(expected[i].GetProperty("platform").GetInt32(), map.PlatformId);
                Assert.Equal(expected[i].GetProperty("encoding").GetInt32(), map.EncodingId);
                Assert.Equal(expected[i].GetProperty("format").GetInt32(), map.Format);
                if (map.Format == 14)
                    CheckVariations(face, map, expected[i]);
                else
                    CheckMappings(map, expected[i].GetProperty("mappings"));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_glyph_name_gives_its_reading(string id)
    {
        foreach ((FontFace face, JsonElement reading) in Faces(id))
        {
            if (face.Format != FontFormat.TrueType)
                continue;

            JsonElement names = reading.GetProperty("glyphNames");
            string?[] expected =
                names.ValueKind == JsonValueKind.Null
                    ? new string?[face.GlyphCount]
                    : [.. names.EnumerateArray().Select(name => name.GetString())];
            string?[] actual = [.. Enumerable.Range(0, face.GlyphCount).Select(glyph => face.GetGlyphName((ushort)glyph))];
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void Glyph_names_past_the_end_are_dropped_with_a_warning()
    {
        FontCorpusCase row = FontCorpus.Case("malformed-post-index-past-end");
        FontCorpus.Require(row);

        FontFace face = FontFile.Load(FontCorpus.Read(row.File)).Faces[0];

        Assert.Equal(row.Expect!.Value.GetProperty("warning").GetString(), Assert.Single(face.Warnings).Table);
        Assert.Null(face.GetGlyphName(1));
        Assert.NotNull(face.DefaultInstance.Metrics.UnderlinePosition);
    }

    private static IEnumerable<(FontFace Face, JsonElement Reading)> Faces(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        FontFile font = FontFile.Load(FontCorpus.Read(row.File), cancellationToken: TestContext.Current.CancellationToken);
        for (int i = 0; i < row.Faces.Count; i++)
        {
            using JsonDocument reading = FontCorpus.ReadReference(row.Faces[i].Reference);
            yield return (font.Faces[i], reading.RootElement);
        }
    }

    private static void CheckMappings(CharacterMap map, JsonElement mappings)
    {
        CharacterMapping[] expected =
        [
            .. mappings.EnumerateArray().Select(entry => new CharacterMapping(entry[0].GetInt32(), entry[1].GetUInt16())),
        ];
        Assert.Equal(expected, map.EnumerateMappings(TestContext.Current.CancellationToken));

        Dictionary<int, ushort> glyphs = expected.ToDictionary(entry => entry.Code, entry => entry.GlyphId);
        foreach (int code in glyphs.Keys.SelectMany(code => (int[])[code - 1, code, code + 1]))
        {
            Assert.Equal(glyphs.TryGetValue(code, out ushort glyph), map.TryGetGlyph(code, out ushort actual));
            Assert.Equal(glyph, actual);
            Assert.False(map.TryGetGlyph(code, 0xFE00, out _));
        }
    }

    private static void CheckVariations(FontFace face, CharacterMap map, JsonElement reading)
    {
        var expected = new Dictionary<(int Selector, int Code), ushort>();
        foreach (JsonElement entry in reading.GetProperty("defaultVariations").EnumerateArray())
        {
            Assert.True(face.CharacterMap!.TryGetGlyph(entry[1].GetInt32(), out ushort usual));
            expected.Add((entry[0].GetInt32(), entry[1].GetInt32()), usual);
        }

        foreach (JsonElement entry in reading.GetProperty("nonDefaultVariations").EnumerateArray())
            expected.Add((entry[0].GetInt32(), entry[1].GetInt32()), entry[2].GetUInt16());

        int[] selectors = [.. expected.Keys.SelectMany(key => (int[])[key.Selector - 1, key.Selector, key.Selector + 1])];
        int[] codes = [.. expected.Keys.SelectMany(key => (int[])[key.Code - 1, key.Code, key.Code + 1])];
        foreach (int selector in selectors.Distinct())
        {
            foreach (int code in codes.Distinct())
            {
                Assert.Equal(
                    expected.TryGetValue((selector, code), out ushort glyph),
                    map.TryGetGlyph(code, selector, out ushort actual)
                );
                Assert.Equal(glyph, actual);
            }
        }

        Assert.Empty(map.EnumerateMappings(TestContext.Current.CancellationToken));
        Assert.All(codes, code => Assert.False(map.TryGetGlyph(code, out _)));
    }
}
