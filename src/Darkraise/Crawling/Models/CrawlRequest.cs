namespace Darkraise.Crawling.Models;

public enum CrawlExpectedContent
{
    Html = 0,
}

public sealed record CrawlRequest
{
    public CrawlRequest(string id, Uri uri, CrawlExpectedContent expectedContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri)
            throw new ArgumentException("A crawl request URI must be absolute.", nameof(uri));

        Id = id.Trim();
        Uri = uri;
        ExpectedContent = expectedContent;
    }

    public string Id { get; }

    public Uri Uri { get; }

    public CrawlExpectedContent ExpectedContent { get; }
}
