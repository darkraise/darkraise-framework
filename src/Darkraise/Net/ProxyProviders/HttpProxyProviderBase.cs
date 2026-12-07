using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Base class for HTTP-based proxy providers.
/// </summary>
public abstract class HttpProxyProviderBase : IProxyProvider
{
    private static readonly HttpClient _sharedClient;

    static HttpProxyProviderBase()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false, // Don't use proxy for fetching proxy lists
            PooledConnectionLifetime = NetConstants.DefaultPooledConnectionLifetime,
        };
        SharedHandler = handler;
        _sharedClient = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        _sharedClient.DefaultRequestHeaders.Add("User-Agent", NetConstants.BrowserUserAgent);
    }

    internal static SocketsHttpHandler SharedHandler { get; }

    /// <inheritdoc />
    public abstract string Name { get; }

    /// <inheritdoc />
    public abstract Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the shared HttpClient instance.
    /// </summary>
    protected static HttpClient Client => _sharedClient;

    /// <summary>
    /// Fetches string content from a URL.
    /// </summary>
    protected static async Task<string?> FetchStringAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            var response = await Client.GetAsync(url, cancellationToken);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Parses a line in "host:port" format to a ProxyModel.
    /// </summary>
    protected static ProxyModel? ParseHostPort(string line)
    {
        return ProxyModel.TryParse(line, out var proxy) ? proxy : null;
    }

    /// <summary>
    /// Parses multiple lines in "host:port" format to a list of ProxyModels.
    /// </summary>
    protected static List<ProxyModel> ParseHostPortLines(string content)
    {
        return content
            .Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => ParseHostPort(line.Trim()))
            .Where(p => p is not null)
            .Cast<ProxyModel>()
            .ToList();
    }
}
