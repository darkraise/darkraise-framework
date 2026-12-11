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

    /// <summary>
    /// Adds <paramref name="count"/> to the usage of <paramref name="serviceId"/>. Throws
    /// <see cref="ArgumentOutOfRangeException"/> for a negative count, before the tracking client is called, and
    /// <see cref="InvalidOperationException"/> when the service is at its limit or the new usage would pass it;
    /// the stored usage is then unchanged.
    /// </summary>
    public async Task UseAsync(string serviceId, int count, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serviceId);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentOutOfRangeException.ThrowIfNegative(count);

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await client.CanUseAsync(serviceId, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("Rate limit exceeded");

            var trackingData = await client.GetUsageAsync(serviceId, cancellationToken).ConfigureAwait(false);
            var newUsage = (long)trackingData.CurrentUsage + count;
            if (newUsage > trackingData.Limit)
                throw new InvalidOperationException("Rate limit exceeded");

            await client.UpdateUsageCountAsync(serviceId, (int)newUsage, cancellationToken).ConfigureAwait(false);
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
