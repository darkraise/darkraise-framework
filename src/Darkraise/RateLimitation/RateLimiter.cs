using System.Diagnostics.CodeAnalysis;

namespace Darkraise.RateLimitation;

[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The SemaphoreSlim(1, 1) never touches AvailableWaitHandle, so it owns no unmanaged handle."
)]
public class RateLimiter(ITrackingClient client)
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task UseAsync(string serviceId, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serviceId);
        ArgumentNullException.ThrowIfNull(client);

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await client.CanUseAsync(serviceId, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Rate limit exceeded");

            var trackingData = await client.GetUsageAsync(serviceId, cancellationToken).ConfigureAwait(false);
            int newUsage = trackingData.CurrentUsage + count;
            if (newUsage > trackingData.Limit)
                throw new InvalidOperationException("Rate limit exceeded");

            await client.UpdateUsageCountAsync(serviceId, newUsage, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task<bool> CanUseAsync(string serviceId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serviceId);
        ArgumentNullException.ThrowIfNull(client);
        return await client.CanUseAsync(serviceId, cancellationToken).ConfigureAwait(false);
    }
}
