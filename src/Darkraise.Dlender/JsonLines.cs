using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Dlender;

/// <summary>JSON as short to read as it gets with line breaks: what fits on a line stands on one.</summary>
internal static class JsonLines
{
    private const int Width = 120;

    private static readonly JsonWriterOptions s_plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(JsonObject answer)
    {
        var text = new StringBuilder();
        Append(text, answer, 0, 0);
        return text.ToString();
    }

    /// <summary>A text, a number or a word as JSON; quotes and letters of any language as they are.</summary>
    public static string Scalar(JsonNode? value)
    {
        if (value is null)
            return "null";
        var bytes = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(bytes, s_plain))
            value.WriteTo(writer);
        return Encoding.UTF8.GetString(bytes.WrittenSpan);
    }

    private static void Append(StringBuilder text, JsonNode? node, int indent, int before)
    {
        string line = Line(node);
        bool isList = node is JsonArray;
        if (node is not (JsonObject or JsonArray) || (indent > 0 && indent + before + line.Length <= Width))
        {
            text.Append(line);
            return;
        }

        (string Title, JsonNode? Value)[] entries = Entries(node);
        text.Append(isList ? '[' : '{');
        for (int i = 0; i < entries.Length; i++)
        {
            text.Append(i == 0 ? "\n" : ",\n").Append(' ', indent + 2).Append(entries[i].Title);
            Append(text, entries[i].Value, indent + 2, entries[i].Title.Length + 1);
        }

        text.Append('\n').Append(' ', indent).Append(isList ? ']' : '}');
    }

    private static string Line(JsonNode? node)
    {
        if (node is not (JsonObject or JsonArray))
            return Scalar(node);
        string inside = string.Join(", ", Entries(node).Select(entry => entry.Title + Line(entry.Value)));
        return node is JsonArray ? $"[{inside}]"
            : inside.Length == 0 ? "{}"
            : $"{{ {inside} }}";
    }

    private static (string Title, JsonNode? Value)[] Entries(JsonNode node) =>
        node is JsonArray list
            ? [.. list.Select(value => ("", value))]
            : [.. ((JsonObject)node).Select(entry => (Scalar(JsonValue.Create(entry.Key)) + ": ", entry.Value))];
}
