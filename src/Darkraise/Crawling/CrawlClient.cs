using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Text;
using Darkraise.Crawling.Contracts;
using Darkraise.Crawling.Internal;
using Darkraise.Crawling.Models;
using Darkraise.Crawling.Policy;
using Darkraise.Crawling.Robots;
using Darkraise.Net.Http;

namespace Darkraise.Crawling;

public sealed class CrawlClient : ICrawlClient
{
    private const int RobotsMaximumBodyBytes = 262_144;

    // A definitive answer such as 404 or a wrong MIME type would otherwise cost another request and
    // host interval on every fetch; it still expires so a later robots.txt deployment is noticed.
    private static readonly TimeSpan DefinitiveRobotsFailureLifetime = TimeSpan.FromHours(1);
    private readonly ICrawlTransport _transport;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, Lazy<Task<RobotsLoadResult>>> _robotsByOrigin = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ConcurrentDictionary<string, HostSchedule> _hostSchedules = new(StringComparer.OrdinalIgnoreCase);

    public CrawlClient(IRestClient restClient, TimeProvider? clock = null)
        : this(new RestCrawlTransport(restClient), clock) { }

    internal CrawlClient(ICrawlTransport transport, TimeProvider? clock = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<CrawlFetchResult> FetchAsync(
        CrawlRequest request,
        CrawlPolicy policy,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(policy);
        var decision = policy.ValidateRequest(request);
        if (!decision.IsAllowed)
            return CrawlFetchResult.Failure(request, CrawlFailureCode.PolicyRejected, decision.Reason!);

        try
        {
            var currentUri = request.Uri;
            var robotsDelay = await ValidateRobotsAsync(request, currentUri, policy, cancellationToken).ConfigureAwait(false);
            if (robotsDelay.Failure is not null)
                return robotsDelay.Failure;

            for (var redirects = 0; ; )
            {
                var response = await OpenScheduledAsync(currentUri, policy, robotsDelay.Delay, cancellationToken)
                    .ConfigureAwait(false);
                var failed = false;
                try
                {
                    if (response.StatusCode is >= 300 and < 400)
                    {
                        if (redirects++ >= policy.MaxRedirects)
                            return CrawlFetchResult.Failure(
                                request,
                                CrawlFailureCode.RedirectLimitExceeded,
                                "The document response exceeded the configured redirect limit.",
                                response.ResponseUri,
                                response.StatusCode
                            );
                        if (!Uri.TryCreate(currentUri, response.GetSingleHeader("Location"), out var redirectUri))
                            return CrawlFetchResult.Failure(
                                request,
                                CrawlFailureCode.PolicyRejected,
                                "The document redirect location is invalid.",
                                response.ResponseUri,
                                response.StatusCode
                            );

                        var redirectDecision = policy.ValidateRequest(
                            new CrawlRequest(request.Id, redirectUri, request.ExpectedContent)
                        );
                        if (!redirectDecision.IsAllowed)
                            return CrawlFetchResult.Failure(
                                request,
                                CrawlFailureCode.PolicyRejected,
                                redirectDecision.Reason!,
                                response.ResponseUri,
                                response.StatusCode
                            );

                        await response.DisposeAsync().ConfigureAwait(false);
                        currentUri = redirectUri;
                        robotsDelay = await ValidateRobotsAsync(request, currentUri, policy, cancellationToken)
                            .ConfigureAwait(false);
                        if (robotsDelay.Failure is not null)
                            return robotsDelay.Failure;
                        continue;
                    }

                    if (response.StatusCode is < 200 or >= 300)
                        return CrawlFetchResult.Failure(
                            request,
                            CrawlFailureCode.HttpFailure,
                            "The document request returned a non-success status.",
                            response.ResponseUri,
                            response.StatusCode
                        );

                    if (!IsExpectedContentType(response.ContentType, policy))
                        return CrawlFetchResult.Failure(
                            request,
                            CrawlFailureCode.UnexpectedContentType,
                            "The document response MIME type is not allowed.",
                            response.ResponseUri,
                            response.StatusCode
                        );

                    var body = await ReadBodyAsync(response.Content, policy.MaxBodyBytes, cancellationToken)
                        .ConfigureAwait(false);
                    if (body.ExceededLimit)
                        return CrawlFetchResult.Failure(
                            request,
                            CrawlFailureCode.BodyLimitExceeded,
                            "The document response exceeded the configured body limit.",
                            response.ResponseUri,
                            response.StatusCode
                        );

                    return CrawlFetchResult.Success(
                        request,
                        response.ResponseUri,
                        response.StatusCode,
                        response.ContentType!,
                        body.Text!
                    );
                }
                catch
                {
                    failed = true;
                    throw;
                }
                finally
                {
                    try
                    {
                        await response.DisposeAsync().ConfigureAwait(false);
                    }
                    catch when (failed) { }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return CrawlFetchResult.Failure(request, CrawlFailureCode.TransportFailure, exception.Message);
        }
    }

    private async Task<RobotsLoadResult> GetRobotsAsync(Uri targetUri, CrawlPolicy policy, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var origin = $"{targetUri.Scheme}://{targetUri.IdnHost}";
        while (true)
        {
            var lazy = _robotsByOrigin.GetOrAdd(
                origin,
                key =>
                {
                    Lazy<Task<RobotsLoadResult>>? entry = null;
                    entry = new Lazy<Task<RobotsLoadResult>>(
                        () => LoadCachedRobotsAsync(targetUri, policy, key, entry!),
                        LazyThreadSafetyMode.ExecutionAndPublication
                    );
                    return entry;
                }
            );
            var result = await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (result.ExpiresUtc is { } expires && _clock.GetUtcNow() >= expires)
            {
                _robotsByOrigin.TryRemove(new KeyValuePair<string, Lazy<Task<RobotsLoadResult>>>(origin, lazy));
                continue;
            }
            result.Failure?.Throw();
            return result;
        }
    }

    private async Task<RobotsLoadResult> LoadCachedRobotsAsync(
        Uri targetUri,
        CrawlPolicy policy,
        string origin,
        Lazy<Task<RobotsLoadResult>> entry
    )
    {
        RobotsLoadResult result;
        try
        {
            result = await LoadRobotsAsync(targetUri, policy, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // The producer observes failures even when every caller has stopped waiting.
            result = new RobotsLoadResult(null, exception.Message, ExceptionDispatchInfo.Capture(exception));
        }
        if (!result.IsAvailable && result.ExpiresUtc is null)
            _robotsByOrigin.TryRemove(new KeyValuePair<string, Lazy<Task<RobotsLoadResult>>>(origin, entry));
        return result;
    }

    private async Task<RobotsLoadResult> LoadRobotsAsync(Uri targetUri, CrawlPolicy policy, CancellationToken cancellationToken)
    {
        // Timer limits are narrower than TimeSpan; summing milliseconds also avoids tick overflow.
        var admissionMilliseconds = Math.Min(
            uint.MaxValue - 1d,
            policy.MinimumHostInterval.TotalMilliseconds + policy.RequestTimeout.TotalMilliseconds
        );
        using var admission = new CancellationTokenSource(TimeSpan.FromMilliseconds(admissionMilliseconds), _clock);
        var builder = new UriBuilder(
            targetUri.Scheme,
            targetUri.IdnHost,
            targetUri.IsDefaultPort ? -1 : targetUri.Port,
            "/robots.txt"
        );
        var response = await OpenScheduledAsync(builder.Uri, policy, null, cancellationToken, admission).ConfigureAwait(false);
        var failed = false;
        try
        {
            if (response.StatusCode is < 200 or >= 300)
                return Unavailable(
                    "robots.txt returned a non-success status.",
                    definitive: response.StatusCode is < 500 and not (408 or 429)
                );
            if (
                response.ContentType is not null
                && !response.ContentType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase)
            )
                return Unavailable("robots.txt returned an unsupported MIME type.", definitive: true);

            var body = await ReadBodyAsync(response.Content, RobotsMaximumBodyBytes, cancellationToken).ConfigureAwait(false);
            if (body.ExceededLimit || body.Text is null)
                return Unavailable("robots.txt exceeded the configured body limit.", definitive: true);
            return RobotsLoadResult.Available(RobotsRules.Parse(body.Text));
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            try
            {
                await response.DisposeAsync().ConfigureAwait(false);
            }
            catch when (failed) { }
        }
    }

    private RobotsLoadResult Unavailable(string diagnostic, bool definitive) =>
        new(null, diagnostic, ExpiresUtc: definitive ? _clock.GetUtcNow() + DefinitiveRobotsFailureLifetime : null);

    private async Task<RobotsValidation> ValidateRobotsAsync(
        CrawlRequest request,
        Uri targetUri,
        CrawlPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var robots = await GetRobotsAsync(targetUri, policy, cancellationToken).ConfigureAwait(false);
        if (!robots.IsAvailable)
        {
            return policy.RobotsRequired
                ? RobotsValidation.Fail(CrawlFetchResult.Failure(request, CrawlFailureCode.RobotsUnavailable, robots.Diagnostic))
                : RobotsValidation.Allow(null);
        }

        var decision = robots.Rules!.Evaluate(targetUri, policy.UserAgent);
        return decision.IsAllowed
            ? RobotsValidation.Allow(decision.CrawlDelay)
            : RobotsValidation.Fail(
                CrawlFetchResult.Failure(
                    request,
                    CrawlFailureCode.RobotsDisallowed,
                    "The target URI is disallowed by robots.txt."
                )
            );
    }

    private async Task<CrawlTransportResponse> OpenScheduledAsync(
        Uri uri,
        CrawlPolicy policy,
        TimeSpan? robotsDelay,
        CancellationToken cancellationToken,
        CancellationTokenSource? admission = null
    )
    {
        var schedule = _hostSchedules.GetOrAdd(uri.IdnHost, _ => new HostSchedule());
        try
        {
            await schedule.Gate.WaitAsync(admission?.Token ?? cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            admission?.Dispose();
        }
        var releaseGate = true;
        CancellationTokenSource? timeout = null;
        CancellationTokenSource? deadline = null;
        try
        {
            var delay = Max(policy.MinimumHostInterval, robotsDelay ?? TimeSpan.Zero);
            var now = _clock.GetUtcNow();
            if (schedule.LastRequestStarted is { } lastStarted)
            {
                var remaining = delay - (now - lastStarted);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining, _clock, cancellationToken).ConfigureAwait(false);
            }
            schedule.LastRequestStarted = _clock.GetUtcNow();
            // The transport deadline runs on the injected clock, like admission and host scheduling.
            timeout = new CancellationTokenSource(policy.RequestTimeout, _clock);
            deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            var response = await _transport
                .OpenAsync(uri, policy.UserAgent, policy.RequestTimeout, deadline.Token)
                .ConfigureAwait(false);
            response.AttachDeadline(deadline);
            deadline = null;
            var ownedTimeout = timeout;
            timeout = null;
            response.AttachDisposeAction(() =>
            {
                try
                {
                    ownedTimeout.Dispose();
                }
                finally
                {
                    schedule.Gate.Release();
                }
            });
            releaseGate = false;
            return response;
        }
        finally
        {
            deadline?.Dispose();
            timeout?.Dispose();
            if (releaseGate)
                schedule.Gate.Release();
        }
    }

    private static bool IsExpectedContentType(string? contentType, CrawlPolicy policy)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return false;
        var mediaType = contentType.Split(';', 2)[0].Trim();
        return policy.AllowedContentTypes.Contains(mediaType);
    }

    private static async Task<BoundedBody> ReadBodyAsync(Stream stream, int maximumBytes, CancellationToken cancellationToken)
    {
        await using var buffer = new MemoryStream();
        var sentinel = (long)maximumBytes + 1;
        var chunk = new byte[(int)Math.Min(81_920L, sentinel)];
        while (true)
        {
            var read = await stream
                .ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, sentinel - buffer.Length)), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            if (buffer.Length > maximumBytes)
                return BoundedBody.TooLarge;
        }

        var bytes = buffer.ToArray();
        var offset = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        return new BoundedBody(Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset), false);
    }

    private static TimeSpan Max(TimeSpan first, TimeSpan second) => first >= second ? first : second;

    private sealed class HostSchedule
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public DateTimeOffset? LastRequestStarted { get; set; }
    }

    private sealed record BoundedBody(string? Text, bool ExceededLimit)
    {
        public static BoundedBody TooLarge { get; } = new(null, true);
    }

    /// <summary>An unavailable result with no expiry is transient and is evicted as soon as it completes.</summary>
    private sealed record RobotsLoadResult(
        RobotsRules? Rules,
        string Diagnostic,
        ExceptionDispatchInfo? Failure = null,
        DateTimeOffset? ExpiresUtc = null
    )
    {
        public bool IsAvailable => Rules is not null;

        public static RobotsLoadResult Available(RobotsRules rules) => new(rules, string.Empty);
    }

    private sealed record RobotsValidation(CrawlFetchResult? Failure, TimeSpan? Delay)
    {
        public static RobotsValidation Allow(TimeSpan? delay) => new(null, delay);

        public static RobotsValidation Fail(CrawlFetchResult failure) => new(failure, null);
    }
}
