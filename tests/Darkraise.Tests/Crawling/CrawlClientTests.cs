using System.Diagnostics;
using System.Text;
using Darkraise.Crawling;
using Darkraise.Crawling.Internal;
using Darkraise.Crawling.Models;
using Darkraise.Crawling.Policy;

namespace Darkraise.Tests.Crawling;

public sealed partial class CrawlClientTests
{
    [Fact]
    public async Task FetchAsync_RequiresPermittingRobotsBeforeDocumentRequest()
    {
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\n")
            .Add("https://isach.info/search/story_result.php?search=test", 200, "text/html", "<html>ok</html>");
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy());

        Assert.True(result.IsSuccess);
        Assert.Equal("<html>ok</html>", result.Body);
        Assert.Equal(["/robots.txt", "/search/story_result.php?search=test"], transport.Opened.Select(uri => uri.PathAndQuery));
    }

    [Fact]
    public async Task FetchAsync_ReturnsRobotsDisallowedWithoutOpeningTheDocument()
    {
        var transport = new RecordingTransport().Add(
            "https://isach.info/robots.txt",
            200,
            "text/plain",
            "User-agent: *\nDisallow: /search/"
        );
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy());

        Assert.Equal(CrawlFailureCode.RobotsDisallowed, result.FailureCode);
        Assert.Equal(["/robots.txt"], transport.Opened.Select(uri => uri.PathAndQuery));
    }

    [Fact]
    public async Task FetchAsync_RejectsRedirectToDifferentHost()
    {
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /")
            .AddRedirect("https://isach.info/search/story_result.php?search=test", "https://elsewhere.example/result");
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy());

        Assert.Equal(CrawlFailureCode.PolicyRejected, result.FailureCode);
        Assert.DoesNotContain(transport.Opened, uri => uri.Host == "elsewhere.example");
    }

    [Fact]
    public async Task FetchAsync_RejectsNonHtmlResponseBeforeReadingBody()
    {
        var body = new ThrowOnReadStream();
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /")
            .AddStream("https://isach.info/search/story_result.php?search=test", 200, "application/pdf", body);
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy());

        Assert.Equal(CrawlFailureCode.UnexpectedContentType, result.FailureCode);
        Assert.False(body.ReadAttempted);
    }

    [Fact]
    public async Task FetchAsync_ReturnsBodyLimitExceededAndNeverPartialBody()
    {
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /")
            .Add("https://isach.info/search/story_result.php?search=test", 200, "text/html", new string('x', 11));
        var client = new CrawlClient(transport, TimeProvider.System);

        var result = await client.FetchAsync(SearchRequest(), Policy(maxBodyBytes: 10));

        Assert.Equal(CrawlFailureCode.BodyLimitExceeded, result.FailureCode);
        Assert.Null(result.Body);
    }

    [Fact]
    public async Task FetchAsync_UsesTheLargerRobotsDelayForSameHostRequests()
    {
        var clock = new ManualClock();
        var opened = new Dictionary<string, DateTimeOffset>();
        var transport = new DelegateTransport(
            (uri, _) =>
            {
                opened[uri.AbsolutePath] = clock.GetUtcNow();
                return Task.FromResult(
                    uri.AbsolutePath == "/robots.txt"
                        ? Response(uri, new MemoryStream("User-agent: *\nAllow: /\nCrawl-delay: 0.1"u8.ToArray()))
                        : Response(uri)
                );
            }
        );
        var client = new CrawlClient(transport, clock);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));

        // The delay counts from the previous request's start, so a stopwatch started after the first fetch returned
        // came up short whenever that fetch was slow; both starts are read off the injected clock instead.
        Assert.Equal(
            "healthy",
            (await AdvanceUntilDoneAsync(clock, client.FetchAsync(RobotsRequest("first"), RobotsPolicy(), safety.Token))).Body
        );
        Assert.Equal(
            "healthy",
            (await AdvanceUntilDoneAsync(clock, client.FetchAsync(RobotsRequest("second"), RobotsPolicy(), safety.Token))).Body
        );

        var gap = opened["/second"] - opened["/first"];
        Assert.True(
            gap >= TimeSpan.FromMilliseconds(100),
            $"The second request started {gap.TotalMilliseconds:N0} ms after the first."
        );
    }

    private static async Task<CrawlFetchResult> AdvanceUntilDoneAsync(ManualClock clock, Task<CrawlFetchResult> fetch)
    {
        while (!fetch.IsCompleted)
        {
            clock.Advance(TimeSpan.FromMilliseconds(5));
            await Task.Delay(1);
        }
        return await fetch;
    }

    [Fact]
    public async Task FetchAsync_HoldsThePerHostGateUntilTheResponseBodyIsConsumed()
    {
        var firstBody = new BlockingReadStream("<html>first</html>");
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /")
            .AddStream("https://isach.info/search/story_result.php?search=first", 200, "text/html", firstBody)
            .Add("https://isach.info/search/story_result.php?search=second", 200, "text/html", "<html>second</html>");
        var client = new CrawlClient(transport, TimeProvider.System);

        var first = client.FetchAsync(SearchRequest("first"), Policy());
        await firstBody.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
        var second = client.FetchAsync(SearchRequest("second"), Policy());
        await Task.Delay(30);

        Assert.DoesNotContain(transport.Opened, uri => uri.Query == "?search=second");

        firstBody.Release();
        await Task.WhenAll(first, second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchAsync_InjectedBodyStallObservesPolicyDeadline(bool robotsBody)
    {
        var body = new BlockingReadStream("<html>late</html>");
        var transport = new RecordingTransport();
        if (robotsBody)
            transport.AddStream("https://deadline.example/robots.txt", 200, "text/plain", body);
        else
            transport
                .Add("https://deadline.example/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\n")
                .AddStream("https://deadline.example/first", 200, "text/html", body);
        transport.Add("https://deadline.example/second", 200, "text/html", "<html>second</html>");
        var client = new CrawlClient(transport);
        var policy = CrawlPolicy.Create(
            ["deadline.example"],
            "DeadlineTest/1.0",
            requestTimeout: TimeSpan.FromMilliseconds(250),
            minimumHostInterval: TimeSpan.Zero
        );
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var fetch = client.FetchAsync(
            new CrawlRequest("first", new Uri("https://deadline.example/first"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        Task<CrawlFetchResult>? nextFetch = null;
        try
        {
            var result = await fetch.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(CrawlFailureCode.TransportFailure, result.FailureCode);
            Assert.Null(result.Body);
            if (!robotsBody)
            {
                nextFetch = client.FetchAsync(
                    new CrawlRequest("second", new Uri("https://deadline.example/second"), CrawlExpectedContent.Html),
                    policy,
                    safety.Token
                );
                var next = await nextFetch.WaitAsync(TimeSpan.FromSeconds(1));
                Assert.Equal("<html>second</html>", next.Body);
            }
        }
        finally
        {
            body.Release();
            await safety.CancelAsync();
            try
            {
                await fetch.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (OperationCanceledException) { }
            if (nextFetch is not null)
            {
                try
                {
                    await nextFetch.WaitAsync(TimeSpan.FromSeconds(1));
                }
                catch (OperationCanceledException) { }
            }
            body.Dispose();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchAsync_InjectedBodyPropagatesCallerCancellation(bool robotsBody)
    {
        using var body = new BlockingReadStream("<html>late</html>");
        var transport = new RecordingTransport();
        if (robotsBody)
            transport.AddStream("https://cancel.example/robots.txt", 200, "text/plain", body);
        else
            transport
                .Add("https://cancel.example/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\n")
                .AddStream("https://cancel.example/document", 200, "text/html", body);
        var client = new CrawlClient(transport);
        var policy = CrawlPolicy.Create(["cancel.example"], "DeadlineTest/1.0", minimumHostInterval: TimeSpan.Zero);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var fetch = client.FetchAsync(
            new CrawlRequest("document", new Uri("https://cancel.example/document"), CrawlExpectedContent.Html),
            policy,
            cancellation.Token
        );
        try
        {
            await body.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch.WaitAsync(TimeSpan.FromSeconds(1)));
        }
        finally
        {
            body.Release();
            await cancellation.CancelAsync();
            try
            {
                await fetch.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (OperationCanceledException) { }
            await body.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task FetchAsync_RedirectAndBodyLimitReleaseTheHostGate()
    {
        var transport = new RecordingTransport()
            .Add("https://limits.example/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\n")
            .AddRedirect("https://limits.example/first", "/large")
            .Add("https://limits.example/large", 200, "text/html", "too large")
            .Add("https://limits.example/second", 200, "text/html", "ok");
        var client = new CrawlClient(transport);
        var policy = CrawlPolicy.Create(
            ["limits.example"],
            "DeadlineTest/1.0",
            maxBodyBytes: 3,
            requestTimeout: TimeSpan.FromSeconds(1),
            minimumHostInterval: TimeSpan.Zero
        );
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var first = await client.FetchAsync(
            new CrawlRequest("first", new Uri("https://limits.example/first"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        Assert.Equal(CrawlFailureCode.BodyLimitExceeded, first.FailureCode);
        Assert.Null(first.Body);
        var second = await client.FetchAsync(
            new CrawlRequest("second", new Uri("https://limits.example/second"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        Assert.True(second.IsSuccess);
        Assert.Equal("ok", second.Body);
    }

    [Fact]
    public async Task FetchAsync_ReleasesHttpRedirectBeforeLoadingHttpsRobots()
    {
        var opened = new List<string>();
        var redirectDisposed = false;
        var transport = new DelegateTransport(
            (uri, token) =>
            {
                opened.Add(uri.AbsoluteUri);
                if (uri.AbsoluteUri == "https://redirect.example/robots.txt")
                    Assert.True(redirectDisposed);
                var redirect = uri.AbsoluteUri == "http://redirect.example/document";
                var response = new CrawlTransportResponse(
                    uri,
                    redirect ? 302 : 200,
                    uri.AbsolutePath == "/robots.txt" ? "text/plain" : "text/html",
                    new MemoryStream(
                        Encoding.UTF8.GetBytes(uri.AbsolutePath == "/robots.txt" ? "User-agent: *\nAllow: /" : "final content")
                    ),
                    redirect
                        ? new Dictionary<string, IReadOnlyList<string>> { ["Location"] = ["https://redirect.example/document"] }
                        : new Dictionary<string, IReadOnlyList<string>>(),
                    disposableOwner: redirect ? new CallbackOwner(() => redirectDisposed = true) : null
                );
                return Task.FromResult(response);
            }
        );
        var client = new CrawlClient(transport);
        var policy = CrawlPolicy.Create(
            ["redirect.example"],
            "RedirectTest/1.0",
            allowHttp: true,
            minimumHostInterval: TimeSpan.Zero
        );
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var fetch = client.FetchAsync(
            new CrawlRequest("redirect", new Uri("http://redirect.example/document"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        try
        {
            var result = await fetch.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(result.IsSuccess);
            Assert.Equal("final content", result.Body);
            var next = await client.FetchAsync(
                new CrawlRequest("next", new Uri("https://redirect.example/next"), CrawlExpectedContent.Html),
                policy,
                safety.Token
            );
            Assert.Equal("final content", next.Body);
            Assert.Equal(
                [
                    "http://redirect.example/robots.txt",
                    "http://redirect.example/document",
                    "https://redirect.example/robots.txt",
                    "https://redirect.example/document",
                    "https://redirect.example/next",
                ],
                opened
            );
        }
        finally
        {
            await safety.CancelAsync();
            try
            {
                await fetch.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (OperationCanceledException) { }
        }
    }

    private sealed class DelegateTransport(Func<Uri, CancellationToken, Task<CrawlTransportResponse>> open) : ICrawlTransport
    {
        public Task<CrawlTransportResponse> OpenAsync(
            Uri uri,
            string userAgent,
            TimeSpan timeout,
            CancellationToken cancellationToken
        ) => open(uri, cancellationToken);
    }

    private sealed class CallbackOwner(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }

    [Theory]
    [InlineData(false, "stream")]
    [InlineData(true, "stream")]
    [InlineData(false, "owner")]
    [InlineData(true, "owner")]
    [InlineData(false, "async-owner")]
    [InlineData(true, "async-owner")]
    [InlineData(false, "all")]
    [InlineData(true, "all")]
    [InlineData(false, "cancellation")]
    [InlineData(true, "cancellation")]
    public async Task TransportResponse_DisposalFailureStillReleasesEveryOwner(bool asynchronous, string failure)
    {
        var original = new InvalidOperationException("Original disposal failure.");
        var secondary = new IOException("Later disposal failure.");
        var stream = new DisposalStream(failure is "stream" or "all" ? original : null);
        var ownerCount = 0;
        var asyncOwnerCount = 0;
        var releaseCount = 0;
        var response = new CrawlTransportResponse(
            new Uri("https://cleanup.example/"),
            200,
            "text/html",
            stream,
            new Dictionary<string, IReadOnlyList<string>>(),
            new CallbackOwner(() =>
            {
                ownerCount++;
                if (failure is "owner" or "all")
                    throw failure == "all" ? secondary : original;
            }),
            new AsyncCallbackOwner(() =>
            {
                asyncOwnerCount++;
                if (failure is "async-owner" or "all")
                    throw failure == "all" ? secondary : original;
            })
        );
        using var deadline = new CancellationTokenSource();
        using var registration = deadline.Token.Register(() =>
        {
            if (failure == "cancellation")
                throw original;
        });
        response.AttachDeadline(deadline);
        response.AttachDisposeAction(() => releaseCount++);

        var error = asynchronous
            ? await Record.ExceptionAsync(() => response.DisposeAsync().AsTask())
            : Record.Exception(response.Dispose);
        if (failure == "cancellation")
            Assert.Same(original, Assert.Single(Assert.IsType<AggregateException>(error).InnerExceptions));
        else
            Assert.Same(original, error);
        response.Dispose();
        await response.DisposeAsync();
        Assert.Equal(1, stream.DisposeCount);
        Assert.Equal(1, ownerCount);
        Assert.Equal(1, asyncOwnerCount);
        Assert.Equal(1, releaseCount);
        Assert.Throws<ObjectDisposedException>(() => deadline.Cancel());
    }

    [Theory]
    [InlineData("stream")]
    [InlineData("owner")]
    [InlineData("cancellation")]
    public async Task FetchAsync_DisposalFailureReleasesTheHostGate(string failure)
    {
        var stream = new DisposalStream(failure == "stream" ? new IOException("Stream disposal failed.") : null);
        var ownerCount = 0;
        var transport = new DelegateTransport(
            (uri, token) =>
            {
                if (failure == "cancellation" && uri.AbsolutePath == "/first")
                    token.Register(() => throw new IOException("Cancellation callback failed."));
                return Task.FromResult(
                    new CrawlTransportResponse(
                        uri,
                        200,
                        uri.AbsolutePath == "/robots.txt" ? "text/plain" : "text/html",
                        uri.AbsolutePath == "/first"
                            ? stream
                            : new MemoryStream(
                                Encoding.UTF8.GetBytes(uri.AbsolutePath == "/robots.txt" ? "User-agent: *\nAllow: /" : "healthy")
                            ),
                        new Dictionary<string, IReadOnlyList<string>>(),
                        new CallbackOwner(() =>
                        {
                            ownerCount++;
                            if (failure == "owner" && uri.AbsolutePath == "/first")
                                throw new IOException("Owner failed.");
                        })
                    )
                );
            }
        );
        var client = new CrawlClient(transport);
        var policy = CrawlPolicy.Create(["cleanup.example"], "CleanupTest/1.0", minimumHostInterval: TimeSpan.Zero);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var first = await client.FetchAsync(
            new CrawlRequest("first", new Uri("https://cleanup.example/first"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        Assert.Equal(CrawlFailureCode.TransportFailure, first.FailureCode);
        var next = await client.FetchAsync(
            new CrawlRequest("next", new Uri("https://cleanup.example/next"), CrawlExpectedContent.Html),
            policy,
            safety.Token
        );
        Assert.Equal("healthy", next.Body);
        Assert.Equal(3, ownerCount);
        Assert.Equal(1, stream.DisposeCount);
    }

    private sealed class AsyncCallbackOwner(Action dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class DisposalStream(Exception? failure) : MemoryStream(Encoding.UTF8.GetBytes("content"))
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCount++;
            base.Dispose(disposing);
            if (disposing && failure is not null)
                throw failure;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FetchAsync_ReadFailureSurvivesCleanupFailure(bool robotsBody, bool callerCancelled)
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var original = callerCancelled
            ? (Exception)new OperationCanceledException(cancellation.Token)
            : new IOException("Original read failure.");
        var body = new ReadAndDisposeFailureStream(original, callerCancelled ? cancellation.Cancel : null);
        var transport = new DelegateTransport(
            (uri, token) =>
                Task.FromResult(
                    new CrawlTransportResponse(
                        uri,
                        200,
                        uri.AbsolutePath == "/robots.txt" ? "text/plain" : "text/html",
                        (uri.AbsolutePath == "/robots.txt") == robotsBody
                            ? body
                            : new MemoryStream(Encoding.UTF8.GetBytes("User-agent: *\nAllow: /")),
                        new Dictionary<string, IReadOnlyList<string>>()
                    )
                )
        );
        var client = new CrawlClient(transport);
        var fetch = client.FetchAsync(
            new CrawlRequest("read", new Uri("https://read.example/document"), CrawlExpectedContent.Html),
            CrawlPolicy.Create(["read.example"], "ReadTest/1.0", minimumHostInterval: TimeSpan.Zero),
            cancellation.Token
        );
        if (callerCancelled)
            Assert.Same(original, await Record.ExceptionAsync(() => fetch));
        else
            Assert.Equal(original.Message, (await fetch).Diagnostic);
        Assert.Equal(1, body.DisposeCount);
    }

    private sealed class ReadAndDisposeFailureStream(Exception failure, Action? beforeRead) : MemoryStream
    {
        public int DisposeCount { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            beforeRead?.Invoke();
            return ValueTask.FromException<int>(failure);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DisposeCount++;
                throw new InvalidOperationException("Secondary cleanup failure.");
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RobotsLoad_CallerCancellationDoesNotPoisonOtherCallers(bool secondAlreadyWaiting)
    {
        var body = new BlockingReadStream("User-agent: *\nAllow: /");
        var robotsCalls = 0;
        var transport = new DelegateTransport(
            (uri, token) =>
            {
                if (uri.AbsolutePath == "/robots.txt")
                    Interlocked.Increment(ref robotsCalls);
                return Task.FromResult(
                    Response(uri, uri.AbsolutePath == "/robots.txt" ? body : new MemoryStream(Encoding.UTF8.GetBytes("healthy")))
                );
            }
        );
        var client = new CrawlClient(transport);
        var policy = RobotsPolicy();
        using var firstCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var first = client.FetchAsync(RobotsRequest("first"), policy, firstCancellation.Token);
        Task<CrawlFetchResult>? second = null;
        try
        {
            await body.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            if (secondAlreadyWaiting)
                second = client.FetchAsync(RobotsRequest("second"), policy, safety.Token);
            await firstCancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(1)));
            second ??= client.FetchAsync(RobotsRequest("second"), policy, safety.Token);
            body.Release();
            Assert.Equal("healthy", (await second.WaitAsync(TimeSpan.FromSeconds(1))).Body);
            Assert.Equal("healthy", (await client.FetchAsync(RobotsRequest("third"), policy, safety.Token)).Body);
            Assert.Equal(1, robotsCalls);
        }
        finally
        {
            var producerObserver = client.FetchAsync(RobotsRequest("cleanup"), policy, CancellationToken.None);
            body.Release();
            await firstCancellation.CancelAsync();
            await safety.CancelAsync();
            await JoinFetchesAsync(first, second, producerObserver);
            await body.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(1));
        }
    }

    [Theory]
    [InlineData("fault")]
    [InlineData("cancelled")]
    [InlineData("status")]
    [InlineData("throttled")]
    public async Task RobotsLoad_UnsuccessfulSharedEntryIsReplacedAndSuccessRemainsCached(string failure)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var transport = new DelegateTransport(
            async (uri, token) =>
            {
                if (uri.AbsolutePath == "/robots.txt" && Interlocked.Increment(ref calls) == 1)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                    if (failure == "fault")
                        throw new IOException("First robots failed.");
                    if (failure == "cancelled")
                        throw new OperationCanceledException("First robots cancelled.");
                    return new CrawlTransportResponse(
                        uri,
                        failure == "status" ? 503 : 429,
                        "text/plain",
                        new MemoryStream(Encoding.UTF8.GetBytes("unavailable")),
                        new Dictionary<string, IReadOnlyList<string>>()
                    );
                }
                return Response(uri);
            }
        );
        var client = new CrawlClient(transport);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var first = client.FetchAsync(RobotsRequest("first"), RobotsPolicy(), safety.Token);
        Task<CrawlFetchResult>? second = null;
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(1));
            second = client.FetchAsync(RobotsRequest("second"), RobotsPolicy(), safety.Token);
            release.TrySetResult();
            var expected = failure is "fault" or "cancelled"
                ? CrawlFailureCode.TransportFailure
                : CrawlFailureCode.RobotsUnavailable;
            Assert.Equal(expected, (await first.WaitAsync(TimeSpan.FromSeconds(1))).FailureCode);
            Assert.Equal(expected, (await second.WaitAsync(TimeSpan.FromSeconds(1))).FailureCode);
            Assert.Equal("healthy", (await client.FetchAsync(RobotsRequest("retry"), RobotsPolicy(), safety.Token)).Body);
            Assert.Equal("healthy", (await client.FetchAsync(RobotsRequest("cached"), RobotsPolicy(), safety.Token)).Body);
            Assert.Equal(2, calls);
        }
        finally
        {
            var producerObserver = client.FetchAsync(RobotsRequest("cleanup"), RobotsPolicy(), CancellationToken.None);
            release.TrySetResult();
            await safety.CancelAsync();
            await JoinFetchesAsync(first, second, producerObserver);
        }
    }

    [Theory]
    [InlineData("status")]
    [InlineData("mime")]
    [InlineData("body-limit")]
    public async Task RobotsLoad_DefinitiveUnavailableResultIsReusedUntilItExpires(string failure)
    {
        var clock = new ManualClock();
        var robotsCalls = 0;
        var transport = new DelegateTransport(
            (uri, token) =>
            {
                if (uri.AbsolutePath != "/robots.txt" || Interlocked.Increment(ref robotsCalls) > 1)
                    return Task.FromResult(Response(uri));
                return Task.FromResult(
                    new CrawlTransportResponse(
                        uri,
                        failure == "status" ? 404 : 200,
                        failure == "mime" ? "image/png" : "text/plain",
                        new MemoryStream(
                            Encoding.UTF8.GetBytes(failure == "body-limit" ? new string('x', 262_145) : "unavailable")
                        ),
                        new Dictionary<string, IReadOnlyList<string>>()
                    )
                );
            }
        );
        var client = new CrawlClient(transport, clock);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));

        Assert.Equal(
            CrawlFailureCode.RobotsUnavailable,
            (await client.FetchAsync(RobotsRequest("first"), RobotsPolicy(), safety.Token)).FailureCode
        );
        clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(
            CrawlFailureCode.RobotsUnavailable,
            (await client.FetchAsync(RobotsRequest("second"), RobotsPolicy(), safety.Token)).FailureCode
        );
        Assert.Equal(1, robotsCalls);

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("healthy", (await client.FetchAsync(RobotsRequest("expired"), RobotsPolicy(), safety.Token)).Body);
        Assert.Equal(2, robotsCalls);
    }

    [Fact]
    public async Task FetchAsync_TransportDeadlineFollowsTheInjectedClock()
    {
        var clock = new ManualClock();
        var documentOpened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new DelegateTransport(
            async (uri, token) =>
            {
                if (uri.AbsolutePath == "/robots.txt")
                    return Response(uri);
                documentOpened.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Response(uri);
            }
        );
        var client = new CrawlClient(transport, clock);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var fetch = client.FetchAsync(RobotsRequest("stalled"), RobotsPolicy(timeoutMilliseconds: 60_000), safety.Token);
        try
        {
            await documentOpened.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.False(fetch.IsCompleted);
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal(CrawlFailureCode.TransportFailure, (await fetch.WaitAsync(TimeSpan.FromSeconds(2))).FailureCode);
        }
        finally
        {
            await safety.CancelAsync();
            await JoinFetchesAsync(fetch);
        }
    }

    [Fact]
    public async Task RobotsLoad_AllCancelledBodyWaitersLeaveBoundedProducerAndPermitRetry()
    {
        var body = new BlockingReadStream("User-agent: *\nAllow: /");
        var calls = 0;
        var transport = new DelegateTransport(
            (uri, token) =>
                Task.FromResult(
                    uri.AbsolutePath == "/robots.txt" && Interlocked.Increment(ref calls) == 1
                        ? Response(uri, body)
                        : Response(uri)
                )
        );
        var client = new CrawlClient(transport);
        var policy = RobotsPolicy(timeoutMilliseconds: 150);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var first = client.FetchAsync(RobotsRequest("first"), policy, cancellation.Token);
        var second = client.FetchAsync(RobotsRequest("second"), policy, cancellation.Token);
        try
        {
            await body.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(1)));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(1)));
            await body.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(1));
            var retry = await client.FetchAsync(RobotsRequest("retry"), policy, safety.Token);
            // Disposal can signal before the producer publishes its failed result.
            if (!retry.IsSuccess)
            {
                Assert.Equal(CrawlFailureCode.TransportFailure, retry.FailureCode);
                retry = await client.FetchAsync(RobotsRequest("retry-after-completion"), policy, safety.Token);
            }
            Assert.Equal("healthy", retry.Body);
            Assert.Equal(2, calls);
        }
        finally
        {
            var producerObserver = client.FetchAsync(RobotsRequest("cleanup"), policy, CancellationToken.None);
            body.Release();
            await cancellation.CancelAsync();
            await safety.CancelAsync();
            await JoinFetchesAsync(first, second, producerObserver);
            await body.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(1));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RobotsLoad_AdmissionExpiresWithoutReleasingOccupiedGate(bool cancelEveryWaiter)
    {
        var holderBody = new BlockingReadStream("holder");
        var httpsRobotsCalls = 0;
        var barrierOpened = false;
        var transport = new DelegateTransport(
            (uri, token) =>
            {
                if (uri.Scheme == "https" && uri.AbsolutePath == "/robots.txt")
                    Interlocked.Increment(ref httpsRobotsCalls);
                if (uri.AbsolutePath == "/barrier")
                    barrierOpened = true;
                return Task.FromResult(uri.AbsolutePath == "/holder" ? Response(uri, holderBody) : Response(uri));
            }
        );
        var client = new CrawlClient(transport);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var waiters = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var holder = client.FetchAsync(RobotsRequest("holder", "http"), RobotsPolicy(), safety.Token);
        Task<CrawlFetchResult>? first = null;
        Task<CrawlFetchResult>? second = null;
        Task<CrawlFetchResult>? barrier = null;
        try
        {
            await holderBody.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            first = client.FetchAsync(RobotsRequest("first"), RobotsPolicy(timeoutMilliseconds: 100), waiters.Token);
            second = client.FetchAsync(RobotsRequest("second"), RobotsPolicy(timeoutMilliseconds: 100), waiters.Token);
            if (cancelEveryWaiter)
            {
                await waiters.CancelAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(1)));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(1)));
                await Task.Delay(500, safety.Token);
            }
            else
            {
                Assert.Equal(CrawlFailureCode.TransportFailure, (await first.WaitAsync(TimeSpan.FromSeconds(1))).FailureCode);
                Assert.Equal(CrawlFailureCode.TransportFailure, (await second.WaitAsync(TimeSpan.FromSeconds(1))).FailureCode);
            }
            Assert.Equal(0, httpsRobotsCalls);
            barrier = client.FetchAsync(RobotsRequest("barrier", "http"), RobotsPolicy(), safety.Token);
            Assert.False(barrierOpened);
            holderBody.Release();
            Assert.Equal("holder", (await holder.WaitAsync(TimeSpan.FromSeconds(1))).Body);
            Assert.Equal("healthy", (await barrier.WaitAsync(TimeSpan.FromSeconds(1))).Body);
            Assert.Equal(0, httpsRobotsCalls);
            Assert.Equal("healthy", (await client.FetchAsync(RobotsRequest("retry"), RobotsPolicy(), safety.Token)).Body);
            Assert.Equal(1, httpsRobotsCalls);
        }
        finally
        {
            var producerObserver = first is null
                ? null
                : client.FetchAsync(RobotsRequest("cleanup"), RobotsPolicy(timeoutMilliseconds: 100), CancellationToken.None);
            holderBody.Release();
            await waiters.CancelAsync();
            await safety.CancelAsync();
            await JoinFetchesAsync(holder, first, second, barrier, producerObserver);
        }
    }

    [Fact]
    public async Task RobotsLoad_QueuedAdmissionAndSchedulingRetainFullTransportBudget()
    {
        var holderBody = new BlockingReadStream("holder");
        var transport = new DelegateTransport(
            async (uri, token) =>
            {
                if (uri.AbsolutePath == "/holder")
                    return Response(uri, holderBody);
                if (uri.Scheme == "https" && uri.AbsolutePath == "/robots.txt")
                    await Task.Delay(125, token);
                return Response(uri);
            }
        );
        var client = new CrawlClient(transport);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var holder = client.FetchAsync(RobotsRequest("holder", "http"), RobotsPolicy(), safety.Token);
        Task<CrawlFetchResult>? queued = null;
        try
        {
            await holderBody.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(1));
            var elapsed = Stopwatch.StartNew();
            queued = client.FetchAsync(
                RobotsRequest("queued"),
                RobotsPolicy(timeoutMilliseconds: 250, intervalMilliseconds: 500),
                safety.Token
            );
            await Task.Delay(75, safety.Token);
            holderBody.Release();
            Assert.Equal("holder", (await holder.WaitAsync(TimeSpan.FromSeconds(1))).Body);
            Assert.Equal("healthy", (await queued.WaitAsync(TimeSpan.FromSeconds(3))).Body);
            Assert.True(elapsed.Elapsed >= TimeSpan.FromMilliseconds(900));
        }
        finally
        {
            var producerObserver = queued is null
                ? null
                : client.FetchAsync(
                    RobotsRequest("cleanup"),
                    RobotsPolicy(timeoutMilliseconds: 250, intervalMilliseconds: 500),
                    CancellationToken.None
                );
            holderBody.Release();
            await safety.CancelAsync();
            await JoinFetchesAsync(holder, queued, producerObserver);
        }
    }

    [Fact]
    public async Task RobotsLoad_AdmissionDurationDoesNotOverflowForLargePolicyInterval()
    {
        var client = new CrawlClient(
            new DelegateTransport(
                (uri, token) =>
                    Task.FromResult(Response(uri, new MemoryStream(Encoding.UTF8.GetBytes("User-agent: *\nDisallow: /"))))
            )
        );
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var policy = CrawlPolicy.Create(
            ["robots.example"],
            "RobotsTest/1.0",
            minimumHostInterval: TimeSpan.MaxValue,
            requestTimeout: TimeSpan.FromSeconds(1)
        );
        var result = await client.FetchAsync(RobotsRequest("blocked"), policy, safety.Token);
        Assert.Equal(CrawlFailureCode.RobotsDisallowed, result.FailureCode);
    }

    private static CrawlTransportResponse Response(Uri uri, Stream? content = null) =>
        new(
            uri,
            200,
            uri.AbsolutePath == "/robots.txt" ? "text/plain" : "text/html",
            content
                ?? new MemoryStream(
                    Encoding.UTF8.GetBytes(uri.AbsolutePath == "/robots.txt" ? "User-agent: *\nAllow: /" : "healthy")
                ),
            new Dictionary<string, IReadOnlyList<string>>()
        );

    private static CrawlRequest RobotsRequest(string path, string scheme = "https") =>
        new(path, new Uri($"{scheme}://robots.example/{path}"), CrawlExpectedContent.Html);

    private static CrawlPolicy RobotsPolicy(int timeoutMilliseconds = 2000, int intervalMilliseconds = 0) =>
        CrawlPolicy.Create(
            ["robots.example"],
            "RobotsTest/1.0",
            allowHttp: true,
            requestTimeout: TimeSpan.FromMilliseconds(timeoutMilliseconds),
            minimumHostInterval: TimeSpan.FromMilliseconds(intervalMilliseconds)
        );

    private static async Task JoinFetchesAsync(params Task?[] tasks)
    {
        var started = tasks.OfType<Task>().ToArray();
        try
        {
            await Task.WhenAll(started).WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception) when (started.All(task => task.IsCompleted)) { }
    }

    private static CrawlRequest SearchRequest(string search = "test") =>
        new(
            $"search-{search}",
            new Uri($"https://isach.info/search/story_result.php?search={search}"),
            CrawlExpectedContent.Html
        );

    private static CrawlPolicy Policy(int maxBodyBytes = 1_048_576) =>
        CrawlPolicy.Create(["isach.info"], "Darkbrary/1.0", maxBodyBytes: maxBodyBytes, minimumHostInterval: TimeSpan.Zero);

    private sealed class ManualClock : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = new(2026, 10, 16, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
                return _now;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan duration)
        {
            ManualTimer[] due;
            lock (_gate)
            {
                _now += duration;
                due = _timers.Where(timer => timer.DueUtc <= _now).ToArray();
                foreach (var timer in due)
                    _timers.Remove(timer);
            }
            foreach (var timer in due)
                timer.Fire();
        }

        private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset DueUtc { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._gate)
                {
                    clock._timers.Remove(this);
                    if (dueTime == Timeout.InfiniteTimeSpan)
                        return true;
                    DueUtc = clock._now + dueTime;
                    clock._timers.Add(this);
                }
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (clock._gate)
                    clock._timers.Remove(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class RecordingTransport : ICrawlTransport
    {
        private readonly Dictionary<
            string,
            (int StatusCode, string? ContentType, string Body, IReadOnlyDictionary<string, IReadOnlyList<string>> Headers)
        > _responses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Stream> _customStreams = new(StringComparer.Ordinal);

        public List<Uri> Opened { get; } = [];

        public RecordingTransport Add(string uri, int statusCode, string? contentType, string body)
        {
            _responses.Add(
                uri,
                (statusCode, contentType, body, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase))
            );
            return this;
        }

        public RecordingTransport AddRedirect(string uri, string location)
        {
            _responses.Add(
                uri,
                (
                    302,
                    null,
                    string.Empty,
                    new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase) { ["Location"] = [location] }
                )
            );
            return this;
        }

        public RecordingTransport AddStream(string uri, int statusCode, string? contentType, Stream content)
        {
            _responses.Add(
                uri,
                (
                    statusCode,
                    contentType,
                    string.Empty,
                    new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                )
            );
            _customStreams.Add(uri, content);
            return this;
        }

        public Task<CrawlTransportResponse> OpenAsync(
            Uri uri,
            string userAgent,
            TimeSpan timeout,
            CancellationToken cancellationToken
        )
        {
            Opened.Add(uri);
            var response = _responses[uri.AbsoluteUri];
            return Task.FromResult(
                new CrawlTransportResponse(
                    uri,
                    response.StatusCode,
                    response.ContentType,
                    _customStreams.TryGetValue(uri.AbsoluteUri, out var customStream)
                        ? customStream
                        : new MemoryStream(Encoding.UTF8.GetBytes(response.Body)),
                    response.Headers
                )
            );
        }
    }

    private sealed class ThrowOnReadStream : Stream
    {
        public bool ReadAttempted { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 0;
        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ReadAttempted = true;
            throw new InvalidOperationException("The MIME boundary must prevent reads.");
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadAttempted = true;
            throw new InvalidOperationException("The MIME boundary must prevent reads.");
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BlockingReadStream : Stream
    {
        private readonly byte[] _body;
        private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _offset;

        public BlockingReadStream(string body)
        {
            _body = Encoding.UTF8.GetBytes(body);
        }

        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
                Disposed.TrySetResult();
        }

        public void Release() => _released.TrySetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _body.Length;
        public override long Position
        {
            get => _offset;
            set => throw new NotSupportedException();
        }

        public override void Flush() { }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadStarted.TrySetResult();
            await _released.Task.WaitAsync(cancellationToken);
            if (_offset >= _body.Length)
                return 0;
            var count = Math.Min(buffer.Length, _body.Length - _offset);
            _body.AsMemory(_offset, count).CopyTo(buffer);
            _offset += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
