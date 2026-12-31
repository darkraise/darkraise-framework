using System.Text.Json;

namespace Darkraise.Llm.Http;

/// <summary>Reads a list of models that a provider gives in pages.</summary>
internal static class ModelPages
{
    internal const int MaxPages = 100;

    /// <summary>Reads all pages.</summary>
    /// <param name="transport">What sends the requests.</param>
    /// <param name="pathOf">Gives the address of a page; its argument is the mark of the page, or null for the first.</param>
    /// <param name="read">Gives the models of a page and the mark of the next one, or null after the last.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <returns>The models of all pages; or the first error, for which no list is given that would lack models.</returns>
    internal static async Task<LlmResult<IReadOnlyList<ModelInfo>>> ReadAsync(
        LlmTransport transport,
        Func<string?, string> pathOf,
        Func<JsonElement, (IEnumerable<ModelInfo> Models, string? Next)> read,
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
            models.AddRange(page);
            if (string.IsNullOrEmpty(next))
                return new LlmResult<IReadOnlyList<ModelInfo>> { Value = models };
            if (!marks.Add(next))
                return Invalid("The list of models leads back to a page that was already read.");
            mark = next;
        }
        return Invalid($"The list of models has more than {MaxPages} pages.");
    }

    private static LlmResult<IReadOnlyList<ModelInfo>> Invalid(string message) =>
        new() { Error = new LlmError(LlmErrorKind.InvalidResponse, message) };
}
