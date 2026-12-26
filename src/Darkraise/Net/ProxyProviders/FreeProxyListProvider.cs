using Darkraise.Net.Models;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Proxy provider that fetches proxies from free-proxy-list.net.
/// Parses HTML table to extract proxy information.
/// </summary>
public sealed class FreeProxyListProvider : HttpProxyProviderBase
{
    private const string Url = "https://free-proxy-list.net/";

    /// <inheritdoc />
    public override string Name => "FreeProxyList";

    /// <inheritdoc />
    public override async Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var content = await FetchStringAsync(Url, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(content))
                return GetProxiesResult.Failed("Empty response from website");

            var proxies = ParseProxiesFromHtml(content);
            return proxies.Count > 0
                ? GetProxiesResult.Success(proxies)
                : GetProxiesResult.Failed("No valid proxies found in HTML");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return GetProxiesResult.Failed(ex.Message);
        }
    }

    private static List<ProxyModel> ParseProxiesFromHtml(string html)
    {
        var proxies = new List<ProxyModel>();

        var doc = HtmlParser.Parse(html);

        // Find all table rows
        var rows = doc.SelectNodes("//table//tr");

        foreach (var row in rows)
        {
            if (row is not HtmlElement rowElement)
                continue;

            // Get all td cells in this row
            var cells = rowElement.SelectNodes("td");
            if (cells.Count < 2)
                continue;

            // First cell is IP, second cell is port
            var ip = cells[0].InnerText.Trim();
            var portStr = cells[1].InnerText.Trim();

            if (
                IsValidIp(ip)
                && int.TryParse(portStr, out var port)
                && port > 0
                && port <= 65535
                && !ProxyModel.IsPrivateOrReservedAddress(ip)
            )
            {
                proxies.Add(new ProxyModel { Host = ip, Port = port });
            }
        }

        return proxies;
    }

    private static bool IsValidIp(string ip)
    {
        if (string.IsNullOrEmpty(ip))
            return false;
        var parts = ip.Split('.');
        if (parts.Length != 4)
            return false;
        foreach (var part in parts)
        {
            if (!int.TryParse(part, out var num) || num < 0 || num > 255)
                return false;
        }
        return true;
    }
}
