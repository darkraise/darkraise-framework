using System.Text.Json;

namespace Darkraise.Llm.Http;

/// <summary>What the embedding calls of all providers have in common.</summary>
internal static class EmbeddingJson
{
    /// <summary>Checks a call and gives the model to use.</summary>
    /// <exception cref="ArgumentException">The call is wrong in itself.</exception>
    internal static string Validate(IReadOnlyList<string> texts, EmbeddingOptions? options, string clientModel)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
            throw new ArgumentException("There is no text to embed.", nameof(texts));
        if (texts.Any(text => text is null))
            throw new ArgumentException("A text is null.", nameof(texts));
        if (options?.Dimensions < 1)
            throw new ArgumentException($"{nameof(EmbeddingOptions.Dimensions)} is below 1.", nameof(options));

        var model = string.IsNullOrWhiteSpace(options?.Model) ? clientModel : options.Model;
        return string.IsNullOrWhiteSpace(model)
            ? throw new ArgumentException("Neither the call nor the client names an embedding model.", nameof(options))
            : model;
    }

    /// <summary>The error of a call that asks for what no hosted provider is sent; null when there is none.</summary>
    internal static LlmError? FindUnsupported(EmbeddingOptions? options) =>
        options?.Input is null
            ? null
            : new LlmError(
                LlmErrorKind.Unsupported,
                $"{nameof(EmbeddingOptions.Input)} is for a model of this process. Write into the texts what the provider's model wants before them."
            );

    /// <summary>Reads the vectors of an answer.</summary>
    /// <param name="vectors">The arrays of numbers, in the order of the texts.</param>
    /// <param name="count">How many texts were sent.</param>
    /// <param name="usage">What was used, or null.</param>
    /// <returns>The vectors, or an <see cref="LlmErrorKind.InvalidResponse"/>.</returns>
    internal static LlmResult<EmbeddingBatch> Read(IReadOnlyList<JsonElement> vectors, int count, TokenUsage? usage)
    {
        if (vectors.Count != count)
            return Invalid($"The answer holds {vectors.Count} vectors for {count} texts.");

        var read = new ReadOnlyMemory<float>[count];
        for (var i = 0; i < count; i++)
        {
            if (ReadVector(vectors[i]) is not { } vector)
                return Invalid($"Vector {i} of the answer is no list of numbers.");
            read[i] = vector;
        }
        return new LlmResult<EmbeddingBatch> { Value = new EmbeddingBatch(read, usage) };
    }

    /// <summary>Makes the error of an answer that is not what the provider's API describes.</summary>
    internal static LlmResult<EmbeddingBatch> Invalid(string message) =>
        new() { Error = new LlmError(LlmErrorKind.InvalidResponse, message) };

    private static float[]? ReadVector(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() == 0)
            return null;

        var vector = new float[element.GetArrayLength()];
        var i = 0;
        foreach (var number in element.EnumerateArray())
        {
            if (number.ValueKind != JsonValueKind.Number || !number.TryGetSingle(out var value) || !float.IsFinite(value))
                return null;
            vector[i++] = value;
        }
        return vector;
    }
}
