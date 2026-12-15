using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Sfnt;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every sfnt, WOFF, WOFF2 and collection case gives fontTools' names, style, metrics, advances, bearings, vertical origins and
/// table bytes, through a load and, for what it answers, through the description reader.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class SfntConformanceTests
{
    private static readonly string[] SfntExtensions = [".ttf", ".otf", ".ttc", ".otc", ".woff", ".woff2"];

    private static readonly string[] MalformedIds =
    [
        "malformed-directory-truncated",
        "malformed-fvar-axes-past-end",
        "malformed-gvar-data-past-end",
        "malformed-hhea-no-metrics",
        "malformed-loca-past-glyf",
        "malformed-missing-head",
        "malformed-missing-maxp",
        "malformed-name-count-past-end",
        "malformed-os2-short",
        "malformed-table-past-end",
        "malformed-too-many-tables",
        "malformed-truncated-header",
        "malformed-ttc-offset-past-end",
        "malformed-ttc-too-many-faces",
        "malformed-unknown-signature",
        "malformed-vmtx-short",
        "malformed-vorg-count-past-end",
    ];

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        FontCorpus
            .Cases.Where(row => row.Faces.Count > 0 && SfntExtensions.Contains(Path.GetExtension(row.File)))
            .Select(row => new TheoryDataRow<string>(row.Id));

    public static IEnumerable<TheoryDataRow<string>> Malformed() => MalformedIds.Select(id => new TheoryDataRow<string>(id));

    [Fact]
    public void The_cases_hold_every_sfnt_class()
    {
        string[] classes = [.. Cases().Select(row => FontCorpus.Case(row.Data).Class).Distinct()];

        Assert.Superset(
            new HashSet<string>
            {
                "truetype",
                "variable-truetype",
                "cff",
                "cid-cff",
                "cff2",
                "ttc",
                "otc",
                "woff",
                "woff2",
                "woff2-collection",
                "synthetic",
            },
            classes.ToHashSet()
        );
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_face_gives_its_reading(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        byte[] data = FontCorpus.Read(row.File);

        FontFile font = FontFile.Load(data, cancellationToken: TestContext.Current.CancellationToken);
        using IByteSource source = ByteSource.FromMemory(data);
        IReadOnlyList<FontInfo> infos = FontFile.ReadInfo(source, new FontLoadOptions(), CancellationToken.None);

        Assert.Equal(row.Faces.Count, font.Faces.Count);
        Assert.Equal(row.Faces.Count, infos.Count);
        for (int i = 0; i < row.Faces.Count; i++)
        {
            using JsonDocument document = FontCorpus.ReadReference(row.Faces[i].Reference);
            JsonElement reading = document.RootElement;
            FontFace face = font.Faces[i];
            Assert.Equal(row.Warnings, face.Warnings.Select(warning => warning.Table));
            Assert.Empty(infos[i].Warnings);
            Assert.Equal(reading.GetProperty("format").GetString(), face.Format.ToString());
            Assert.Equal(face.Format, infos[i].Format);
            CheckHeader(face, reading);
            CheckNames(face.Names, reading.GetProperty("names"));
            CheckNames(infos[i].Names, reading.GetProperty("names"));
            CheckStyle(face.Style, reading.GetProperty("style"));
            Assert.Equal(face.Style, infos[i].Style);
            CheckTables(face, reading.GetProperty("tables"), row.Faces[i]);
            CheckMetrics(face.DefaultInstance, reading);
        }
    }

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Every_malformed_case_keeps_its_contract(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;
        byte[] data = FontCorpus.Read(row.File);

        if (expect.TryGetProperty("warning", out JsonElement table))
        {
            FontFace face = Assert.Single(FontFile.Load(data, cancellationToken: TestContext.Current.CancellationToken).Faces);
            Assert.Equal(table.GetString(), Assert.Single(face.Warnings).Table);
            return;
        }

        Assert.Equal("load", expect.GetProperty("stage").GetString());
        Exception? raised = Record.Exception(() => FontFile.Load(data));
        FileFormatException failure = Assert.IsAssignableFrom<FileFormatException>(raised);
        Assert.Equal(expect.GetProperty("exception").GetString(), failure.GetType().Name);
    }

    private static void CheckHeader(FontFace face, JsonElement reading)
    {
        Assert.Equal(reading.GetProperty("unitsPerEm").GetInt32(), face.UnitsPerEm);
        Assert.Equal(reading.GetProperty("glyphCount").GetInt32(), face.GlyphCount);
        float[] bounds = Floats(reading.GetProperty("bounds"));
        Assert.Equal(new FontBounds(bounds[0], bounds[1], bounds[2], bounds[3]), face.Bounds);
        double[] matrix = [.. reading.GetProperty("fontMatrix").EnumerateArray().Select(value => value.GetDouble())];
        double[] actual =
        [
            face.FontMatrix.A,
            face.FontMatrix.B,
            face.FontMatrix.C,
            face.FontMatrix.D,
            face.FontMatrix.E,
            face.FontMatrix.F,
        ];
        for (int i = 0; i < matrix.Length; i++)
            Assert.Equal(matrix[i], actual[i], 1e-6);
    }

    private static void CheckNames(FontNames names, JsonElement expected)
    {
        Assert.Equal(expected.GetProperty("family").GetString(), names.Family);
        Assert.Equal(expected.GetProperty("subfamily").GetString(), names.Subfamily);
        Assert.Equal(expected.GetProperty("typographicFamily").GetString(), names.TypographicFamily);
        Assert.Equal(expected.GetProperty("typographicSubfamily").GetString(), names.TypographicSubfamily);
        Assert.Equal(expected.GetProperty("fullName").GetString(), names.FullName);
        Assert.Equal(expected.GetProperty("postScriptName").GetString(), names.PostScriptName);
        Assert.Equal(expected.GetProperty("version").GetString(), names.Version);

        JsonElement records = expected.GetProperty("records");
        NameTable table = names.Table!;
        Assert.Equal(records.GetArrayLength(), table.Count);
        int index = 0;
        foreach (JsonElement record in records.EnumerateArray())
        {
            NameRecord actual = table.GetRecord(index++);
            Assert.Equal(record.GetProperty("platform").GetInt32(), actual.Platform);
            Assert.Equal(record.GetProperty("encoding").GetInt32(), actual.Encoding);
            Assert.Equal(record.GetProperty("language").GetInt32(), actual.Language);
            Assert.Equal(record.GetProperty("nameId").GetInt32(), actual.NameId);
            string? value = record.TryGetProperty("value", out JsonElement text) ? text.GetString() : null;
            Assert.Equal(value, table.Decode(actual));
            if (actual.Platform == 3)
                Assert.Equal(value, names.GetName(actual.NameId, actual.Language));
        }
    }

    private static void CheckStyle(FontStyle style, JsonElement expected)
    {
        int selection = expected.GetProperty("fsSelection").GetInt32();
        Assert.Equal(expected.GetProperty("weightClass").GetInt32(), style.WeightClass);
        Assert.Equal(expected.GetProperty("widthClass").GetInt32(), style.WidthClass);
        Assert.Equal(expected.GetProperty("fsType").GetInt32(), style.EmbeddingFlags);
        Assert.Equal((selection & 0x001) != 0, style.IsItalic);
        Assert.Equal((selection & 0x020) != 0, style.IsBold);
        Assert.Equal((selection & 0x200) != 0, style.IsOblique);
        Assert.Equal(expected.GetProperty("isFixedPitch").GetInt32() != 0, style.IsMonospaced);
    }

    private static void CheckTables(FontFace face, JsonElement expected, FontCorpusFace overrides)
    {
        Dictionary<string, string> hashes = expected
            .EnumerateObject()
            .Where(table => !overrides.AbsentTables.Contains(table.Name))
            .ToDictionary(
                table => table.Name,
                table => overrides.TableHashes.TryGetValue(table.Name, out string? hash) ? hash : table.Value.GetString()!
            );
        string[] tags = [.. face.Sfnt.Tables.ToArray().Select(record => SfntTag.ToText(record.Tag))];
        Assert.Equal(hashes.Keys.Order(StringComparer.Ordinal), tags);
        foreach ((string tag, string hash) in hashes)
        {
            Assert.True(face.TryGetTable(tag, out ReadOnlyMemory<byte> table), $"no {tag} table");
            Assert.True(hash == Convert.ToHexStringLower(SHA256.HashData(table.Span)), $"the {tag} table's bytes differ");
        }
    }

    private static void CheckMetrics(FontInstance instance, JsonElement reading)
    {
        JsonElement location = reading.GetProperty("locations")[0];
        Assert.Equal("default", location.GetProperty("label").GetString());
        JsonElement raw = location.GetProperty("metrics");
        // A font of the corpus either asks for its typographic metrics or has hhea values of its own.
        bool typographic = (reading.GetProperty("style").GetProperty("fsSelection").GetInt32() & 0x80) != 0;
        FontMetrics metrics = instance.Metrics;
        Assert.Equal(Field(typographic ? "OS/2.sTypoAscender" : "hhea.ascent"), metrics.Ascender);
        Assert.Equal(Field(typographic ? "OS/2.sTypoDescender" : "hhea.descent"), metrics.Descender);
        Assert.Equal(Field(typographic ? "OS/2.sTypoLineGap" : "hhea.lineGap"), metrics.LineGap);
        Assert.Equal(Field("OS/2.sCapHeight"), metrics.CapHeight);
        Assert.Equal(Field("OS/2.sxHeight"), metrics.XHeight);
        Assert.Equal(Field("OS/2.yStrikeoutPosition"), metrics.StrikeoutPosition);
        Assert.Equal(Field("OS/2.yStrikeoutSize"), metrics.StrikeoutThickness);
        Assert.Equal(Field("post.underlinePosition"), metrics.UnderlinePosition);
        Assert.Equal(Field("post.underlineThickness"), metrics.UnderlineThickness);

        Assert.Equal(Floats(location.GetProperty("advances")), Glyphs(glyph => instance.GetAdvanceWidth(glyph)));
        Assert.Equal(Floats(location.GetProperty("leftSideBearings")), Glyphs(glyph => instance.GetLeftSideBearing(glyph)));
        // Without vmtx fontTools still gives a gvar font's glyphs heights, from phantom points it starts at 0.
        bool vertical = reading.GetProperty("tables").TryGetProperty("vmtx", out _);
        Assert.Equal(vertical ? Optional(location, "advanceHeights") : None(), Glyphs(instance.GetAdvanceHeight));
        Assert.Equal(vertical ? Optional(location, "topSideBearings") : None(), Glyphs(instance.GetTopSideBearing));
        Assert.Equal(Optional(reading, "verticalOrigins"), Glyphs(instance.GetVerticalOrigin));

        float? Field(string name) => raw.TryGetProperty(name, out JsonElement value) ? value.GetSingle() : null;

        T[] Glyphs<T>(Func<ushort, T> read) =>
            [.. Enumerable.Range(0, instance.Face.GlyphCount).Select(glyph => read((ushort)glyph))];

        float?[] Optional(JsonElement owner, string name) =>
            owner.TryGetProperty(name, out JsonElement values)
                ? [.. values.EnumerateArray().Select(value => (float?)value.GetSingle())]
                : None();

        float?[] None() => new float?[instance.Face.GlyphCount];
    }

    private static float[] Floats(JsonElement values) => [.. values.EnumerateArray().Select(value => value.GetSingle())];
}
