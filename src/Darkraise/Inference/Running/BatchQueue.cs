namespace Darkraise.Inference.Running;

/// <summary>The queue of a translator's model.</summary>
/// <param name="run">Translates texts together. It is only called on the thread of the queue.</param>
/// <param name="sizes">What a batch can hold.</param>
internal sealed class BatchQueue(Func<IReadOnlyList<SearchRequest>, CancellationToken, SearchResult?[]> run, SearchSizes sizes)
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

    protected override int LengthOf(SearchRequest request) => request.Source.Length;

    protected override CancellationToken TokenOf(SearchRequest request) => request.CancellationToken;

    protected override int CountBatch(IEnumerable<SearchRequest> requests)
    {
        int sourceRows = 0,
            cacheRows = 0;
        return requests
            .Take(SequenceModel.MostTexts)
            .TakeWhile(request =>
                (sourceRows += request.Source.Length) <= sizes.SourceRows
                && (cacheRows += request.Limit * sizes.Beams) <= sizes.CacheRows
            )
            .Count();
    }

    protected override SearchResult? ResultOf(Exception failure) =>
        failure is NotFiniteNumberException or ComputeDeviceException
            ? new SearchResult([], $"The model failed: {failure.Message}")
            : null;
}
