namespace Darkraise.RateLimitation;

public class TrackingClient(ITrackingDataProvider dataProvider) : ITrackingClient
{
    public async Task<bool> CanUseAsync(string serviceId, CancellationToken cancellationToken)
    {
        var trackingData = await dataProvider.GetTrackingDataAsync(serviceId, cancellationToken);

        return trackingData.CurrentUsage < trackingData.Limit;
    }

    public async Task<LimitTrackingObject> GetUsageAsync(string serviceId, CancellationToken cancellationToken)
    {
        var trackingData = await dataProvider.GetTrackingDataAsync(serviceId, cancellationToken);

        return trackingData;
    }

    public async Task<bool> UpdateUsageCountAsync(string serviceId, int usageCount, CancellationToken cancellationToken)
    {
        var trackingData = await dataProvider.GetTrackingDataAsync(serviceId, cancellationToken);
        trackingData.CurrentUsage = usageCount;

        return await dataProvider.UpdateTrackingDataAsync(serviceId, trackingData, cancellationToken);
    }
}
