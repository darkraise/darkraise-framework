using System.Collections.Concurrent;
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
    private readonly ICrawlTransport _transport;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, Lazy<Task<RobotsLoadResult>>> _robotsByOrigin = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HostSchedule> _hostSchedules = new(StringComparer.OrdinalIgnoreCase);

    public CrawlClient(IRestClient restClient, TimeProvider? clock = null)
        : this(new RestCrawlTransport(restClient), clock)
    {
    }

    internal CrawlClient(ICrawlTransport transport, TimeProvider? clock = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _clock = clock ?? TimeProvider.System;
    }

    public async Task<CrawlFetchResult> FetchAsync(CrawlRequest request, CrawlPolicy policy, CancellationToken cancellationToken = default)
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
                await using var response = await OpenScheduledAsync(currentUri, policy, robotsDelay.Delay, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode is >= 300 and < 400)
                {
                    if (redirects++ >= policy.MaxRedirects)
                        return CrawlFetchResult.Failure(request, CrawlFailureCode.RedirectLimitExceeded, "The document response exceeded the configured redirect limit.", response.ResponseUri, response.StatusCode);
                    if (!Uri.TryCreate(currentUri, response.GetSingleHeader("Location"), out var redirectUri))
                        return CrawlFetchResult.Failure(request, CrawlFailureCode.PolicyRejected, "The document redirect location is invalid.", response.ResponseUri, response.StatusCode);

                    var redirectDecision = policy.ValidateRequest(new CrawlRequest(request.Id, redirectUri, request.ExpectedContent));
                    if (!redirectDecision.IsAllowed)
                        return CrawlFetchResult.Failure(request, CrawlFailureCode.PolicyRejected, redirectDecision.Reason!, response.ResponseUri, response.StatusCode);

                    currentUri = redirectUri;
                    robotsDelay = await ValidateRobotsAsync(request, currentUri, policy, cancellationToken).ConfigureAwait(false);
                    if (robotsDelay.Failure is not null)
                        return robotsDelay.Failure;
                    continue;
                }

                if (response.StatusCode is < 200 or >= 300)
                    return CrawlFetchResult.Failure(request, CrawlFailureCode.HttpFailure, "The document request returned a non-success status.", response.ResponseUri, response.StatusCode);

                if (!IsExpectedContentType(response.ContentType, policy))
                    return CrawlFetchResult.Failure(request, CrawlFailureCode.UnexpectedContentType, "The document response MIME type is not allowed.", response.ResponseUri, response.StatusCode);

                var body = await ReadBodyAsync(response.Content, policy.MaxBodyBytes, cancellationToken).ConfigureAwait(false);
                if (body.ExceededLimit)
                    return CrawlFetchResult.Failure(request, CrawlFailureCode.BodyLimitExceeded, "The document response exceeded the configured body limit.", response.ResponseUri, response.StatusCode);

                return CrawlFetchResult.Success(request, response.ResponseUri, response.StatusCode, response.ContentType!, body.Text!);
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
        var origin = $"{targetUri.Scheme}://{targetUri.IdnHost}";
        var lazy = _robotsByOrigin.GetOrAdd(origin, _ => new Lazy<Task<RobotsLoadResult>>(
            () => LoadRobotsAsync(targetUri, policy, cancellationToken),
            LazyThreadSafetyMode.ExecutionAndPublication));
        return await lazy.Value.ConfigureAwait(false);
    }

    private async Task<RobotsLoadResult> LoadRobotsAsync(Uri targetUri, CrawlPolicy policy, CancellationToken cancellationToken)
    {
        var builder = new UriBuilder(targetUri.Scheme, targetUri.IdnHost, targetUri.IsDefaultPort ? -1 : targetUri.Port, "/robots.txt");
        await using var response = await OpenScheduledAsync(builder.Uri, policy, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is < 200 or >= 300)
            return RobotsLoadResult.Unavailable("robots.txt returned a non-success status.");
        if (response.ContentType is not null && !response.ContentType.StartsWith("text/plain", StringComparison.OrdinalIgnoreCase))
            return RobotsLoadResult.Unavailable("robots.txt returned an unsupported MIME type.");

        var body = await ReadBodyAsync(response.Content, RobotsMaximumBodyBytes, cancellationToken).ConfigureAwait(false);
        if (body.ExceededLimit || body.Text is null)
            return RobotsLoadResult.Unavailable("robots.txt exceeded the configured body limit.");
        return RobotsLoadResult.Available(RobotsRules.Parse(body.Text));
    }

    private async Task<RobotsValidation> ValidateRobotsAsync(CrawlRequest request, Uri targetUri, CrawlPolicy policy, CancellationToken cancellationToken)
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
            : RobotsValidation.Fail(CrawlFetchResult.Failure(request, CrawlFailureCode.RobotsDisallowed, "The target URI is disallowed by robots.txt."));
    }

    private async Task<CrawlTransportResponse> OpenScheduledAsync(Uri uri, CrawlPolicy policy, TimeSpan? robotsDelay, CancellationToken cancellationToken)
    {
        var schedule = _hostSchedules.GetOrAdd(uri.IdnHost, _ => new HostSchedule());
        await schedule.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var releaseGate = true;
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
            var response = await _transport.OpenAsync(uri, policy.UserAgent, policy.RequestTimeout, cancellationToken).ConfigureAwait(false);
            response.AttachDisposeAction(() => schedule.Gate.Release());
            releaseGate = false;
            return response;
        }
        finally
        {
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
        var chunk = new byte[Math.Min(81_920, maximumBytes + 1)];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, Math.Min(chunk.Length, maximumBytes + 1 - (int)buffer.Length)), cancellationToken).ConfigureAwait(false);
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

    private sealed record RobotsLoadResult(RobotsRules? Rules, string Diagnostic)
    {
        public bool IsAvailable => Rules is not null;

        public static RobotsLoadResult Available(RobotsRules rules) => new(rules, string.Empty);

        public static RobotsLoadResult Unavailable(string diagnostic) => new(null, diagnostic);
    }

    private sealed record RobotsValidation(CrawlFetchResult? Failure, TimeSpan? Delay)
    {
        public static RobotsValidation Allow(TimeSpan? delay) => new(null, delay);

        public static RobotsValidation Fail(CrawlFetchResult failure) => new(failure, null);
    }
}
