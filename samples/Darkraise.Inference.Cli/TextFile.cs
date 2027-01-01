using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Darkraise.Inference.Cli;

/// <summary>Reads and writes texts. A file is UTF-8, or has a byte order mark of UTF-8, UTF-16 or UTF-32.</summary>
internal static class TextFile
{
    private static readonly Encoding[] MarkedEncodings =
    [
        new UTF8Encoding(true, throwOnInvalidBytes: true),
        new UTF32Encoding(false, true, throwOnInvalidCharacters: true),
        new UTF32Encoding(true, true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(false, true, throwOnInvalidBytes: true),
        new UnicodeEncoding(true, true, throwOnInvalidBytes: true),
    ];

    internal static bool IsJson(string path) => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase);

    /// <summary>The text of a file and its encoding, which writes the byte order mark if the file has one.</summary>
    /// <exception cref="InvalidDataException">The file has another encoding.</exception>
    internal static string Read(string path, out Encoding encoding)
    {
        byte[] file = File.ReadAllBytes(path);
        encoding = Array.Find(MarkedEncodings, one => file.AsSpan().StartsWith(one.Preamble))
            ?? new UTF8Encoding(false, throwOnInvalidBytes: true);
        try
        {
            return encoding.GetString(file.AsSpan(encoding.Preamble.Length));
        }
        catch (DecoderFallbackException e)
        {
            throw new InvalidDataException(
                $"{path} is not valid {encoding.WebName}. A file has to be UTF-8, or UTF-16 with a byte order mark.",
                e
            );
        }
    }

    /// <summary>Writes a file that is not there yet. It gets its name once it is whole.</summary>
    /// <exception cref="IOException">There is such a file, or it cannot be written.</exception>
    internal static async Task WriteNewAsync(string path, byte[] content)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, content);
            File.Move(temporary, path);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    /// <exception cref="UsageException">There is such a file.</exception>
    internal static void RequireNew(string path)
    {
        if (File.Exists(path))
            throw new UsageException($"there is a file {path} already");
    }

    /// <summary>A list of texts, the names of an object, or the lines of a file that is no JSON.</summary>
    internal static List<string> ReadTexts(string path)
    {
        if (!IsJson(path))
            return ReadLines(new StringReader(Read(path, out _)));
        using JsonDocument file = JsonDocument.Parse(Read(path, out _));
        return file.RootElement.ValueKind == JsonValueKind.Object
            ? [.. file.RootElement.EnumerateObject().Select(pair => pair.Name)]
            : [.. Expect(file.RootElement, JsonValueKind.Array).EnumerateArray().Select(ReadString)];
    }

    internal static List<string> ReadLines(TextReader reader)
    {
        List<string> lines = [];
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }

    /// <summary>An object of texts and their translations.</summary>
    internal static List<(string Text, string Translation)> ReadPairs(string path)
    {
        using JsonDocument file = JsonDocument.Parse(Read(path, out _));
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
