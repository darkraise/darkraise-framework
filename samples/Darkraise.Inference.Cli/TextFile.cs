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
        return Decode(File.ReadAllBytes(path), path, out encoding);
    }

    /// <summary>
    /// The text of the standard input. What another program writes is read as a file is, because the console of Windows would take
    /// it for its own old encoding.
    /// </summary>
    /// <exception cref="InvalidDataException">The input has another encoding.</exception>
    internal static string ReadInput()
    {
        if (!Console.IsInputRedirected)
            return Console.In.ReadToEnd();
        using Stream input = Console.OpenStandardInput();
        using MemoryStream content = new();
        input.CopyTo(content);
        return Decode(content.ToArray(), "the standard input", out _);
    }

    private static string Decode(byte[] file, string name, out Encoding encoding)
    {
        encoding = Array.Find(MarkedEncodings, one => file.AsSpan().StartsWith(one.Preamble))
            ?? new UTF8Encoding(false, throwOnInvalidBytes: true);
        try
        {
            return encoding.GetString(file.AsSpan(encoding.Preamble.Length));
        }
        catch (DecoderFallbackException e)
        {
            throw new InvalidDataException(
                $"{name} is not valid {encoding.WebName}. It has to be UTF-8, or UTF-16 with a byte order mark.",
                e
            );
        }
    }

    /// <summary>Writes a file that is not there yet. It gets its name once it is whole.</summary>
    /// <exception cref="IOException">There is such a file, or it cannot be written.</exception>
    internal static async Task WriteNewAsync(string path, byte[] content)
    {
        string temporary = TemporaryOf(path);
        try
        {
            await File.WriteAllBytesAsync(temporary, content);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        try
        {
            File.Move(temporary, path);
        }
        // The content can be the work of hours.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"{e.Message} What was to be written is in {temporary}.", e);
        }
    }

    /// <summary>Finds out before the work whether its result can be written.</summary>
    /// <exception cref="UsageException">There is such a file or folder.</exception>
    /// <exception cref="IOException">Its folder is not there.</exception>
    /// <exception cref="UnauthorizedAccessException">Its folder takes no new file.</exception>
    internal static void RequireNew(string path)
    {
        if (Path.Exists(path))
            throw new UsageException($"{path} is there already");
        using FileStream probe = new(
            TemporaryOf(path),
            new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Options = FileOptions.DeleteOnClose,
            }
        );
    }

    private static string TemporaryOf(string path) => $"{path}.{Guid.NewGuid():N}.tmp";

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
    internal static void Write(Action<Utf8JsonWriter> write, bool isIndented = true)
    {
        ArrayBufferWriter<byte> buffer = new();
        JsonWriterOptions options = new() { Indented = isIndented, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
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
