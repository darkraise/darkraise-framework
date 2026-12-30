using System.Text.Json;
using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Proxy provider that fetches proxies from openproxy.space API.
/// Returns proxies in JSON format with nested data structure.
/// </summary>
public sealed class OpenProxyProvider : HttpProxyProviderBase
{
    private const string ApiUrl = "https://api.openproxy.space/lists/http";

    /// <inheritdoc />
    public override string Name => "OpenProxy";

    /// <inheritdoc />
    public override async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await FetchStringAsync(ApiUrl, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(content))
                return GetProxiesResult.Failed("Empty response from API");

            var response = JsonSerializer.Deserialize(content, ProxyJsonContext.Default.OpenProxyResponse);
            if (response?.Data is null || response.Data.Count == 0)
                return GetProxiesResult.Failed("No data in response");

            var proxies = response
                .Data.Where(d => d.Items is not null)
                .SelectMany(d => d.Items!)
                .Select(ParseHostPort)
                .Where(p => p is not null)
                .Cast<ProxyModel>()
                .ToList();

            return proxies.Count > 0
                ? GetProxiesResult.Success(proxies)
                : GetProxiesResult.Failed("No valid proxies found in response");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return GetProxiesResult.Failed(ex.Message);
        }
    }
}

internal sealed class OpenProxyResponse
{
    public List<OpenProxyDataItem>? Data { get; set; }
}

internal sealed class OpenProxyDataItem
{
    public List<string>? Items { get; set; }
}
