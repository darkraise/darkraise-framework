using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Architectures;

/// <summary>Reads the small JSON files beside the weights of a model.</summary>
internal static class ModelJson
{
    internal const string TokenizerFile = "tokenizer_config.json";

    /// <summary>Gives the object of a file to a reader, when the file is there.</summary>
    /// <exception cref="FileFormatException">The file is damaged or over the limit.</exception>
    internal static void Read(ModelFolder folder, string name, Action<JsonElement> read)
    {
        if (folder.ReadFile(name) is { } json)
            Read(name, json, JsonValueKind.Object, read);
    }

    /// <summary>Gives the object or the list of a file to a reader.</summary>
    /// <param name="name">The name of the file, for the errors.</param>
    /// <param name="json">Its content.</param>
    /// <param name="kind">What it has to be, an object or an array.</param>
    /// <param name="read">The reader.</param>
    /// <exception cref="FileFormatException">The file is damaged.</exception>
    internal static void Read(string name, byte[] json, JsonValueKind kind, Action<JsonElement> read)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != kind)
                throw new MalformedFileException(
                    $"The {name} of the model is no JSON {(kind == JsonValueKind.Array ? "array" : "object")}."
                );
            read(document.RootElement);
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"The {name} of the model is damaged: {e.Message}", e);
        }
    }

    /// <summary>
    /// The text of a special token that <see cref="TokenizerFile"/> names, which is a text or an object with one; null for none.
    /// </summary>
    internal static string? SpecialToken(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement token))
            return null;
        if (token.ValueKind == JsonValueKind.Object && token.TryGetProperty("content", out JsonElement content))
            token = content;
        return token.ValueKind == JsonValueKind.String ? token.GetString() : null;
    }
}
