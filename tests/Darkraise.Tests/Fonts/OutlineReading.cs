using System.Text.Json;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

// Compares what a face sends with the outlines and boxes of its reading.
internal static class OutlineReading
{
    public static void CheckDefault(
        JsonElement reading,
        FontFace face,
        Func<int, float> tolerance,
        string context,
        CancellationToken cancellationToken
    )
    {
        JsonElement location = reading.GetProperty("locations")[0];
        Assert.Equal("default", location.GetProperty("label").GetString());
        Check(location, face.DefaultInstance, tolerance, context, cancellationToken);
    }

    public static void Check(
        JsonElement location,
        FontInstance instance,
        Func<int, float> tolerance,
        string context,
        CancellationToken cancellationToken
    )
    {
        JsonElement[] outlines = [.. location.GetProperty("outlines").EnumerateArray()];
        JsonElement[] boxes = [.. location.GetProperty("boxes").EnumerateArray()];
        Assert.Equal(outlines.Length, instance.Face.GlyphCount);
        for (int glyph = 0; glyph < outlines.Length; glyph++)
        {
            var sink = new OutlineRecorder();
            FontBounds? box = instance.GetOutline((ushort)glyph, sink, cancellationToken);

            string name = $"{context}, glyph {glyph}";
            float allowed = tolerance(glyph);
            CheckOutline(outlines[glyph], sink, allowed, name);
            if (boxes[glyph].ValueKind == JsonValueKind.Null)
            {
                Assert.True(box is null, $"{name}: the box is {box}");
                continue;
            }

            FontBounds actual = box!.Value;
            CheckValues(
                [.. boxes[glyph].EnumerateArray().Select(value => value.GetSingle())],
                [actual.XMin, actual.YMin, actual.XMax, actual.YMax],
                allowed,
                $"{name}, box"
            );
        }
    }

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
}
