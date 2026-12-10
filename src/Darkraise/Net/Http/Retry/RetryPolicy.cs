namespace Darkraise.Net.Http.Retry;

public sealed class RetryPolicy(RetryOptions options)
{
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
    /// </remarks>
    public async Task<HttpResponseMessage> ExecuteAsync(
        RestRequest request,
        Func<Task<HttpResponseMessage>> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var safeToReplay = IsSafeToReplay(request);
        HttpResponseMessage? lastResponse = null;
        Exception? lastException = null;
        var skipNextDelay = false;

        for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
        {
            if (attempt > 0 && !skipNextDelay)
            {
                var delay = CalculateDelay(attempt);
                await Task.Delay(delay, cancellationToken);
            }

            skipNextDelay = false;

            try
            {
                lastResponse = await action();

                if (
                    ShouldRetry(lastResponse)
                    && attempt < options.MaxRetries
                    && (safeToReplay || (int)lastResponse.StatusCode == 429)
                )
                {
                    var retryAfter = ParseRetryAfter(lastResponse);

                    lastResponse.Dispose();
                    lastResponse = null;

                    if (retryAfter.HasValue)
                    {
                        var calculatedDelay = CalculateDelay(attempt + 1);
                        var actualDelay = retryAfter.Value > calculatedDelay ? retryAfter.Value : calculatedDelay;
                        if (actualDelay > options.MaxDelay)
                            actualDelay = options.MaxDelay;
                        await Task.Delay(actualDelay, cancellationToken);
                        skipNextDelay = true;
                    }

                    continue;
                }

                return lastResponse;
            }
            catch (HttpRequestException ex) when (attempt < options.MaxRetries && (safeToReplay || WasNeverSent(ex)))
            {
                lastException = ex;
            }
            catch (OperationCanceledException ex)
                when (!cancellationToken.IsCancellationRequested && attempt < options.MaxRetries && safeToReplay)
            {
                lastException = ex;
            }
        }

        if (lastResponse is not null)
            return lastResponse;

        throw lastException ?? new HttpRequestException("Request failed after retries.");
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

    private bool ShouldRetry(HttpResponseMessage response)
    {
        if (options.ShouldRetry is not null)
            return options.ShouldRetry(response);

        var statusCode = (int)response.StatusCode;
        return statusCode >= 500 || statusCode == 408 || statusCode == 429;
    }

    private TimeSpan CalculateDelay(int attempt)
    {
        var delay = options.Strategy switch
        {
            BackoffStrategy.Fixed => options.BaseDelay,
            BackoffStrategy.Linear => TimeSpan.FromTicks(options.BaseDelay.Ticks * attempt),
            BackoffStrategy.Exponential => ExponentialDelay(options.BaseDelay, attempt, options.MaxDelay),
            _ => options.BaseDelay,
        };

        if (delay > options.MaxDelay)
            delay = options.MaxDelay;

        // Fix #7: Apply jitter in the range [0.5x, 1.5x] to spread retries and avoid
        // thundering-herd problems when many clients back off simultaneously.
        var jitterFactor = 0.5 + Random.Shared.NextDouble();
        delay = TimeSpan.FromTicks((long)(delay.Ticks * jitterFactor));

        return delay > options.MaxDelay ? options.MaxDelay : delay;
    }

    // Fix #5: Parse the Retry-After response header, which may carry either an integer
    // number of seconds or an HTTP-date (RFC 7231 §7.1.3).
    private static TimeSpan? ParseRetryAfter(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Retry-After", out var values))
            return null;

        var headerValue = values.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(headerValue))
            return null;

        // Integer seconds form: "Retry-After: 120"
        if (int.TryParse(headerValue.Trim(), out var seconds))
            return TimeSpan.FromSeconds(seconds);

        // HTTP-date form: "Retry-After: Wed, 21 Oct 2015 07:28:00 GMT"
        if (
            DateTimeOffset.TryParseExact(
                headerValue.Trim(),
                "ddd, dd MMM yyyy HH:mm:ss 'GMT'",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal,
                out var retryDate
            )
        )
        {
            var remaining = retryDate - DateTimeOffset.UtcNow;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }

        return null;
    }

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
