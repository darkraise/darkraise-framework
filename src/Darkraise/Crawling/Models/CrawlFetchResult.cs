namespace Darkraise.Crawling.Models;

public enum CrawlFailureCode
{
    PolicyRejected = 0,
    RobotsUnavailable = 1,
    RobotsDisallowed = 2,
    RedirectLimitExceeded = 3,
    UnexpectedContentType = 4,
    BodyLimitExceeded = 5,
    HttpFailure = 6,
    TransportFailure = 7,
}

public sealed record CrawlFetchResult(
    CrawlRequest Request,
    Uri? FinalUri,
    int? StatusCode,
    string? ContentType,
    string? Body,
    CrawlFailureCode? FailureCode,
    string? Diagnostic
)
{
    public bool IsSuccess => FailureCode is null;

    public static CrawlFetchResult Success(CrawlRequest request, Uri finalUri, int statusCode, string contentType, string body)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(finalUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(body);
        return new CrawlFetchResult(request, finalUri, statusCode, contentType, body, null, null);
    }

    public static CrawlFetchResult Failure(
        CrawlRequest request,
        CrawlFailureCode code,
        string diagnostic,
        Uri? finalUri = null,
        int? statusCode = null
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(diagnostic);
        return new CrawlFetchResult(request, finalUri, statusCode, null, null, code, diagnostic);
    }
}
