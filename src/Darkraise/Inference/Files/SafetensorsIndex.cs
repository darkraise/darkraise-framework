using System.Text.Json;
using Darkraise.Imaging;

namespace Darkraise.Inference.Files;

/// <summary>Says in which file each weight of a model lies, as <c>model.safetensors.index.json</c> does.</summary>
/// <param name="Files">The names of the files, each a plain one of the same folder.</param>
/// <param name="Places">The number of its file for each weight.</param>
internal sealed record SafetensorsIndex(IReadOnlyList<string> Files, IReadOnlyDictionary<string, int> Places)
{
    internal const string FileName = "model.safetensors.index.json";
    private const string Extension = ".safetensors";

    /// <exception cref="FileFormatException">The index is damaged or over a limit, or names something that is no plain file.</exception>
    internal static SafetensorsIndex Read(byte[] json, InferenceLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            Utf8JsonReader reader = new(json);
            SafetensorsIndex? index = null;
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw Damaged("it is no JSON object");
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool isMap = reader.ValueTextEquals("weight_map"u8);
                reader.Read();
                if (!isMap)
                    reader.Skip();
                else if (index is null)
                    index = ReadMap(ref reader, limits, cancellationToken);
                else
                    throw Damaged("it has two maps of the weights");
            }

            reader.Read();
            return index ?? throw Damaged("it has no map of the weights");
        }
        // The last one is for a text with half of a surrogate pair.
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new MalformedFileException($"The {FileName} is damaged: {e.Message}", e);
        }
    }

    private static SafetensorsIndex ReadMap(
        ref Utf8JsonReader reader,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (reader.TokenType != JsonTokenType.StartObject)
            throw Damaged("its map of the weights is no JSON object");
        List<string> files = [];
        Dictionary<string, int> numbers = new(StringComparer.Ordinal),
            places = new(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (places.Count == limits.MaxTensors)
                throw new InferenceLimitExceededException(
                    $"The {FileName} has more weights than the {limits.MaxTensors} that are allowed."
                );
            string weight = reader.GetString()!;
            reader.Read();
            if (reader.TokenType != JsonTokenType.String)
                throw Damaged($"it has no file for the weight {FileCursor.Quote(weight)}");
            string file = reader.GetString()!;
            if (!numbers.TryGetValue(file, out int number))
            {
                if (!IsPlain(file))
                    throw Damaged($"it names {FileCursor.Quote(file)}, which is no plain name of a safetensors file");
                number = files.Count;
                numbers.Add(file, number);
                files.Add(file);
            }

            if (!places.TryAdd(weight, number))
                throw Damaged($"the weight {FileCursor.Quote(weight)} is there twice");
        }

        return files.Count > 0 ? new SafetensorsIndex(files, places) : throw Damaged("its map of the weights is empty");
    }

    // A colon starts a stream or follows a drive on Windows.
    private static bool IsPlain(string file) =>
        file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
        && !file.Any(c => c is '/' or '\\' or ':' || char.IsControl(c));

    private static MalformedFileException Damaged(string why) => new($"The {FileName} is damaged: {why}.");
}
