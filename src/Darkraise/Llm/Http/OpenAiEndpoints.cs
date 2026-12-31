using System.Text.Json;
using System.Text.Json.Nodes;

namespace Darkraise.Llm.Http;

/// <summary>The calls beside chat that OpenAI has and that the compatible servers copy.</summary>
internal static class OpenAiEndpoints
{
    /// <summary>Gets one vector for each text.</summary>
    /// <param name="transport">What sends the request.</param>
    /// <param name="texts">The texts.</param>
    /// <param name="options">The options of the call, or null.</param>
    /// <param name="clientModel">The embedding model of the client; may be empty.</param>
    /// <param name="dimensionsField">What the server calls <see cref="EmbeddingOptions.Dimensions"/>.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    internal static async Task<LlmResult<EmbeddingBatch>> EmbedAsync(
        LlmTransport transport,
        IReadOnlyList<string> texts,
        EmbeddingOptions? options,
        string clientModel,
        string dimensionsField,
        CancellationToken cancellationToken
    )
    {
        var model = EmbeddingJson.Validate(texts, options, clientModel);
        var body = new JsonObject
        {
            ["model"] = model,
            ["input"] = new JsonArray([.. texts.Select(text => JsonValue.Create(text))]),
        };
        if (options?.Dimensions is { } dimensions)
            body[dimensionsField] = dimensions;

        var answer = await transport
            .SendAsync(HttpMethod.Post, "embeddings", JsonBody.Write(body), model, cancellationToken)
            .ConfigureAwait(false);
        return answer.IsSuccessful
            ? ReadEmbeddings(answer.Value, texts.Count)
            : new LlmResult<EmbeddingBatch> { Error = answer.Error };
    }

    /// <summary>Gets the models that the key can use.</summary>
    internal static Task<LlmResult<IReadOnlyList<ModelInfo>>> ListModelsAsync(
        LlmTransport transport,
        CancellationToken cancellationToken
    ) =>
        ModelPages.ReadAsync(
            transport,
            after => after is null ? "models" : $"models?after={Uri.EscapeDataString(after)}",
            ReadModels,
            cancellationToken
        );

    private static LlmResult<EmbeddingBatch> ReadEmbeddings(JsonElement answer, int count)
    {
        if (JsonText.Member(answer, "data", JsonValueKind.Array) is not { } data)
            return EmbeddingJson.Invalid("The answer holds no list of vectors.");

        // The order of the list says nothing; a server that leaves the index out has only the order.
        var vectors = new SortedDictionary<long, JsonElement>();
        var position = 0;
        foreach (var item in data.EnumerateArray())
        {
            var index = JsonText.Long(item, "index") ?? position;
            if (index < 0 || index >= count || !vectors.TryAdd(index, JsonText.Member(item, "embedding") ?? default))
                return EmbeddingJson.Invalid(
                    $"The answer holds a vector for text {index} that was not asked for, or a second one."
                );
            position++;
        }

        var usage =
            JsonText.Member(answer, "usage") is { } used && JsonText.Long(used, "prompt_tokens") is { } tokens
                ? new TokenUsage { InputTokens = tokens }
                : null;
        return EmbeddingJson.Read([.. vectors.Values], count, usage);
    }

    private static (IEnumerable<ModelInfo> Models, string? Next) ReadModels(JsonElement page)
    {
        var models = new List<ModelInfo>();
        if (JsonText.Member(page, "data", JsonValueKind.Array) is { } data)
        {
            foreach (var entry in data.EnumerateArray())
            {
                if (JsonText.String(entry, "id") is { Length: > 0 } id)
                    models.Add(
                        new ModelInfo(id, entry)
                        {
                            DisplayName = JsonText.String(entry, "name"),
                            ContextLength = JsonText.Long(entry, "context_length")
                                ?? JsonText.Long(entry, "context_window")
                                ?? JsonText.Long(entry, "max_model_len")
                                ?? JsonText.Long(entry, "max_context_length"),
                            MaxOutputTokens = JsonText.Long(entry, "max_completion_tokens"),
                        }
                    );
            }
        }
        var hasMore = JsonText.Member(page, "has_more", JsonValueKind.True) is not null;
        return (models, hasMore ? JsonText.String(page, "last_id") : null);
    }
}
