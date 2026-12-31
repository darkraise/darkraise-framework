using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Llm.Http;

/// <summary>Makes the JSON of a request, and the steps between nodes and elements that the codecs share.</summary>
internal static class JsonBody
{
    // The default encoder writes every letter outside ASCII as six bytes. No body is put into HTML.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Writes a body.</summary>
    /// <param name="body">What the codec wrote. The extra members are merged into it.</param>
    /// <param name="extra">
    /// <see cref="ChatOptions.ExtraBody"/>: objects are merged, anything else replaces, null removes. It is not changed.
    /// </param>
    /// <returns>The JSON in UTF-8.</returns>
    internal static byte[] Write(JsonObject body, JsonObject? extra = null)
    {
        if (extra is not null)
            Merge(body, extra);
        return WriteUtf8(body).ToArray();
    }

    /// <summary>Writes a value as text, such as a schema for the instructions.</summary>
    internal static string ToText(JsonNode node) => Encoding.UTF8.GetString(WriteUtf8(node));

    /// <summary>Makes an element of an object that was put together from a stream.</summary>
    /// <exception cref="JsonException">The object is nested deeper than 64 levels.</exception>
    internal static JsonElement ToElement(JsonObject node) =>
        JsonSerializer.SerializeToElement(node, LlmJsonContext.Default.JsonObject);

    /// <summary>Makes a node of an element, such as of <see cref="ProviderContent.Json"/>.</summary>
    /// <returns>The node, or null for JSON's <c>null</c>.</returns>
    internal static JsonNode? ToNode(JsonElement element) =>
        element.ValueKind switch
        {
            JsonValueKind.Object => JsonObject.Create(element),
            JsonValueKind.Array => JsonArray.Create(element),
            _ => JsonValue.Create(element),
        };

    /// <summary>
    /// Makes the object that most providers take as the arguments of a call. What a model wrote instead is wrapped as Anthropic's
    /// documentation wraps it, so that the model still reads what it did.
    /// </summary>
    /// <param name="arguments">What a model wrote.</param>
    internal static JsonObject ToArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
            return [];
        try
        {
            var read = JsonText.Parse(arguments);
            if (read.ValueKind == JsonValueKind.Object)
                return JsonObject.Create(read)!;
        }
        catch (JsonException) { }
        return new JsonObject { ["INVALID_JSON"] = arguments };
    }

    /// <summary>Makes the base64 text of a file. The bytes are encoded only when the body is written.</summary>
    internal static JsonNode ToBase64(ReadOnlyMemory<byte> data) =>
        JsonValue.Create(data, LlmJsonContext.Default.ReadOnlyMemoryByte)!;

    /// <summary>Merges members into an object: objects are merged, anything else replaces, null removes.</summary>
    /// <param name="target">The object that is changed.</param>
    /// <param name="extra">The members. They are copied and not changed.</param>
    internal static void Merge(JsonObject target, JsonObject extra)
    {
        foreach (var (name, value) in extra)
        {
            if (value is null)
            {
                target.Remove(name);
            }
            else if (value is JsonObject from)
            {
                // Merged into an empty object too, because null means "remove" at every depth.
                if (target[name] is not JsonObject into)
                    target[name] = into = [];
                Merge(into, from);
            }
            else
            {
                target[name] = value.DeepClone();
            }
        }
    }

    private static ReadOnlySpan<byte> WriteUtf8(JsonNode node)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
            node.WriteTo(writer);
        return buffer.WrittenSpan;
    }
}
