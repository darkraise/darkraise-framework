namespace Darkraise.Net.Http.Retry;

public sealed class RetryOptions
{
    public int MaxRetries { get; set; } = 3;
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);
    public BackoffStrategy Strategy { get; set; } = BackoffStrategy.Exponential;

    /// <summary>
    /// Decides whether a response is worth replaying; when null, status 500 or above, 408 and 429 are.
    /// </summary>
    /// <remarks>
    /// The predicate is consulted for every response, but a request that is not safe to replay (POST, PATCH or
    /// another method outside GET, HEAD, OPTIONS, TRACE, PUT and DELETE, unless it is marked with
    /// <c>WithSafeToRetry()</c>) is replayed only on a 429 the predicate accepts: a predicate that accepts other
    /// statuses has no effect on such a request.
    /// </remarks>
    public Func<HttpResponseMessage, bool>? ShouldRetry { get; set; }

    public static RetryOptions Default => new();
}
