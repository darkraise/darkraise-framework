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
        if (folder.ReadFile(name) is not { } json)
            return;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new MalformedFileException($"The {name} of the model is no JSON object.");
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
