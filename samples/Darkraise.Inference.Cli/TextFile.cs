using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Darkraise.Inference.Cli;

/// <summary>Reads and writes texts. A file is UTF-8, or UTF-16 with a byte order mark.</summary>
internal static class TextFile
{
    internal static bool IsJson(string path) => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    /// <summary>A list of texts, the names of an object, or the lines of a file that is no JSON.</summary>
    internal static List<string> ReadTexts(string path)
    {
        if (!IsJson(path))
            return [.. File.ReadLines(path)];
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(path));
        return file.RootElement.ValueKind == JsonValueKind.Object
            ? [.. file.RootElement.EnumerateObject().Select(pair => pair.Name)]
            : [.. Expect(file.RootElement, JsonValueKind.Array).EnumerateArray().Select(ReadString)];
    }

    /// <summary>An object of texts and their translations.</summary>
    internal static List<(string Text, string Translation)> ReadPairs(string path)
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(path));
        return
        [
            .. Expect(file.RootElement, JsonValueKind.Object)
                .EnumerateObject()
                .Select(pair => (pair.Name, ReadString(pair.Value))),
        ];
    }

    /// <summary>Writes a JSON value to the standard output.</summary>
    internal static void Write(Action<Utf8JsonWriter> write)
    {
        ArrayBufferWriter<byte> buffer = new();
        JsonWriterOptions options = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using (Utf8JsonWriter writer = new(buffer, options))
            write(writer);
        Console.Out.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private static string ReadString(JsonElement element) => Expect(element, JsonValueKind.String).GetString()!;

    private static JsonElement Expect(JsonElement element, JsonValueKind kind) =>
        element.ValueKind == kind
            ? element
            : throw new JsonException($"The JSON file has a value of the kind {element.ValueKind} in the place of {kind}.");
}
