using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Proxy provider that fetches proxies from proxyscrape.com API.
/// Returns proxies in plain text "host:port" format.
/// </summary>
public sealed class ProxyScrapeProvider : HttpProxyProviderBase
{
    internal const string ApiUrl =
        "https://api.proxyscrape.com/v2/?request=displayproxies&protocol=http&timeout=2000&country=all&ssl=all&anonymity=all";

    /// <inheritdoc />
    public override string Name => "ProxyScrape";

    /// <inheritdoc />
    public override async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await FetchStringAsync(ApiUrl, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(content))
                return GetProxiesResult.Failed("Empty response from API");

            var proxies = ParseHostPortLines(content);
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
