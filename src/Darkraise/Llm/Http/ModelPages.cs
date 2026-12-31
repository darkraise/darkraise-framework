using System.Text.Json;

namespace Darkraise.Llm.Http;

/// <summary>Reads a list of models that a provider gives in pages.</summary>
internal static class ModelPages
{
    internal const int MaxPages = 100;

    /// <summary>Reads all pages.</summary>
    /// <param name="transport">What sends the requests.</param>
    /// <param name="pathOf">Gives the address of a page; its argument is the mark of the page, or null for the first.</param>
    /// <param name="read">Reads a page.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <returns>The models of all pages; or the first error, for which no list is given that would lack models.</returns>
    internal static async Task<LlmResult<IReadOnlyList<ModelInfo>>> ReadAsync(
        LlmTransport transport,
        Func<string?, string> pathOf,
        Func<JsonElement, ModelPage> read,
        CancellationToken cancellationToken
    )
    {
        var models = new List<ModelInfo>();
        var marks = new HashSet<string>(StringComparer.Ordinal);
        string? mark = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var answer = await transport
                .SendAsync(HttpMethod.Get, pathOf(mark), null, null, cancellationToken)
                .ConfigureAwait(false);
            if (!answer.IsSuccessful)
                return new LlmResult<IReadOnlyList<ModelInfo>> { Error = answer.Error };

            var (page, next) = read(answer.Value);
            if (page is null)
                return Invalid("The answer holds no list of models.");
            if (next is "")
                return Invalid("The list of models goes on, but the answer does not say where.");
            models.AddRange(page);
            if (next is null)
                return new LlmResult<IReadOnlyList<ModelInfo>> { Value = models };
            if (!marks.Add(next))
                return Invalid("The list of models leads back to a page that was already read.");
            mark = next;
        }
        return Invalid($"The list of models has more than {MaxPages} pages.");
    }

    /// <summary>Reads a page in the form of OpenAI, which Anthropic has too; some compatible servers give the bare list.</summary>
    /// <param name="page">The page.</param>
    /// <param name="readModel">Reads one model from its id and its entry.</param>
    internal static ModelPage ReadData(JsonElement page, Func<string, JsonElement, ModelInfo> readModel)
    {
        var list = page.ValueKind == JsonValueKind.Array ? page : JsonText.Member(page, "data", JsonValueKind.Array);
        if (list is not { } entries)
            return new ModelPage(null, null);

        var models = new List<ModelInfo>();
        foreach (var entry in entries.EnumerateArray())
        {
            if (JsonText.String(entry, "id") is { Length: > 0 } id)
                models.Add(readModel(id, entry));
        }
        var hasMore = JsonText.Member(page, "has_more", JsonValueKind.True) is not null;
        return new ModelPage(models, hasMore ? JsonText.String(page, "last_id") ?? "" : null);
    }

    private static LlmResult<IReadOnlyList<ModelInfo>> Invalid(string message) =>
        new() { Error = new LlmError(LlmErrorKind.InvalidResponse, message) };
}

/// <summary>One page of a list of models.</summary>
/// <param name="Models">The models, or null when the answer holds no list of them.</param>
/// <param name="Next">The mark of the next page; null after the last; empty when there is one that the answer does not name.</param>
internal readonly record struct ModelPage(IReadOnlyList<ModelInfo>? Models, string? Next);
