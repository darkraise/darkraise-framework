namespace Darkraise.RateLimitation;

public interface ITrackingDataProvider
{
    Task<LimitTrackingObject> GetTrackingDataAsync(string serviceId, CancellationToken cancellationToken);

    Task<bool> UpdateTrackingDataAsync(string serviceId, LimitTrackingObject trackingObject, CancellationToken cancellationToken);

    Task<LimitTrackingObject> UpdateTrackingDataAsync(LimitTrackingObject updatedData, CancellationToken cancellationToken);

    //Task<List<LimitTrackingObject>> GetAllTrackingDataAsync(CancellationToken cancellationToken);
    Task InitializeAsync(IEnumerable<string> serviceIds, CancellationToken cancellationToken);
}
