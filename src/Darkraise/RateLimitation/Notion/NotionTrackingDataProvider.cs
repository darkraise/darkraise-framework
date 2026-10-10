using Darkraise.Helpers;
using Darkraise.RateLimitation.Notion.Models;

namespace Darkraise.RateLimitation.Notion;

public class NotionTrackingDataProvider(NotionApiClient apiClient, ITrackingCache cache) : ITrackingDataProvider
{
    public async Task<LimitTrackingObject> GetTrackingDataAsync(string serviceId, CancellationToken cancellationToken)
    {
        var cacheKey = $"tracking_data_{serviceId}";

        if (await cache.Exists(cacheKey))
        {
            var cached = await cache.Get<LimitTrackingObject>(cacheKey);
            if (cached.ResetDate > DateTime.UtcNow)
                return cached;

            // The tracking window has passed: the cached usage no longer applies.
            // Drop it and refetch so the limiter cannot lock up permanently.
            await cache.Remove(cacheKey);
        }

        var pageData = UuidHelpers.IsUuid(serviceId)
            ? await apiClient.GetPage(serviceId, cancellationToken)
            : await apiClient.GetPageByTitle(serviceId, cancellationToken);

        var limit = pageData?.Properties["Limit"].Number;
        var currentUsage = pageData?.Properties["Current Usage"].Number;
        var resetDate = pageData?.Properties["Reset Date"].Date?.Start;

        return new LimitTrackingObject
        {
            ServiceId = serviceId,
            CurrentUsage = ((int?)currentUsage) ?? 0,
            Limit = ((int?)limit) ?? 0,
            ResetDate = resetDate ?? DateTime.UtcNow.AddDays(1),
        };
    }

    public async Task InitializeAsync(IEnumerable<string> serviceIds, CancellationToken cancellationToken)
    {
        var allExist = true;
        foreach (var serviceId in serviceIds)
        {
            if (!await cache.Exists($"tracking_data_{serviceId}"))
            {
                allExist = false;
                break;
            }
        }
        if (allExist)
        {
            return;
        }
        var allPages = await apiClient.GetAllPages(cancellationToken);
        if (allPages.Count == 0)
        {
            return;
        }

        foreach (var serviceId in serviceIds)
        {
            var page = allPages.FirstOrDefault(x => x.Properties["Service Name"].Title?.Text?.Content == serviceId);
            if (page == null)
            {
                continue;
            }
            var limit = page.Properties["Limit"].Number;
            var currentUsage = page.Properties["Current Usage"].Number;
            var resetDate = page.Properties["Reset Date"].Date?.Start;

            var trackingData = new LimitTrackingObject
            {
                ServiceId = serviceId,
                CurrentUsage = ((int?)currentUsage) ?? 0,
                Limit = ((int?)limit) ?? 0,
                ResetDate = resetDate ?? DateTime.UtcNow.AddDays(1),
            };
            await cache.Set($"tracking_data_{serviceId}", trackingData);
        }
    }

    public async Task<bool> UpdateTrackingDataAsync(
        string serviceId,
        LimitTrackingObject trackingObject,
        CancellationToken cancellationToken
    )
    {
        var cacheKey = $"tracking_data_{serviceId}";
        var pageId = UuidHelpers.IsUuid(serviceId)
            ? serviceId
            : (await apiClient.GetPageByTitle(serviceId, cancellationToken))?.Id
                ?? throw new InvalidOperationException($"Notion page not found for service '{serviceId}'.");
        var properties = new Dictionary<string, Property>
        {
            {
                "Current Usage",
                new Property { Number = trackingObject.CurrentUsage }
            },
        };
        await apiClient.UpdatePage(pageId, properties, cancellationToken);
        await cache.Set(cacheKey, trackingObject);

        return true;
    }

    public async Task<LimitTrackingObject> UpdateTrackingDataAsync(
        LimitTrackingObject updatedData,
        CancellationToken cancellationToken
    )
    {
        var cacheKey = $"tracking_data_{updatedData.ServiceId}";
        var pageId = UuidHelpers.IsUuid(updatedData.ServiceId)
            ? updatedData.ServiceId
            : (await apiClient.GetPageByTitle(updatedData.ServiceId, cancellationToken))?.Id
                ?? throw new InvalidOperationException($"Notion page not found for service '{updatedData.ServiceId}'.");
        var properties = new Dictionary<string, Property>
        {
            {
                "Current Usage",
                new Property { Number = updatedData.CurrentUsage }
            },
        };
        await apiClient.UpdatePage(pageId, properties, cancellationToken);
        await cache.Set(cacheKey, updatedData);

        return updatedData;
    }
}
