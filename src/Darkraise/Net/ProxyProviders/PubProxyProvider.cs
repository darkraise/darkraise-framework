using System.Globalization;
using System.Text.Json;
using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Proxy provider that fetches proxies from pubproxy.com API.
/// Returns proxies in JSON format.
/// </summary>
public sealed class PubProxyProvider : HttpProxyProviderBase
{
    private const string ApiUrl = "https://pubproxy.com/api/proxy";

    /// <inheritdoc />
    public override string Name => "PubProxy";

    /// <inheritdoc />
    public override async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await FetchStringAsync(ApiUrl, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(content))
                return GetProxiesResult.Failed("Empty response from API");

            var response = JsonSerializer.Deserialize(content, ProxyJsonContext.Default.PubProxyResponse);
            if (response?.Data is null || response.Data.Count == 0)
                return GetProxiesResult.Failed("No data in response");

            var proxies = response
                .Data.Where(p =>
                    !string.IsNullOrEmpty(p.Ip)
                    && int.TryParse(p.Port, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    && !ProxyModel.IsPrivateOrReservedAddress(p.Ip!)
                )
                .Select(p => new ProxyModel { Host = p.Ip!, Port = int.Parse(p.Port!, CultureInfo.InvariantCulture) })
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

internal sealed class PubProxyResponse
{
    public List<PubProxyItem>? Data { get; set; }
}

internal sealed class PubProxyItem
{
    public string? Ip { get; set; }
    public string? Port { get; set; }
}
