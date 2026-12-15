using System.Text.Json;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every variable case gives fontTools' axes and named instances, and at its default, at each named instance and at two
/// other locations fontTools' normalized coordinates, metrics and advances, and for TrueType its outlines and control boxes.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class VariableConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        (
            (string[])["roboto-flex", "small-flex", "synth-avar2", "noto-sans-jp-cff2", "small-jp-cff2", "synth-cff2-vsindex"]
        ).Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void Axes_and_named_instances_give_their_reading(string id)
    {
        FontFace face = Load(id, out JsonDocument document);
        using JsonDocument _ = document;
        JsonElement[] axes = [.. document.RootElement.GetProperty("axes").EnumerateArray()];
        JsonElement[] named = [.. document.RootElement.GetProperty("namedInstances").EnumerateArray()];

        Assert.Equal(axes.Length, face.Axes.Count);
        foreach ((JsonElement expected, FontAxis axis) in axes.Zip(face.Axes))
        {
            Assert.Equal(expected.GetProperty("tag").GetString(), axis.Tag);
            Assert.Equal(expected.GetProperty("min").GetSingle(), axis.Minimum);
            Assert.Equal(expected.GetProperty("default").GetSingle(), axis.Default);
            Assert.Equal(expected.GetProperty("max").GetSingle(), axis.Maximum);
            Assert.Equal(expected.GetProperty("nameId").GetInt32(), axis.NameId);
            Assert.Equal((expected.GetProperty("flags").GetInt32() & 1) != 0, axis.IsHidden);
        }

        Assert.Equal(named.Length, face.NamedInstances.Count);
        foreach ((JsonElement expected, FontNamedInstance instance) in named.Zip(face.NamedInstances))
        {
            int postScriptName = expected.GetProperty("postScriptNameId").GetInt32();
            Assert.Equal(expected.GetProperty("subfamilyNameId").GetInt32(), instance.SubfamilyNameId);
            Assert.Equal(postScriptName == 0xFFFF ? null : postScriptName, instance.PostScriptNameId);
            Assert.Equal(
                axes.Select(axis => axis.GetProperty("tag").GetString()!)
                    .Select(tag => new FontVariation(tag, expected.GetProperty("coordinates").GetProperty(tag).GetSingle())),
                instance.Variations
            );
        }

        using IByteSource source = ByteSource.FromMemory(FontCorpus.Read(FontCorpus.Case(id).File));
        Assert.Equal(face.Axes, Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token)).Axes);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_location_gives_its_reading(string id)
    {
        FontFace face = Load(id, out JsonDocument document);
        using JsonDocument _ = document;
        JsonElement reading = document.RootElement;
        float tolerance = FontCorpus.Tolerance("variation");
        float normalizedTolerance = FontCorpus.Tolerance("normalized");
        JsonElement[] locations = [.. reading.GetProperty("locations").EnumerateArray()];
        Assert.True(locations.Length >= 4, $"{id} records {locations.Length} locations");
        int named = 0;
        foreach (JsonElement location in locations)
        {
            string label = location.GetProperty("label").GetString()!;
            string context = $"{id}, {label}";
            FontInstance instance = face.CreateInstance([
                .. location
                    .GetProperty("user")
                    .EnumerateObject()
                    .Select(axis => new FontVariation(axis.Name, axis.Value.GetSingle())),
            ]);
            if (label.StartsWith("instance-", StringComparison.Ordinal))
            {
                FontInstance byName = face.CreateInstance([.. face.NamedInstances[named++].Variations]);
                Assert.Equal(instance.Location.ToArray(), byName.Location.ToArray());
            }

            JsonElement normalized = location.GetProperty("normalized");
            for (int axis = 0; axis < face.Axes.Count; axis++)
            {
                float expected = normalized.GetProperty(face.Axes[axis].Tag).GetSingle();
                Assert.Equal(expected, instance.Location[axis], normalizedTolerance);
            }

            CheckMetrics(reading, location.GetProperty("metrics"), instance, tolerance);
            CheckAdvances(reading, location, instance, tolerance, context);
            // The outlines of CFF2 fonts are not read yet.
            if (face.Format == FontFormat.TrueType)
            {
                CheckSideBearings(location, instance, tolerance, context);
                OutlineReading.Check(location, instance, _ => tolerance, context, Token);
            }
        }

        Assert.Equal(face.NamedInstances.Count, named);
    }

    private static FontFace Load(string id, out JsonDocument reference)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        reference = FontCorpus.ReadReference(Assert.Single(row.Faces).Reference);
        return Assert.Single(FontCorpus.LoadFont(row, Token).Faces);
    }

    private static void CheckMetrics(JsonElement reading, JsonElement raw, FontInstance instance, float tolerance)
    {
        bool typographic = (reading.GetProperty("style").GetProperty("fsSelection").GetInt32() & 0x80) != 0;
        FontMetrics metrics = instance.Metrics;
        Check(typographic ? "OS/2.sTypoAscender" : "hhea.ascent", metrics.Ascender);
        Check(typographic ? "OS/2.sTypoDescender" : "hhea.descent", metrics.Descender);
        Check(typographic ? "OS/2.sTypoLineGap" : "hhea.lineGap", metrics.LineGap);
        Check("OS/2.sCapHeight", metrics.CapHeight);
        Check("OS/2.sxHeight", metrics.XHeight);
        Check("OS/2.yStrikeoutPosition", metrics.StrikeoutPosition);
        Check("OS/2.yStrikeoutSize", metrics.StrikeoutThickness);
        Check("post.underlinePosition", metrics.UnderlinePosition);
        Check("post.underlineThickness", metrics.UnderlineThickness);

        void Check(string field, float? actual) =>
            Assert.True(
                Math.Abs(raw.GetProperty(field).GetSingle() - actual!.Value) <= tolerance,
                $"{field}: expected {raw.GetProperty(field)}, got {actual}"
            );
    }

    // fontTools rounds the advances it takes from gvar, which it does for a TrueType font without HVAR.
    private static void CheckAdvances(
        JsonElement reading,
        JsonElement location,
        FontInstance instance,
        float tolerance,
        string context
    )
    {
        JsonElement tables = reading.GetProperty("tables");
        bool isRounded = tables.TryGetProperty("gvar", out _) && !tables.TryGetProperty("HVAR", out _);
        JsonElement advances = location.GetProperty("advances");
        bool isVertical = tables.TryGetProperty("vmtx", out _);
        for (int glyph = 0; glyph < instance.Face.GlyphCount; glyph++)
        {
            string name = $"{context}, glyph {glyph}";
            float allowed = isRounded ? 0.5f + tolerance : tolerance;
            Near(advances[glyph].GetSingle(), instance.GetAdvanceWidth((ushort)glyph), allowed, name);
            float? height = instance.GetAdvanceHeight((ushort)glyph);
            Assert.Equal(isVertical, height is not null);
            if (isVertical)
                Near(location.GetProperty("advanceHeights")[glyph].GetSingle(), height!.Value, tolerance, name);
        }
    }

    // fontTools rounds the side bearings, and reads a composite glyph's from its parts at their default, so the left edge of
    // the recorded box stands in for that.
    private static void CheckSideBearings(JsonElement location, FontInstance instance, float tolerance, string context)
    {
        JsonElement bearings = location.GetProperty("leftSideBearings");
        JsonElement boxes = location.GetProperty("boxes");
        for (int glyph = 0; glyph < instance.Face.GlyphCount; glyph++)
        {
            string name = $"{context}, glyph {glyph}";
            float bearing = instance.GetLeftSideBearing((ushort)glyph);
            if (boxes[glyph].ValueKind == JsonValueKind.Null)
            {
                Near(bearings[glyph].GetSingle(), bearing, 0, name);
                continue;
            }

            Near(boxes[glyph][0].GetSingle(), bearing, tolerance, name);
            if (instance.Face.Sfnt.TrueType!.Read(glyph, new GlyphWork(FontLimits.Default, Token)).Components.Length == 0)
                Near(bearings[glyph].GetSingle(), bearing, 0.5f + tolerance, name);
        }
    }

    private static void Near(float expected, float actual, float allowed, string name) =>
        Assert.True(Math.Abs(expected - actual) <= allowed, $"{name}: expected {expected}, got {actual}");
}
