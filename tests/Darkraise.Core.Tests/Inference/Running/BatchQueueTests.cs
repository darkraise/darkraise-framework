using Darkraise.Inference;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class BatchQueueTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    // At most 32 texts, 400 tokens of texts, and 4000 of 2 translations for each.
    private static readonly SearchSizes Sizes = new(Beams: 2, MostTokens: 512, CacheRows: 4000, SourceRows: 400, Positions: 400);

    private readonly List<int[]> _batches = [];
    private readonly SemaphoreSlim _started = new(0);
    private readonly SemaphoreSlim _go = new(0);
    private readonly BatchQueue _queue;
    private Exception? _failure;

    public BatchQueueTests() => _queue = new BatchQueue(Run, Sizes);

    public void Dispose()
    {
        _go.Release(1000);
        _queue.Dispose();
        _started.Dispose();
        _go.Dispose();
    }

    [Fact]
    public async Task Calls_that_come_while_a_batch_runs_share_the_next_one()
    {
        Task<SearchResult> first = Add(5)[0];
        await Started();
        Task<SearchResult>[][] others = await Task.WhenAll(Enumerable.Range(1, 31).Select(i => Task.Run(() => Add(i))));
        _go.Release(10);

        SearchResult[] results = await Task.WhenAll(others.SelectMany(call => call).Prepend(first))
            .WaitAsync(Patience, Cancellation);

        Assert.Equal([5, .. Enumerable.Range(1, 31)], results.Select(result => (int)result.Hypotheses[0].Score));
        // 496 tokens are more than one batch holds. The call that came first decides which of the two is the next.
        Assert.Equal([5], _batches[0]);
        Assert.Equal([14, 17], _batches.Skip(1).Select(batch => batch.Length).Order());
        Assert.Contains(_batches, batch => batch.SequenceEqual(Enumerable.Range(15, 17).Reverse()));
    }

    [Fact]
    public async Task A_batch_holds_what_the_sizes_allow()
    {
        _go.Release(100);

        await Task.WhenAll(Add([.. Enumerable.Repeat(1, 70)])).WaitAsync(Patience, Cancellation);
        Assert.Equal([32, 32, 6], _batches.Select(batch => batch.Length));

        _batches.Clear();
        await Task.WhenAll(Add([400, 200, 200, 1])).WaitAsync(Patience, Cancellation);
        Assert.Equal(
            [
                [400],
                [200, 200],
                [1],
            ],
            _batches
        );

        _batches.Clear();
        SearchRequest[] requests = [.. Enumerable.Range(1, 9).Reverse().Select(i => new SearchRequest(new int[i], 500))];
        await Task.WhenAll(_queue.Add(requests)).WaitAsync(Patience, Cancellation);
        Assert.Equal([4, 4, 1], _batches.Select(batch => batch.Length));
    }

    [Fact]
    public async Task The_text_that_waits_longest_is_in_the_next_batch()
    {
        Task<SearchResult> first = Add(9)[0];
        await Started();
        Task<SearchResult> old = Add(1)[0];
        Task<SearchResult>[] longer = Add([.. Enumerable.Repeat(300, 5)]);
        _go.Release(100);

        await Task.WhenAll([first, old, .. longer]).WaitAsync(Patience, Cancellation);

        Assert.Equal([9], _batches[0]);
        Assert.Contains(1, _batches[1]);
    }

    [Fact]
    public async Task A_text_whose_caller_gives_up_is_not_translated()
    {
        using CancellationTokenSource stop = new();
        Task<SearchResult> running = _queue.Add([new SearchRequest(new int[3], 9) { CancellationToken = stop.Token }])[0];
        await Started();
        Task<SearchResult>[] waiting = _queue.Add([
            new SearchRequest(new int[4], 9) { CancellationToken = stop.Token },
            new SearchRequest(new int[2], 9),
        ]);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running.WaitAsync(Patience, Cancellation));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting[0].WaitAsync(Patience, Cancellation));
        _go.Release(10);
        await waiting[1].WaitAsync(Patience, Cancellation);
        Assert.Equal(
            [
                [3],
                [2],
            ],
            _batches
        );
    }

    [Fact]
    public async Task A_failure_of_the_model_is_a_result_and_the_queue_goes_on()
    {
        _go.Release(10);
        _failure = new NotFiniteNumberException("Product 'x' got no number.");
        SearchResult failed = await Add(3)[0].WaitAsync(Patience, Cancellation);
        Assert.Equal("The model failed: Product 'x' got no number.", failed.Error);
        Assert.Empty(failed.Hypotheses);

        _failure = new ComputeDeviceException("The card is gone.");
        Assert.Equal("The model failed: The card is gone.", (await Add(3)[0].WaitAsync(Patience, Cancellation)).Error);

        _failure = new InvalidOperationException("a mistake");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Add(3)[0].WaitAsync(Patience, Cancellation));

        _failure = null;
        Assert.Null((await Add(3)[0].WaitAsync(Patience, Cancellation)).Error);
    }

    [Fact]
    public async Task Dispose_ends_what_runs_and_what_waits()
    {
        Task<SearchResult> running = Add(3)[0];
        await Started();
        Task<SearchResult> waiting = Add(4)[0];

        _queue.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => running.WaitAsync(Patience, Cancellation));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(Patience, Cancellation));
        Assert.Throws<ObjectDisposedException>(() => Add(1));
        Assert.Single(_batches);
    }

    [Fact]
    public void A_text_that_does_not_fit_is_refused()
    {
        Assert.Contains("0 tokens", Assert.Throws<ArgumentException>(() => Add(0)).Message);
        Assert.Contains("401 tokens", Assert.Throws<ArgumentException>(() => Add(401)).Message);
        Assert.Throws<ArgumentException>(() => _queue.Add([new SearchRequest(new int[1], 0)]));
        Assert.Throws<ArgumentException>(() => _queue.Add([new SearchRequest(new int[1], 513)]));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private Task<SearchResult>[] Add(params int[] lengths) =>
        _queue.Add([.. lengths.Select(length => new SearchRequest(new int[length], 40))]);

    private async Task Started() => Assert.True(await _started.WaitAsync(Patience, Cancellation));

    private SearchResult?[] Run(IReadOnlyList<SearchRequest> batch, CancellationToken cancellationToken)
    {
        Assert.Equal("Darkraise inference", Thread.CurrentThread.Name);
        _batches.Add([.. batch.Select(request => request.Source.Length)]);
        _started.Release();
        _go.Wait(cancellationToken);
        return _failure is not null
            ? throw _failure
            :
            [
                .. batch.Select(request =>
                    request.CancellationToken.IsCancellationRequested
                        ? null
                        : new SearchResult([new Hypothesis([], request.Source.Length, IsComplete: true)])
                ),
            ];
    }
}
