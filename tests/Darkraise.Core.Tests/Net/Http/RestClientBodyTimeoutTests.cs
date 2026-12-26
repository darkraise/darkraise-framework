using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Internal;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientBodyTimeoutTests
{
    // On the real clock this bounds only connecting and the response headers, so it is generous; a test
    // times out a body read by advancing its manual clock past it once the body has started.
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData("Execute", false)]
    [InlineData("Execute", true)]
    [InlineData("OpenResponse", false)]
    [InlineData("OpenResponse", true)]
    [InlineData("DownloadStream", false)]
    [InlineData("DownloadStream", true)]
    public async Task ResponseBody_StallObservesDefaultOrExplicitDeadline(string operation, bool explicitTimeout)
    {
        // A partial Content-Length response can stay buffered until the connection closes.
        // Streaming cases need a complete first chunk before they can time the stalled read.
        await using var server = new LocalServer(stallBody: true, operation == "Execute" ? "stall" : "chunked");
        var clock = new ManualClock();
        // The client's own timeout outlasts an explicit one, so only the explicit deadline can fire.
        using var client = new RestClient(
            new RestClientOptions { Timeout = explicitTimeout ? ClientTimeout * 2 : ClientTimeout },
            clock
        );
        var request = new RestRequest(HttpMethod.Get, server.Url) { Timeout = explicitTimeout ? ClientTimeout : null };
        async Task<Exception?> ReadAsync()
        {
            if (operation == "Execute")
            {
                // One deadline covers Execute's headers and body alike, so the clock need not wait for the headers.
                var execute = client.ExecuteAsync(request);
                await server.HeadersSent.Task;
                await clock.AdvanceWhenArmedAsync(ClientTimeout);
                return (await execute).ErrorException;
            }
            await using var response = operation == "OpenResponse" ? await client.OpenResponseAsync(request) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(request);
            var first = new byte[1];
            Assert.Equal(1, await stream.ReadAsync(first));
            var rest = stream.CopyToAsync(Stream.Null);
            await clock.AdvanceWhenArmedAsync(ClientTimeout);
            return await Record.ExceptionAsync(() => rest);
        }
        var read = ReadAsync();
        try
        {
            Assert.IsAssignableFrom<OperationCanceledException>(await read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Trait("Category", "Timing")]
    [Theory]
    [InlineData("Execute")]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task ResponseHeaders_StallObservesDeadline(string operation)
    {
        await using var server = new LocalServer(stallBody: false);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromMilliseconds(250) });
        var read = ReadResponseAsync(client, client.Get(server.Url).Build(), operation);
        try
        {
            Assert.IsAssignableFrom<OperationCanceledException>(await read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData("Execute")]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task ResponseBody_CallerCancellationRemainsActiveAfterHeaders(string operation)
    {
        await using var server = new LocalServer(stallBody: true);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(10) });
        using var cancellation = new CancellationTokenSource();
        var request = client.Get(server.Url).Build();
        var read =
            operation == "Execute"
                ? Record.ExceptionAsync(() => client.ExecuteAsync(request, cancellation.Token)).AsTask()
                : ReadResponseAsync(client, request, operation, cancellation.Token);
        try
        {
            await server.HeadersSent.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await cancellation.CancelAsync();
            Assert.IsAssignableFrom<OperationCanceledException>(await read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task StreamingBody_SynchronousReadObservesDeadline(string operation)
    {
        await using var server = new LocalServer(stallBody: true, "chunked");
        var clock = new ManualClock();
        using var client = new RestClient(new RestClientOptions { Timeout = ClientTimeout }, clock);
        var firstByteRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = Task.Run(async () =>
        {
            await using var response =
                operation == "OpenResponse" ? await client.OpenResponseAsync(client.Get(server.Url).Build()) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(client.Get(server.Url).Build());
            Assert.Equal((int)'x', stream.ReadByte());
            firstByteRead.SetResult();
            Assert.ThrowsAny<OperationCanceledException>(() => stream.ReadByte());
        });
        try
        {
            await Task.WhenAny(firstByteRead.Task, read).WaitAsync(TimeSpan.FromSeconds(3));
            if (firstByteRead.Task.IsCompleted)
                await clock.AdvanceWhenArmedAsync(ClientTimeout);
            await read.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task StreamingBody_ExplicitDeadlineRunsWhileConsumerIsIdle()
    {
        await using var server = new LocalServer(stallBody: true);
        var clock = new ManualClock();
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(10) }, clock);
        var request = client.Get(server.Url).WithTimeout(TimeSpan.FromMilliseconds(250)).Build();
        await using var response = await client.OpenResponseAsync(request).WaitAsync(TimeSpan.FromSeconds(3));
        clock.Advance(TimeSpan.FromMilliseconds(250));
        var read = response.Content.ReadAsync(new byte[1], 0, 1);
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(1)));
        }
        finally
        {
            await response.DisposeAsync();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreamingBody_DisposalCancelsAnOutstandingRead(bool asynchronous)
    {
        await using var server = new LocalServer(stallBody: true, "chunked");
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(10) });
        await using var response = await client
            .OpenResponseAsync(client.Get(server.Url).Build())
            .WaitAsync(TimeSpan.FromSeconds(3));
        var buffer = new byte[1];
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        Assert.Equal(1, await response.Content.ReadAsync(buffer, safety.Token));
        var read = response.Content.ReadAsync(buffer).AsTask();
        try
        {
            if (asynchronous)
                await response.DisposeAsync();
            else
                response.Dispose();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData("Execute", "success")]
    [InlineData("OpenResponse", "success")]
    [InlineData("DownloadStream", "success")]
    [InlineData("Execute", "redirect")]
    [InlineData("OpenResponse", "redirect")]
    [InlineData("DownloadStream", "redirect")]
    [InlineData("Execute", "retry")]
    [InlineData("OpenResponse", "retry")]
    public async Task ResponseBody_SuccessRedirectAndRetryPreserveContent(string operation, string scenario)
    {
        await using var server = new LocalServer(stallBody: true, scenario);
        using var client = new RestClient(
            new RestClientOptions
            {
                Timeout = TimeSpan.FromSeconds(3),
                Retry = new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.Zero },
            }
        );
        async Task<string?> ReadAsync()
        {
            var request = client.Get(server.Url).Build();
            if (operation == "Execute")
                return (await client.ExecuteAsync(request)).Content;
            await using var response = operation == "OpenResponse" ? await client.OpenResponseAsync(request) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(request);
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        }
        var read = ReadAsync();
        try
        {
            Assert.Equal("complete", await read.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal(scenario == "success" ? 1 : 2, server.RequestCount);
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task StreamingBody_TimeoutAfterPartialConsumptionDoesNotRetry(string operation)
    {
        await using var server = new LocalServer(stallBody: true, "chunked");
        var clock = new ManualClock();
        using var client = new RestClient(
            new RestClientOptions
            {
                Timeout = ClientTimeout,
                Retry = new RetryOptions { MaxRetries = 2, BaseDelay = TimeSpan.Zero },
            },
            clock
        );
        async Task ReadAsync()
        {
            var request = client.Get(server.Url).Build();
            await using var response = operation == "OpenResponse" ? await client.OpenResponseAsync(request) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(request);
            var first = new byte[1];
            Assert.Equal(1, await stream.ReadAsync(first));
            Assert.Equal((byte)'x', first[0]);
            var rest = stream.CopyToAsync(Stream.Null);
            await clock.AdvanceWhenArmedAsync(ClientTimeout);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rest);
        }
        var read = ReadAsync();
        try
        {
            await read.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(1, server.RequestCount);
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Trait("Category", "Timing")]
    [Fact]
    public async Task DownloadStream_NonSuccessDoesNotUseRetryPolicy()
    {
        await using var server = new LocalServer(stallBody: true, "retry");
        using var client = new RestClient(
            new RestClientOptions
            {
                Timeout = TimeSpan.FromSeconds(3),
                Retry = new RetryOptions { MaxRetries = 2, BaseDelay = TimeSpan.Zero },
            }
        );
        var open = client.DownloadStreamAsync(client.Get(server.Url).Build());
        try
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => open.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal(1, server.RequestCount);
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(open);
        }
    }

    [Trait("Category", "Timing")]
    [Theory]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task StreamingBody_ExplicitDeadlineIncludesTimeSpentWaitingForHeaders(string operation)
    {
        var clock = new ManualClock();
        await using var server = new LocalServer(stallBody: true, "delayed-headers", clock);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(10) }, clock);
        var read = ReadResponseAsync(client, client.Get(server.Url).WithTimeout(TimeSpan.FromSeconds(2)).Build(), operation);
        try
        {
            await server.HeadersSent.Task.WaitAsync(TimeSpan.FromSeconds(3));
            clock.Advance(TimeSpan.FromSeconds(2) - LocalServer.HeaderDelay);
            var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.True(finished == read, "The deadline restarted after headers.");
            Assert.IsAssignableFrom<OperationCanceledException>(await read);
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Trait("Category", "Timing")]
    [Theory]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task StreamingBody_DefaultTimeoutAllowsAProgressingBodyToOutliveIt(string operation)
    {
        await using var server = new LocalServer(stallBody: true, "trickle");
        var clock = new ManualClock();
        using var client = new RestClient(new RestClientOptions { Timeout = ClientTimeout }, clock);
        var started = clock.GetUtcNow();
        async Task<string> ReadAsync()
        {
            var request = client.Get(server.Url).Build();
            await using var response = operation == "OpenResponse" ? await client.OpenResponseAsync(request) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(request);
            var body = new StringBuilder();
            var buffer = new byte[16];
            while (true)
            {
                var pending = stream.ReadAsync(buffer).AsTask();
                clock.Advance(ClientTimeout * 0.75);
                server.Trickle.Release();
                var count = await pending;
                if (count == 0)
                    return body.ToString();
                body.Append(Encoding.ASCII.GetString(buffer, 0, count));
            }
        }
        var read = ReadAsync();
        try
        {
            Assert.Equal("xxxxxxxx", await read.WaitAsync(TimeSpan.FromSeconds(5)));
            var elapsed = clock.GetUtcNow() - started;
            Assert.True(elapsed > ClientTimeout, $"The trickled body finished in {elapsed}.");
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Trait("Category", "Timing")]
    [Theory]
    [InlineData("OpenResponse")]
    [InlineData("DownloadStream")]
    public async Task StreamingBody_DefaultTimeoutDoesNotRunWhileConsumerIsIdle(string operation)
    {
        await using var server = new LocalServer(stallBody: true, "success");
        var clock = new ManualClock();
        using var client = new RestClient(new RestClientOptions { Timeout = ClientTimeout }, clock);
        async Task<string> ReadAsync()
        {
            var request = client.Get(server.Url).Build();
            await using var response = operation == "OpenResponse" ? await client.OpenResponseAsync(request) : null;
            await using var stream = response?.Content ?? await client.DownloadStreamAsync(request);
            var first = new byte[1];
            Assert.Equal(1, await stream.ReadAsync(first));
            clock.Advance(ClientTimeout * 2);
            using var reader = new StreamReader(stream);
            return (char)first[0] + await reader.ReadToEndAsync();
        }
        var read = ReadAsync();
        try
        {
            Assert.Equal("complete", await read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Fact]
    public async Task StreamingBody_PerReadCancellationInterruptsTheBody()
    {
        await using var server = new LocalServer(stallBody: true);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(10) });
        await using var response = await client
            .OpenResponseAsync(client.Get(server.Url).Build())
            .WaitAsync(TimeSpan.FromSeconds(3));
        using var cancellation = new CancellationTokenSource();
        var read = response.Content.CopyToAsync(Stream.Null, cancellation.Token);
        try
        {
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        finally
        {
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Fact]
    public async Task ExecuteAsync_BodyTimeoutRetriesWithoutExposingTheIncompleteBuffer()
    {
        await using var server = new LocalServer(stallBody: true, "buffered-timeout-retry");
        var clock = new ManualClock();
        var options = new RestClientOptions
        {
            Timeout = TimeSpan.FromSeconds(10),
            Retry = new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.Zero },
        };
        // The handler drains a timed-out response for ResponseDrainTimeout (2 s by default) before closing its
        // connection, and the server accepts the retry only after that close: 2 s of real time on every run.
        var handler = RestClient.CreateHandler(options);
        handler.ResponseDrainTimeout = TimeSpan.Zero;
        using var client = new RestClient(options, clock, handler);
        var request = client.Get(server.Url).WithTimeout(TimeSpan.FromMilliseconds(250)).Build();
        var read = client.ExecuteAsync(request);
        try
        {
            await server.HeadersSent.Task.WaitAsync(TimeSpan.FromSeconds(3));
            clock.Advance(TimeSpan.FromMilliseconds(250));
            var response = await read.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(response.IsSuccessful);
            Assert.Equal("complete", response.Content);
            Assert.Equal(Encoding.ASCII.GetBytes("complete"), response.RawBytes);
            Assert.Equal(2, server.RequestCount);
        }
        finally
        {
            client.Dispose();
            await server.DisposeAsync();
            await JoinAsync(read);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeadlineReadStream_ThrowingCancellationStillDisposesOwnedResources(bool asynchronous)
    {
        using var inner = new MemoryStream();
        using var deadline = new CancellationTokenSource();
        var callbackError = new InvalidOperationException("Cancellation callback failed.");
        using var registration = deadline.Token.Register(() => throw callbackError);
        using var stream = new DeadlineReadStream(inner, deadline);

        var error = asynchronous
            ? await Assert.ThrowsAsync<AggregateException>(() => stream.DisposeAsync().AsTask())
            : Assert.Throws<AggregateException>(stream.Dispose);

        Assert.Same(callbackError, Assert.Single(error.InnerExceptions));
        Assert.Throws<ObjectDisposedException>(() => deadline.Cancel());
        if (asynchronous)
            await stream.DisposeAsync();
        else
            stream.Dispose();
        Assert.False(inner.CanRead);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task DeadlineReadStream_MultipleCleanupFailuresPreserveCancellationFailure(
        bool asynchronous,
        bool cancellationFailure
    )
    {
        var original = new InvalidOperationException("Cancellation callback failed first.");
        var inner = new ThrowingCleanupStream(cancellationFailure ? new IOException("Later inner disposal failure.") : original);
        using var deadline = new CancellationTokenSource();
        using var registration = deadline.Token.Register(() =>
        {
            if (cancellationFailure)
                throw original;
        });
        var stream = new DeadlineReadStream(inner, deadline);
        var error = asynchronous
            ? await Record.ExceptionAsync(() => stream.DisposeAsync().AsTask())
            : Record.Exception(stream.Dispose);
        if (cancellationFailure)
            Assert.Same(original, Assert.Single(Assert.IsType<AggregateException>(error).InnerExceptions));
        else
            Assert.Same(original, error);
        Assert.Equal(1, inner.DisposeCount);
        Assert.False(inner.CanRead);
        Assert.Throws<ObjectDisposedException>(() => deadline.Cancel());
        stream.Dispose();
        await stream.DisposeAsync();
        Assert.Equal(1, inner.DisposeCount);
    }

    private sealed class ThrowingCleanupStream(Exception failure) : MemoryStream
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DisposeCount++;
                throw failure;
            }
        }
    }

    private static async Task<Exception?> ReadResponseAsync(
        RestClient client,
        RestRequest request,
        string operation,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            if (operation == "Execute")
                return (await client.ExecuteAsync(request, cancellationToken)).ErrorException;
            await using var destination = new MemoryStream();
            if (operation == "OpenResponse")
            {
                await using var response = await client.OpenResponseAsync(request, cancellationToken);
                await response.Content.CopyToAsync(destination, CancellationToken.None);
            }
            else
            {
                await using var stream = await client.DownloadStreamAsync(request, cancellationToken);
                await stream.CopyToAsync(destination, CancellationToken.None);
            }
            return null;
        }
        catch (OperationCanceledException exception)
        {
            return exception;
        }
    }

    private static async Task JoinAsync(Task task)
    {
        try
        {
            await task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        catch (Exception) when (task.IsCompleted) { }
    }

    private sealed class LocalServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(10));
        private readonly Task _serve;
        private bool _disposed;

        private readonly ManualClock? _clock;

        public LocalServer(bool stallBody, string scenario = "stall", ManualClock? clock = null)
        {
            _clock = clock;
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
            _serve = ServeAsync(stallBody, scenario);
        }

        public string Url { get; }
        public int RequestCount { get; private set; }
        public TaskCompletionSource HeadersSent { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public static TimeSpan HeaderDelay { get; } = TimeSpan.FromSeconds(1.2);

        // Each trickled chunk, and then the terminating chunk, waits for one release.
        public SemaphoreSlim Trickle { get; } = new(0);

        private async Task ServeAsync(bool stallBody, string scenario)
        {
            try
            {
                var requests = scenario is "retry" or "redirect" or "buffered-timeout-retry" ? 2 : 1;
                for (var index = 0; index < requests; index++)
                {
                    using var connection = await _listener.AcceptTcpClientAsync(_stop.Token);
                    await using var stream = connection.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync(_stop.Token))) { }
                    RequestCount++;
                    if (!stallBody)
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, _stop.Token);
                        continue;
                    }
                    if (scenario == "delayed-headers")
                        _clock!.Advance(HeaderDelay);
                    var response = scenario switch
                    {
                        "buffered-timeout-retry" when index == 0 =>
                            "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n9\r\ndiscarded\r\n",
                        "retry" when index == 0 => "HTTP/1.1 503 Unavailable\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                        "redirect" when index == 0 =>
                            "HTTP/1.1 302 Found\r\nLocation: /next\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
                        "stall" or "delayed-headers" => "HTTP/1.1 200 OK\r\nContent-Length: 100\r\nConnection: close\r\n\r\nx",
                        "chunked" => "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n",
                        "trickle" => "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\nConnection: close\r\n\r\n",
                        _ => "HTTP/1.1 200 OK\r\nContent-Length: 8\r\nConnection: close\r\n\r\ncomplete",
                    };
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response), _stop.Token);
                    await stream.FlushAsync(_stop.Token);
                    if (scenario == "chunked")
                        await stream.WriteAsync(Encoding.ASCII.GetBytes("1\r\nx\r\n"), _stop.Token);
                    HeadersSent.TrySetResult();
                    for (var trickled = 0; scenario == "trickle" && trickled < 8; trickled++)
                    {
                        await Trickle.WaitAsync(_stop.Token);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes("1\r\nx\r\n"), _stop.Token);
                    }
                    if (scenario == "trickle")
                    {
                        await Trickle.WaitAsync(_stop.Token);
                        await stream.WriteAsync(Encoding.ASCII.GetBytes("0\r\n\r\n"), _stop.Token);
                    }
                    if (scenario == "buffered-timeout-retry" && index == 0)
                    {
                        try
                        {
                            var probe = new byte[1];
                            while (await stream.ReadAsync(probe, _stop.Token) != 0) { }
                        }
                        catch (IOException) { }
                    }
                    if (scenario is "stall" or "chunked" or "delayed-headers")
                        await Task.Delay(Timeout.InfiniteTimeSpan, _stop.Token);
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            // A listener stopped between two accepts refuses the next one as not listening before it looks at the token.
            catch (InvalidOperationException) when (_stop.IsCancellationRequested) { }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
                return;
            _disposed = true;
            await _stop.CancelAsync();
            _listener.Stop();
            await _serve.WaitAsync(TimeSpan.FromSeconds(3));
            _stop.Dispose();
            Trickle.Dispose();
        }
    }
}
