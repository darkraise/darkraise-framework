using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.TrueType;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// Every TrueType face of the sfnt and collection cases gives fontTools' outline, control box and instructions of every
/// glyph; a variable face at its default.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class TrueTypeConformanceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string>> Cases() => SfntConformanceTests.Cases();

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_glyph_gives_its_reading(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        FontFile font = FontFile.Load(FontCorpus.Read(row.File), cancellationToken: Token);
        float scaled = FontCorpus.Tolerance("scaledComposite");
        for (int i = 0; i < row.Faces.Count; i++)
        {
            if (font.Faces[i].Sfnt.TrueType is not { } glyphs)
                continue;

            using JsonDocument document = FontCorpus.ReadReference(row.Faces[i].Reference);
            JsonElement reading = document.RootElement;
            JsonElement location = reading.GetProperty("locations")[0];
            Assert.Equal("default", location.GetProperty("label").GetString());
            JsonElement[] outlines = [.. location.GetProperty("outlines").EnumerateArray()];
            JsonElement[] boxes = [.. location.GetProperty("boxes").EnumerateArray()];
            Assert.Equal(outlines.Length, font.Faces[i].GlyphCount);
            for (int glyph = 0; glyph < outlines.Length; glyph++)
            {
                var sink = new OutlineRecorder();
                FontBounds? box = font.Faces[i].DefaultInstance.GetOutline((ushort)glyph, sink, Token);

                float tolerance = IsTransformed(glyphs, glyph) ? scaled : 0;
                string context = $"{id}, face {i}, glyph {glyph}";
                CheckOutline(outlines[glyph], sink, tolerance, context);
                if (boxes[glyph].ValueKind == JsonValueKind.Null)
                {
                    Assert.True(box is null, $"{context}: the box is {box}");
                    continue;
                }

                FontBounds actual = box!.Value;
                CheckValues(
                    [.. boxes[glyph].EnumerateArray().Select(value => value.GetSingle())],
                    [actual.XMin, actual.YMin, actual.XMax, actual.YMax],
                    tolerance,
                    $"{context}, box"
                );
            }

            CheckInstructions(glyphs, outlines.Length, reading.GetProperty("instructions"));
        }
    }

    [Theory]
    [InlineData("malformed-composite-cycle")]
    [InlineData("malformed-composite-depth")]
    [InlineData("malformed-glyph-points-overrun")]
    public void A_damaged_glyph_fails_alone(string id)
    {
        FontCorpusCase row = FontCorpus.Case(id);
        FontCorpus.Require(row);
        JsonElement expect = row.Expect!.Value;
        Assert.Equal("glyph", expect.GetProperty("stage").GetString());
        int damaged = expect.GetProperty("glyph").GetInt32();
        FontFace face = FontFile.Load(FontCorpus.Read(row.File), cancellationToken: Token).Faces[0];
        var sink = new OutlineRecorder();

        Exception? raised = Record.Exception(() => face.DefaultInstance.GetOutline((ushort)damaged, sink));

        Assert.Equal(
            expect.GetProperty("exception").GetString(),
            Assert.IsAssignableFrom<FileFormatException>(raised).GetType().Name
        );
        Assert.Empty(sink.Steps);
        Assert.NotNull(face.DefaultInstance.GetOutline(1, sink, Token));
    }

    private static bool IsTransformed(TrueTypeGlyphs glyphs, int glyph) =>
        glyphs
            .Read(glyph, new GlyphWork(FontLimits.Default, Token))
            .Components.Any(part => (part.XX, part.XY, part.YX, part.YY) != (1, 0, 0, 1) || IsTransformed(glyphs, part.GlyphId));

    private static void CheckOutline(JsonElement expected, OutlineRecorder actual, float tolerance, string context)
    {
        var steps = new List<(char Operator, List<float> Values)>();
        foreach (JsonElement item in expected.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
                steps.Add((item.GetString()![0], []));
            else
                steps[^1].Values.Add(item.GetSingle());
        }

        Assert.True(
            steps.Select(step => step.Operator).SequenceEqual(actual.Steps.Select(step => step.Operator)),
            $"{context}: {actual}"
        );
        for (int i = 0; i < steps.Count; i++)
            CheckValues([.. steps[i].Values], actual.Steps[i].Values, tolerance, $"{context}, step {i}");
    }

    private static void CheckValues(float[] expected, float[] actual, float tolerance, string context)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(
                Math.Abs(expected[i] - actual[i]) <= tolerance,
                $"{context}: expected {string.Join(' ', expected)}, got {string.Join(' ', actual)}"
            );
        }
    }

    private static void CheckInstructions(TrueTypeGlyphs glyphs, int count, JsonElement expected)
    {
        Dictionary<int, string> wanted = expected
            .EnumerateObject()
            .ToDictionary(entry => int.Parse(entry.Name, CultureInfo.InvariantCulture), entry => entry.Value.GetString()!);
        for (int glyph = 0; glyph < count; glyph++)
        {
            TrueTypeGlyph parsed = glyphs.Read(glyph, new GlyphWork(FontLimits.Default, Token));
            Assert.Equal(wanted.GetValueOrDefault(glyph, ""), Convert.ToHexStringLower(parsed.Instructions.Span));
        }
    }
}
