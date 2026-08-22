namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

/// <summary>
/// Typed reads and writes over the untyped payload dictionaries on <see cref="ScriptObject"/>,
/// <see cref="ScriptLink"/> and <see cref="ScriptRect"/>. Every payload field in the corpus is one of
/// four shapes, and each is stored inconsistently — integers appear as JSON numbers and as decimal
/// strings, decimals appear with both a dot and a comma — so a caller reading the raw
/// <see cref="JsonElement"/> has to re-solve that every time.
/// </summary>
public static class ScriptPayload
{
    /// <summary>The field's text, or empty when absent. A non-string element is rendered rather than
    /// rejected: several fields appear as both a JSON string and a JSON number across the corpus.</summary>
    public static string Text(IReadOnlyDictionary<string, JsonElement> payload, string key)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.TryGetValue(key, out var value))
            return string.Empty;

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            _ => value.GetRawText(),
        };
    }

    /// <summary>The field as an integer, or <paramref name="fallback"/> when absent or unparsable.</summary>
    public static int Int(IReadOnlyDictionary<string, JsonElement> payload, string key, int fallback = 0)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.TryGetValue(key, out var value))
            return fallback;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
            return number;

        return int.TryParse(Text(payload, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? parsed
            : fallback;
    }

    /// <summary>
    /// The field as a float. Accepts both decimal separators: the corpus contains "0,5" and "0.2",
    /// written by whichever locale the authoring machine ran under, so a culture-sensitive parse
    /// silently misreads one of them.
    /// </summary>
    public static float Single(IReadOnlyDictionary<string, JsonElement> payload, string key, float fallback = 0f)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.TryGetValue(key, out var value))
            return fallback;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out float number))
            return number;

        string text = Text(payload, key).Replace(',', '.');
        return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : fallback;
    }

    /// <summary>The field as a boolean. Accepts JSON true/false, and the "0"/"1" the corpus uses.</summary>
    public static bool Bool(IReadOnlyDictionary<string, JsonElement> payload, string key)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.TryGetValue(key, out var value))
            return false;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => Int(payload, key) != 0,
        };
    }

    public static void SetText(IDictionary<string, JsonElement> payload, string key, string value)
    {
        ArgumentNullException.ThrowIfNull(payload);
        payload[key] = Element(writer => writer.WriteStringValue(value));
    }

    public static void SetInt(IDictionary<string, JsonElement> payload, string key, int value)
    {
        ArgumentNullException.ThrowIfNull(payload);
        payload[key] = Element(writer => writer.WriteNumberValue(value));
    }

    public static void SetSingle(IDictionary<string, JsonElement> payload, string key, float value)
    {
        ArgumentNullException.ThrowIfNull(payload);
        payload[key] = Element(writer => writer.WriteNumberValue(value));
    }

    public static void SetBool(IDictionary<string, JsonElement> payload, string key, bool value)
    {
        ArgumentNullException.ThrowIfNull(payload);
        payload[key] = Element(writer => writer.WriteBooleanValue(value));
    }

    /// <summary>Replace a field with a list of lines, the shape <c>.rson</c> stores code in.</summary>
    public static void SetLines(IDictionary<string, JsonElement> payload, string key, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(lines);
        payload[key] = Element(writer =>
        {
            writer.WriteStartArray();
            foreach (string line in lines)
                writer.WriteStringValue(line);
            writer.WriteEndArray();
        });
    }

    /// <summary>
    /// A code field as lines, whichever shape it was read in. <c>.rson</c> stores one array element
    /// per line; <c>.svr</c> stores a single string with the breaks embedded. Reading only one shape
    /// is a defect that has already shipped once — the compiler emitted empty code for every
    /// <c>.svr</c>-imported node, silently — so both are handled here, once, for every consumer.
    /// </summary>
    public static IReadOnlyList<string> Lines(IReadOnlyDictionary<string, JsonElement> payload, string key)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.TryGetValue(key, out var value))
            return [];

        if (value.ValueKind == JsonValueKind.Array)
        {
            var lines = new List<string>();
            foreach (var line in value.EnumerateArray())
                lines.Add(line.GetString() ?? string.Empty);
            return lines;
        }

        string text = Text(payload, key);
        if (text.Length == 0)
            return [];

        // Split on CRLF, then on any bare CR or LF left over: a handful of authored files carry a
        // lone line feed, and folding those two lines into one would show them joined in the editor.
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    }

    /// <summary>The same field as one string with CRLF breaks — the spelling the emitter uses.</summary>
    public static string JoinedText(IReadOnlyDictionary<string, JsonElement> payload, string key) =>
        string.Join("\r\n", Lines(payload, key));

    /// <summary>
    /// Build a detached <see cref="JsonElement"/>. Written through <see cref="Utf8JsonWriter"/> and
    /// re-parsed because <c>JsonSerializer.SerializeToElement</c> compiles and then throws at run time
    /// in the Modder app, which sets <c>PublishAot</c> and so disables reflection-based JSON.
    /// </summary>
    private static JsonElement Element(Action<Utf8JsonWriter> write)
    {
        var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        using var document = JsonDocument.Parse(buffer.ToArray());
        return document.RootElement.Clone();
    }
}
