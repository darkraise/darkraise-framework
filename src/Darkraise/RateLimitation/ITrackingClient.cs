namespace Darkraise.RateLimitation;

public interface ITrackingClient
{
    Task<LimitTrackingObject> GetUsageAsync(string serviceId, CancellationToken cancellationToken);
    Task<bool> UpdateUsageCountAsync(string serviceId, int usageCount, CancellationToken cancellationToken);
    Task<bool> CanUseAsync(string serviceId, CancellationToken cancellationToken);
}
