using Darkraise.Assets;

namespace Darkraise.Tests.Assets;

public sealed class ThumbnailSchedulingTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly GatedPreviewProvider _provider = new();

    private static AssetEntry Entry(string name) => new(name, name, AssetKind.Image, 0, default);

    private ThumbnailService Service(int maxConcurrency) =>
        new([_provider], new ThumbnailServiceOptions { MaxConcurrency = maxConcurrency });

    private static async Task DisposeAsync(params Task<ThumbnailResult>[] requests)
    {
        foreach (ThumbnailResult result in await Task.WhenAll(requests).WaitAsync(Timeout))
            result.Pixels?.Dispose();
    }

    [Fact]
    public async Task GetThumbnailAsync_MoreRequestsThanWorkers_RendersNoMoreAtOnceThanMaxConcurrency()
    {
        ThumbnailService service = Service(maxConcurrency: 2);

        Task<ThumbnailResult>[] requests = [.. "abcde".Select(name => service.GetThumbnailAsync(Entry(name.ToString()), 4))];
        await _provider.NextEnteredAsync();
        await _provider.NextEnteredAsync();
        bool third = await _provider.AnotherEntersWithinAsync(TimeSpan.FromMilliseconds(150));
        _provider.Open();
        await DisposeAsync(requests);

        Assert.False(third);
        Assert.Equal(2, _provider.Peak);
        Assert.Equal(5, _provider.Calls.Count);
    }

    [Fact]
    public async Task GetThumbnailAsync_QueuedRequests_RenderVisibleOnesBeforeBackgroundOnes()
    {
        ThumbnailService service = Service(maxConcurrency: 1);

        Task<ThumbnailResult> running = service.GetThumbnailAsync(Entry("running"), 4);
        await _provider.NextEnteredAsync();
        Task<ThumbnailResult>[] queued =
        [
            service.GetThumbnailAsync(Entry("background-1"), 4, ThumbnailPriority.Background),
            service.GetThumbnailAsync(Entry("background-2"), 4, ThumbnailPriority.Background),
            service.GetThumbnailAsync(Entry("visible-1"), 4, ThumbnailPriority.Visible),
            service.GetThumbnailAsync(Entry("visible-2"), 4),
        ];
        _provider.Open();
        await DisposeAsync([running, .. queued]);

        Assert.Equal(["running", "visible-1", "visible-2", "background-1", "background-2"], _provider.Calls);
    }

    [Fact]
    public async Task GetThumbnailAsync_QueuedRequestCancelled_EndsAtOnce_AndIsNeverRendered()
    {
        ThumbnailService service = Service(maxConcurrency: 1);
        using var scrolledAway = new CancellationTokenSource();

        Task<ThumbnailResult> running = service.GetThumbnailAsync(Entry("running"), 4);
        await _provider.NextEnteredAsync();
        Task<ThumbnailResult> cancelled = service.GetThumbnailAsync(Entry("scrolled-away"), 4, scrolledAway.Token);
        Task<ThumbnailResult> kept = service.GetThumbnailAsync(Entry("kept"), 4);
        await scrolledAway.CancelAsync();

        // The only worker is still held by the first render, so this ends without one.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Timeout));
        _provider.Open();
        await DisposeAsync(running, kept);

        Assert.Equal(["running", "kept"], _provider.Calls);
    }

    [Fact]
    public async Task GetThumbnailAsync_RunningRequestCancelled_FreesItsWorkerForTheNext()
    {
        ThumbnailService service = Service(maxConcurrency: 1);
        using var scrolledAway = new CancellationTokenSource();

        Task<ThumbnailResult> cancelled = service.GetThumbnailAsync(Entry("scrolled-away"), 4, scrolledAway.Token);
        await _provider.NextEnteredAsync();
        Task<ThumbnailResult> next = service.GetThumbnailAsync(Entry("next"), 4);
        await scrolledAway.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Timeout));
        _provider.Open();
        await DisposeAsync(next);

        Assert.Equal(["scrolled-away", "next"], _provider.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_MaxConcurrencyBelowOne_Throws(int maxConcurrency)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Service(maxConcurrency));
    }
}
