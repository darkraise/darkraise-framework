using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

/// <summary>Texts that wait for a search, without a queue and its thread.</summary>
internal sealed class WaitingTexts(IEnumerable<SearchRequest> requests) : IWork<SearchRequest, SearchResult>
{
    private int _taken;

    internal WorkItem<SearchRequest, SearchResult>[] Items { get; } =
    [.. requests.Select(request => new WorkItem<SearchRequest, SearchResult>(request, request.CancellationToken))];

    /// <summary>How many texts each call gave that gave any.</summary>
    internal List<int> Taken { get; } = [];

    public IReadOnlyList<WorkItem<SearchRequest, SearchResult>> Take(Func<SearchRequest, bool> fits)
    {
        WorkItem<SearchRequest, SearchResult>[] taken = [.. Items.Skip(_taken).TakeWhile(item => fits(item.Request))];
        _taken += taken.Length;
        if (taken.Length > 0)
            Taken.Add(taken.Length);
        return taken;
    }
}

internal static class BeamSearchExtensions
{
    /// <summary>Translates texts; null for one whose caller gave up.</summary>
    internal static SearchResult?[] Run(
        this BeamSearch search,
        IReadOnlyList<SearchRequest> requests,
        CancellationToken cancellationToken
    )
    {
        WaitingTexts texts = new(requests);
        search.Run(texts, cancellationToken);
        Assert.All(texts.Items, item => Assert.True(item.Task.IsCompleted));
        return [.. texts.Items.Select(item => item.Task.IsCanceled ? null : item.Task.Result)];
    }
}
