using Darkraise.Net.Http;

namespace Darkraise.Crawling.Internal;

internal sealed class RestCrawlTransport : ICrawlTransport
{
    private readonly IRestClient _client;

    public RestCrawlTransport(IRestClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (client.Options.FollowRedirects)
            throw new ArgumentException("Crawl transports require a REST client with redirects disabled.", nameof(client));
        _client = client;
    }

    public async Task<CrawlTransportResponse> OpenAsync(
        Uri uri,
        string userAgent,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        var request = new RestRequest(HttpMethod.Get, uri.AbsoluteUri)
        {
            Headers = new Dictionary<string, string> { ["User-Agent"] = userAgent },
            Timeout = timeout,
        };
        var response = await _client.OpenResponseAsync(request, cancellationToken).ConfigureAwait(false);
        return new CrawlTransportResponse(
            response.ResponseUri ?? uri,
            (int)response.StatusCode,
            response.ContentType,
            response.Content,
            response.Headers,
            disposableOwner: response
        );
    }
}
