using Darkraise.Net.Models;

namespace Darkraise.Net.ProxyProviders;

/// <summary>
/// Base class for HTTP-based proxy providers.
/// </summary>
public abstract class HttpProxyProviderBase : IProxyProvider
{
    internal const long MaxFetchBytes = 16 * 1024 * 1024;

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
    /// Fetches string content from a URL with the shared client. Returns null when the request fails, the server
    /// answers with a status outside 200 to 299, the body is over 16 MiB, or the client's timeout runs out before
    /// the whole body is read. A cancellation of
    /// <paramref name="cancellationToken"/> and any other failure are thrown.
    /// </summary>
    /// <param name="url">The URL to fetch.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    protected static Task<string?> FetchStringAsync(string url, CancellationToken cancellationToken) =>
        FetchStringAsync(Client, url, cancellationToken);

    /// <summary>
    /// Fetches string content from a URL with <paramref name="client"/> and disposes the response. Returns null
    /// for an <see cref="HttpRequestException"/> (a status outside 200 to 299 and a body over
    /// <see cref="MaxFetchBytes"/> included) and when the client's timeout runs out before the whole body is read.
    /// A cancellation of <paramref name="cancellationToken"/> and any other failure are thrown.
    /// </summary>
    internal static async Task<string?> FetchStringAsync(HttpClient client, string url, CancellationToken cancellationToken)
    {
        // ResponseHeadersRead takes the body out of HttpClient.Timeout, so the linked source bounds the whole fetch.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (client.Timeout != Timeout.InfiniteTimeSpan)
            linked.CancelAfter(client.Timeout);
        try
        {
            using var response = await client
                .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxFetchBytes, linked.Token).ConfigureAwait(false);
            return await response.Content.ReadAsStringAsync(linked.Token).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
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
