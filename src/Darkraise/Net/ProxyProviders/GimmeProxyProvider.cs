using System.Text.Json;
using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Proxy provider that fetches proxies from gimmeproxy.com API.
/// Returns a single proxy per request in JSON format.
/// </summary>
public sealed class GimmeProxyProvider : HttpProxyProviderBase
{
    private const string ApiUrl = "https://gimmeproxy.com/api/getProxy";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <inheritdoc />
    public override string Name => "GimmeProxy";

    /// <inheritdoc />
    public override async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await FetchStringAsync(ApiUrl, cancellationToken);
            if (string.IsNullOrEmpty(content))
                return GetProxiesResult.Failed("Empty response from API");

            var response = JsonSerializer.Deserialize<GimmeProxyResponse>(content, JsonOptions);
            if (response is null || string.IsNullOrEmpty(response.Ip))
                return GetProxiesResult.Failed("Invalid JSON response");

            if (!int.TryParse(response.Port, out var port))
                return GetProxiesResult.Failed("Invalid port in response");

            if (ProxyModel.IsPrivateOrReservedAddress(response.Ip))
                return GetProxiesResult.Failed("Proxy address is a private or reserved IP");

            return GetProxiesResult.Success([new ProxyModel { Host = response.Ip, Port = port }]);
        }
        catch (Exception ex)
        {
            return GetProxiesResult.Failed(ex.Message);
        }
    }

    private sealed class GimmeProxyResponse
    {
        public string? Ip { get; set; }
        public string? Port { get; set; }
    }
}
