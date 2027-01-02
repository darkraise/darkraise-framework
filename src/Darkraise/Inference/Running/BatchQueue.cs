namespace Darkraise.Inference.Running;

/// <summary>The queue of a translator's model.</summary>
/// <param name="run">Translates what waits. It is only called on the thread of the queue.</param>
/// <param name="sizes">How long texts and translations can be.</param>
internal sealed class BatchQueue(Action<IWork<SearchRequest, SearchResult>, CancellationToken> run, SearchSizes sizes)
    : WorkQueue<SearchRequest, SearchResult>(run)
{
    /// <summary>Adds texts. Each task ends when its text is done, with a result also when the model failed.</summary>
    /// <exception cref="ArgumentException">A text is empty or too long, or its limit is.</exception>
    internal Task<SearchResult>[] Add(IReadOnlyList<SearchRequest> requests)
    {
        foreach (SearchRequest request in requests)
        {
            if (request.Source.Length == 0 || request.Source.Length > sizes.Positions)
                throw new ArgumentException(
                    $"The text has {request.Source.Length} tokens, and the model takes 1 to {sizes.Positions}.",
                    nameof(requests)
                );
            if (request.Limit < 1 || request.Limit > sizes.MostTokens)
                throw new ArgumentException(
                    $"The limit is {request.Limit} tokens, and has to be from 1 to {sizes.MostTokens}.",
                    nameof(requests)
                );
        }

        return Enqueue(requests);
    }

    /// <summary>The result of a text whose model failed.</summary>
    internal static SearchResult ToResult(Exception failure) => new([], $"The model failed: {failure.Message}");

    protected override int LengthOf(SearchRequest request) => request.Source.Length;

    protected override CancellationToken TokenOf(SearchRequest request) => request.CancellationToken;

    protected override SearchResult? ResultOf(SearchRequest request, Exception failure) =>
        failure is NotFiniteNumberException or ComputeDeviceException ? ToResult(failure) : null;
}
