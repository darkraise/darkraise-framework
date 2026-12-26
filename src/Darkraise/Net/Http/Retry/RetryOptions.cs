namespace Darkraise.Net.Http.Retry;

/// <summary>How a <see cref="RetryPolicy"/> replays a request. A setter refuses a value that means nothing.</summary>
public sealed class RetryOptions
{
    /// <summary>How often a request is sent again after its first attempt; 3 by default, 0 for never.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int MaxRetries
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            field = value;
        }
    } = 3;

    /// <summary>The wait that <see cref="Strategy"/> starts from; one second by default.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public TimeSpan BaseDelay
    {
        get;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest wait between two attempts; 30 seconds by default. <see cref="Timeout.InfiniteTimeSpan"/> sets no limit.
    /// </summary>
    /// <remarks>
    /// The back-off is cut to it. A <c>Retry-After</c> header is not: when the server asks for a longer wait than this, the
    /// request is not sent again and its response is returned at once, so that the caller can decide. Up to this length, the wait
    /// is the longer of the two. Whatever is set here, one wait never exceeds what a timer can hold, a little over 49 days.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative and not infinite.</exception>
    public TimeSpan MaxDelay
    {
        get;
        set
        {
            if (value != Timeout.InfiniteTimeSpan)
                ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            field = value;
        }
    } = TimeSpan.FromSeconds(30);

    /// <summary>How the wait grows from one attempt to the next.</summary>
    public BackoffStrategy Strategy { get; set; } = BackoffStrategy.Exponential;

    /// <summary>
    /// Decides whether a response is worth replaying; when null, status 500 or above, 408 and 429 are.
    /// </summary>
    /// <remarks>
    /// The predicate is consulted for every response, but a request that is not safe to replay (POST, PATCH or
    /// another method outside GET, HEAD, OPTIONS, TRACE, PUT and DELETE, unless it is marked with
    /// <c>WithSafeToRetry()</c>) is replayed only on a 429 the predicate accepts: a predicate that accepts other
    /// statuses has no effect on such a request. An exception of the predicate ends the call.
    /// </remarks>
    public Func<HttpResponseMessage, bool>? ShouldRetry { get; set; }

    public static RetryOptions Default => new();
}
