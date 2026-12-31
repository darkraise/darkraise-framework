using System.Globalization;
using Darkraise.Net.Http.Internal;

namespace Darkraise.Net.Http.Retry;

/// <summary>Replays requests as its <see cref="RetryOptions"/> say.</summary>
public sealed class RetryPolicy
{
    /// <summary>The longest delay that a timer takes.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromMilliseconds(uint.MaxValue - 1L);

    private readonly RetryOptions _options;
    private readonly TimeProvider _timeProvider;

    public RetryPolicy(RetryOptions options)
        : this(options, TimeProvider.System) { }

    /// <summary>The provider drives the waits and tells the time that a <c>Retry-After</c> date is compared with.</summary>
    internal RetryPolicy(RetryOptions options, TimeProvider timeProvider)
    {
        _options = options;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Runs <paramref name="action"/> and replays it, up to <see cref="RetryOptions.MaxRetries"/> times, while
    /// its outcome allows it for <paramref name="request"/>.
    /// </summary>
    /// <remarks>
    /// A request is safe to replay when <see cref="RestRequest.SafeToRetry"/> is true, or it is null and the
    /// method is GET, HEAD, OPTIONS, TRACE, PUT or DELETE. Such a request is replayed on a response
    /// <see cref="RetryOptions.ShouldRetry"/> accepts (by default status 500 or above, 408 or 429), on an
    /// <see cref="HttpRequestException"/> and on a timeout. Any other request is replayed only on an outcome
    /// that proves the server did not act on it: a 429 response the predicate accepts, a failed name lookup
    /// or a failed connection. Every other outcome is returned or thrown at once.
    /// <para>
    /// Such a request is not replayed either once a server has acted on it: when it was answered with a 300, 301, 302 or 303,
    /// whatever became of the request behind that, or when a response middleware failed on an answer other than a 429. A 307 or
    /// 308 only sends the request on. <see cref="RestClient"/> tells the policy of both; a policy that is used alone, over another client, sees
    /// the last response only and no redirect.
    /// </para>
    /// </remarks>
    public async Task<HttpResponseMessage> ExecuteAsync(
        RestRequest request,
        Func<Task<HttpResponseMessage>> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var safeToReplay = IsSafeToReplay(request);
        var maxRetries = _options.MaxRetries;

        for (var attempt = 1; ; attempt++)
        {
            var canReplay = attempt <= maxRetries;
            HttpResponseMessage? response = null;
            try
            {
                response = await action().ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (canReplay && (safeToReplay || (WasNeverSent(ex) && !WasActedOn(null, ex)))) { }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && canReplay && safeToReplay) { }

            if (
                response is not null
                && (
                    !ShouldRetry(response)
                    || !canReplay
                    || (!safeToReplay && ((int)response.StatusCode != 429 || WasActedOn(response, null)))
                )
            )
                return response;

            var maxDelay = _options.MaxDelay;
            if (maxDelay == Timeout.InfiniteTimeSpan || maxDelay > LongestWait)
                maxDelay = LongestWait;

            var delay = CalculateDelay(attempt, maxDelay);
            if (response is not null)
            {
                if (ParseRetryAfter(response) is { } retryAfter && retryAfter > delay)
                    delay = retryAfter < maxDelay ? retryAfter : maxDelay;

                response.Dispose();
            }

            await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsSafeToReplay(RestRequest request) =>
        request.SafeToRetry
        ?? (
            request.Method == HttpMethod.Get
            || request.Method == HttpMethod.Head
            || request.Method == HttpMethod.Options
            || request.Method == HttpMethod.Trace
            || request.Method == HttpMethod.Put
            || request.Method == HttpMethod.Delete
        );

    private static bool WasNeverSent(HttpRequestException exception) =>
        exception.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError;

    /// <summary>Whether a server has dealt with the request already, whatever the last step of it says.</summary>
    private static bool WasActedOn(HttpResponseMessage? response, HttpRequestException? failure) =>
        RedirectHandler.IsActedOn(response?.RequestMessage) || failure?.Data.Contains(RedirectHandler.WasActedOnData) == true;

    private bool ShouldRetry(HttpResponseMessage response)
    {
        if (_options.ShouldRetry is { } shouldRetry)
        {
            try
            {
                return shouldRetry(response);
            }
            catch
            {
                // Nobody gets this response any more; the exception of the caller's own code is the one that counts.
                try
                {
                    response.Dispose();
                }
                catch { }
                throw;
            }
        }

        var statusCode = (int)response.StatusCode;
        return statusCode >= 500 || statusCode == 408 || statusCode == 429;
    }

    private TimeSpan CalculateDelay(int attempt, TimeSpan maxDelay)
    {
        var delay = _options.Strategy switch
        {
            BackoffStrategy.Fixed => _options.BaseDelay,
            BackoffStrategy.Linear => LinearDelay(_options.BaseDelay, attempt, maxDelay),
            BackoffStrategy.Exponential => ExponentialDelay(_options.BaseDelay, attempt, maxDelay),
            _ => _options.BaseDelay,
        };

        if (delay > maxDelay)
            delay = maxDelay;

        // Jitter in the range [0.5x, 1.5x] spreads the retries, so that many clients that back off
        // together do not come back together.
        var jitterFactor = 0.5 + Random.Shared.NextDouble();
        delay = TimeSpan.FromTicks((long)(delay.Ticks * jitterFactor));

        return delay > maxDelay ? maxDelay : delay;
    }

    /// <summary>
    /// The wait a <c>Retry-After</c> header asks for (RFC 9110, section 10.2.3): a number of seconds or an HTTP date.
    /// </summary>
    private TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Retry-After", out var values))
            return null;

        var headerValue = values.FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(headerValue))
            return null;

        // Integer seconds form: "Retry-After: 120"
        if (headerValue.All(char.IsAsciiDigit))
            return
                long.TryParse(headerValue, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                && seconds <= TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond
                ? TimeSpan.FromSeconds(seconds)
                : TimeSpan.MaxValue;

        // HTTP-date form: "Retry-After: Wed, 21 Oct 2015 07:28:00 GMT"
        if (
            DateTimeOffset.TryParseExact(
                headerValue,
                "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var retryDate
            )
        )
        {
            var remaining = retryDate - _timeProvider.GetUtcNow();
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }

    /// <summary>The base delay times the attempt, saturating at <paramref name="maxDelay"/>: the product can overflow.</summary>
    private static TimeSpan LinearDelay(TimeSpan baseDelay, int attempt, TimeSpan maxDelay) =>
        baseDelay.Ticks > maxDelay.Ticks / attempt ? maxDelay : TimeSpan.FromTicks(baseDelay.Ticks * attempt);

    /// <summary>
    /// Doubles the base delay per attempt, saturating at <paramref name="maxDelay"/>. Computing
    /// this as BaseDelay.Ticks * 2^(attempt-1) overflows Int64 from roughly the 64th attempt and
    /// wraps to a negative delay, which Task.Delay rejects.
    /// </summary>
    private static TimeSpan ExponentialDelay(TimeSpan baseDelay, int attempt, TimeSpan maxDelay)
    {
        if (baseDelay <= TimeSpan.Zero)
            return TimeSpan.Zero;

        var delay = baseDelay;

        for (var i = 1; i < attempt; i++)
        {
            if (delay >= maxDelay || delay.Ticks > long.MaxValue / 2)
                return maxDelay;

            delay = TimeSpan.FromTicks(delay.Ticks * 2);
        }

        return delay > maxDelay ? maxDelay : delay;
    }
}
