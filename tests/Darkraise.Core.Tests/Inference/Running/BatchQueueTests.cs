using Darkraise.Inference;
using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class BatchQueueTests : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static readonly SearchSizes Sizes = new(
        Texts: 4,
        Beams: 2,
        MostTokens: 512,
        CacheRows: 4000,
        SourceRows: 400,
        Positions: 400
    );

    // The lengths of the texts that each call of Take gave.
    private readonly List<int[]> _batches = [];
    private readonly SemaphoreSlim _started = new(0);
    private readonly SemaphoreSlim _go = new(0);
    private readonly BatchQueue _queue;
    private Exception? _failure;
    private int _most = int.MaxValue;
    private bool _startsAtAll = true;

    public BatchQueueTests() => _queue = new BatchQueue(Run, Sizes);

    public void Dispose()
    {
        _go.Release(1000);
        _queue.Dispose();
        _started.Dispose();
        _go.Dispose();
    }

    [Fact]
    public async Task Texts_that_come_while_others_run_join_them_in_their_order()
    {
        Task<SearchResult> first = Add(5)[0];
        await Started();
        Task<SearchResult>[] second = Add(1, 9, 4),
            third = Add(7, 300);
        _go.Release(10);

        SearchResult[] results = await Task.WhenAll([first, .. second, .. third]).WaitAsync(Patience, Cancellation);

        Assert.Equal([5, 1, 9, 4, 7, 300], results.Select(result => (int)result.Hypotheses[0].Score));
        // The longest text of a call comes first.
        Assert.Equal(
            [
                [5],
                [9, 4, 1, 300, 7],
            ],
            _batches
        );
    }

    [Fact]
    public async Task A_text_that_does_not_fit_waits_and_none_overtakes_it()
    {
        _most = 10;
        _go.Release(100);

        await Task.WhenAll(Add([5, 5, 8, 1, 1, 1, 3])).WaitAsync(Patience, Cancellation);

        Assert.Equal(
            [
                [8],
                [5, 5],
                [3, 1, 1, 1],
            ],
            _batches
        );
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

        // Nothing was taken when a model could not be loaded.
        _startsAtAll = false;
        _failure = new ComputeDeviceException("There is no card.");
        SearchResult[] all = await Task.WhenAll(Add(3, 4)).WaitAsync(Patience, Cancellation);
        Assert.All(all, result => Assert.Equal("The model failed: There is no card.", result.Error));

        _startsAtAll = true;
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

    // Takes texts of at most so many tokens together, and ends them before it takes more.
    private void Run(IWork<SearchRequest, SearchResult> work, CancellationToken cancellationToken)
    {
        Assert.Equal("Darkraise inference", Thread.CurrentThread.Name);
        if (!_startsAtAll)
            throw _failure!;
        while (true)
        {
            int tokens = 0;
            IReadOnlyList<WorkItem<SearchRequest, SearchResult>> batch = work.Take(request =>
                (tokens += request.Source.Length) <= _most
            );
            if (batch.Count == 0)
                return;
            _batches.Add([.. batch.Select(item => item.Request.Source.Length)]);
            _started.Release();
            _go.Wait(cancellationToken);
            if (_failure is not null)
                throw _failure;
            foreach (WorkItem<SearchRequest, SearchResult> item in batch)
                item.Finish(new SearchResult([new Hypothesis([], item.Request.Source.Length, IsComplete: true)]));
        }
    }
}
