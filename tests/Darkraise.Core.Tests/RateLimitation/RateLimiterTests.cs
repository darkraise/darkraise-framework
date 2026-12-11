using Darkraise.RateLimitation;

namespace Darkraise.Tests.RateLimitation;

public sealed class RateLimiterTests
{
    private const string LimitExceeded = "Rate limit exceeded";

    [Fact]
    public async Task A_negative_count_is_refused_before_the_client_is_called()
    {
        var client = new TrackingClient { Usage = 5, Limit = 10 };
        var limiter = new RateLimiter(client);

        var thrown = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => limiter.UseAsync("s", -1, default));

        Assert.Equal("count", thrown.ParamName);
        Assert.Equal(0, client.Calls);
        Assert.Equal(5, client.Usage);
    }

    [Fact]
    public async Task A_sum_past_int_MaxValue_is_refused()
    {
        var client = new TrackingClient { Usage = 10, Limit = int.MaxValue };
        var limiter = new RateLimiter(client);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => limiter.UseAsync("s", int.MaxValue, default));

        Assert.Equal(LimitExceeded, thrown.Message);
        Assert.Equal(10, client.Usage);
    }

    [Fact]
    public async Task Counts_up_to_the_limit_are_accepted()
    {
        var client = new TrackingClient { Usage = 3, Limit = 5 };
        var limiter = new RateLimiter(client);

        await limiter.UseAsync("s", 0, default);
        Assert.Equal(3, client.Usage);

        await limiter.UseAsync("s", 2, default);
        Assert.Equal(5, client.Usage);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => limiter.UseAsync("s", 1, default));
        Assert.Equal(LimitExceeded, thrown.Message);
        Assert.Equal(5, client.Usage);
    }

    private sealed class TrackingClient : ITrackingClient
    {
        public int Usage { get; set; }

        public int Limit { get; set; }

        public int Calls { get; private set; }

        public Task<LimitTrackingObject> GetUsageAsync(string serviceId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(
                new LimitTrackingObject
                {
                    ServiceId = serviceId,
                    Limit = Limit,
                    CurrentUsage = Usage,
                }
            );
        }

        public Task<bool> UpdateUsageCountAsync(string serviceId, int usageCount, CancellationToken cancellationToken)
        {
            Calls++;
            Usage = usageCount;
            return Task.FromResult(true);
        }

        public Task<bool> CanUseAsync(string serviceId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Usage < Limit);
        }
    }
}
