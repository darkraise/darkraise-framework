using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Internal;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientStreamTests
{
    [Fact]
    public async Task OpenResponseAsync_ExposesLiveResponseMetadataAndDisposesItsContent()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), CancellationToken.None);
        var context = await listener.GetContextAsync();
        var body = Encoding.UTF8.GetBytes("<html>ok</html>");
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "text/html";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body);
        context.Response.Close();

        var response = await responseTask;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Uri(url), response.ResponseUri);
        Assert.Equal("text/html", response.ContentType);
        using (var reader = new StreamReader(response.Content, Encoding.UTF8, leaveOpen: true))
            Assert.Equal("<html>ok</html>", await reader.ReadToEndAsync());

        response.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = response.Content.ReadByte();
        });
    }

    [Fact]
    public async Task OpenResponseAsync_PropagatesCallerCancellation()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });
        using var cancellation = new CancellationTokenSource();

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), cancellation.Token);
        _ = await listener.GetContextAsync();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => responseTask);
    }

    [Fact]
    public async Task OpenResponseAsync_CompletesAfterHeadersBeforeTheBodyIsWritten()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), CancellationToken.None);
        var context = await listener.GetContextAsync();
        var body = Encoding.UTF8.GetBytes("<html>ok</html>");
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "text/html";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body.AsMemory(0, 1));
        await context.Response.OutputStream.FlushAsync();

        var bodyWritten = false;
        try
        {
            var response = await responseTask.WaitAsync(TimeSpan.FromSeconds(1));
            await using (response)
            {
                await context.Response.OutputStream.WriteAsync(body.AsMemory(1));
                bodyWritten = true;
                Assert.Equal("<html>ok</html>", await new StreamReader(response.Content).ReadToEndAsync());
            }
        }
        finally
        {
            if (!bodyWritten)
                await context.Response.OutputStream.WriteAsync(body.AsMemory(1));
            context.Response.Close();
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task RestStreamResponse_DisposalFailureStillReleasesTheResponse(bool asynchronous, bool cancellationFailure)
    {
        var original = new IOException("First cleanup failure.");
        var content = new TestContent(null, disposeFailure: new InvalidOperationException("Later cleanup failure."));
        var body = new FailingDisposeStream(cancellationFailure ? null : original);
        using var deadline = new CancellationTokenSource();
        using var registration = deadline.Token.Register(() =>
        {
            if (cancellationFailure)
                throw original;
        });
        var response = new RestStreamResponse(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = content },
            new DeadlineReadStream(body, deadline)
        );
        var error = asynchronous
            ? await Record.ExceptionAsync(() => response.DisposeAsync().AsTask())
            : Record.Exception(response.Dispose);
        if (cancellationFailure)
            Assert.Same(original, Assert.Single(Assert.IsType<AggregateException>(error).InnerExceptions));
        else
            Assert.Same(original, error);
        response.Dispose();
        await response.DisposeAsync();
        Assert.Equal(1, content.DisposeCount);
        Assert.Equal(1, body.DisposeCount);
        Assert.Throws<ObjectDisposedException>(() => deadline.Cancel());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadStream_AcquisitionFailureReleasesResponseAndPreservesOriginal(bool cleanupThrows)
    {
        var original = new IOException("Stream acquisition failed.");
        var content = new TestContent(null, original, cleanupThrows ? new InvalidOperationException("Cleanup failed.") : null);
        await WithInjectedContentAsync(
            content,
            async client =>
            {
                var error = await Record.ExceptionAsync(() => client.DownloadStreamAsync(client.Get("/").Build()));
                Assert.Same(original, error);
                Assert.Equal(1, content.DisposeCount);
            }
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadStream_DisposalFailureStillReleasesResponse(bool asynchronous)
    {
        var original = new IOException("Stream cleanup failed.");
        var body = new FailingDisposeStream(original);
        var content = new TestContent(body);
        await WithInjectedContentAsync(
            content,
            async client =>
            {
                var stream = await client.DownloadStreamAsync(client.Get("/").Build());
                var error = asynchronous
                    ? await Record.ExceptionAsync(() => stream.DisposeAsync().AsTask())
                    : Record.Exception(stream.Dispose);
                Assert.Same(original, error);
                stream.Dispose();
                await stream.DisposeAsync();
                Assert.Equal(1, content.DisposeCount);
                Assert.False(body.CanRead);
            }
        );
    }

    [Theory]
    [InlineData("Execute", false)]
    [InlineData("Execute", true)]
    [InlineData("OpenResponse", false)]
    [InlineData("OpenResponse", true)]
    [InlineData("DownloadStream", false)]
    [InlineData("DownloadStream", true)]
    public async Task MiddlewareFailure_ReleasesResponseAndPreservesOriginal(string operation, bool cleanupThrows)
    {
        var original = new InvalidOperationException("Middleware failed.");
        var body = new FailingDisposeStream(cleanupThrows ? new HttpRequestException("Cleanup must not trigger retry.") : null);
        var content = new TrackingStreamContent(body);
        var requests = await WithInjectedContentAsync(
            content,
            async client =>
            {
                var request = client.Get("/").Build();
                var error = await Record.ExceptionAsync(async () =>
                {
                    if (operation == "Execute")
                        await client.ExecuteAsync(request);
                    else if (operation == "OpenResponse")
                        await client.OpenResponseAsync(request);
                    else
                        await client.DownloadStreamAsync(request);
                });
                Assert.Same(original, error);
                Assert.Contains(nameof(ReplaceContent), error!.StackTrace);
                Assert.Equal(1, content.DisposeCount);
                Assert.False(body.CanRead);
            },
            original
        );
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ExecuteAsync_ReadFailureSurvivesCleanupFailure()
    {
        var original = new InvalidOperationException("Original buffer failure.");
        var content = new BufferFailureContent(original);
        await WithInjectedContentAsync(
            content,
            async client =>
            {
                var error = await Record.ExceptionAsync(() => client.ExecuteAsync(client.Get("/").Build()));
                Assert.Same(original, error);
                Assert.Contains(nameof(BufferFailureContent), error!.StackTrace);
                Assert.Equal(1, content.DisposeCount);
            }
        );
    }

    private sealed class BufferFailureContent(Exception failure) : HttpContent
    {
        public int DisposeCount { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => throw failure;

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DisposeCount++;
                throw new IOException("Secondary cleanup failure.");
            }
        }
    }

    private sealed class TrackingStreamContent(Stream stream) : StreamContent(stream)
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCount++;
            base.Dispose(disposing);
        }
    }

    [Fact]
    public async Task DownloadStream_StatusFailureSurvivesCleanupFailure()
    {
        var body = new FailingDisposeStream(new InvalidOperationException("Cleanup failed."));
        var content = new TestContent(body);
        await WithInjectedContentAsync(
            content,
            async client =>
            {
                var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
                    client.DownloadStreamAsync(client.Get("/").Build())
                );
                Assert.Contains("503", error.Message);
                Assert.Equal(1, content.DisposeCount);
                Assert.False(body.CanRead);
            },
            statusCode: 503
        );
    }

    private static async Task<int> WithInjectedContentAsync(
        HttpContent content,
        Func<RestClient, Task> test,
        Exception? middlewareFailure = null,
        int statusCode = 200
    )
    {
        using var listener = StartListener(out var url);
        using var safety = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new RestClient(
            new RestClientOptions
            {
                BaseUrl = new Uri(url),
                Timeout = TimeSpan.FromSeconds(2),
                Retry = new RetryOptions { MaxRetries = 2, BaseDelay = TimeSpan.Zero },
            }
        );
        client.Middleware.AddResponse(new ReplaceContent(content, middlewareFailure));
        var requests = 0;
        var server = ServeAsync();
        var worker = test(client);
        try
        {
            await worker.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            client.Dispose();
            await safety.CancelAsync();
            listener.Close();
            try
            {
                await worker.WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (Exception) when (worker.IsCompleted) { }
            await server.WaitAsync(TimeSpan.FromSeconds(1));
        }

        return requests;

        async Task ServeAsync()
        {
            try
            {
                while (!safety.IsCancellationRequested)
                {
                    var context = await listener.GetContextAsync().WaitAsync(safety.Token);
                    requests++;
                    context.Response.StatusCode = statusCode;
                    context.Response.ContentLength64 = 0;
                    context.Response.Close();
                }
            }
            catch (Exception) when (safety.IsCancellationRequested) { }
        }
    }

    private sealed class ReplaceContent(HttpContent content, Exception? failure) : IResponseMiddleware
    {
        public ValueTask ProcessAsync(HttpResponseMessage response)
        {
            response.Content.Dispose();
            response.Content = content;
            if (failure is not null)
                throw failure;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TestContent(Stream? stream, Exception? acquisitionFailure = null, Exception? disposeFailure = null)
        : HttpContent
    {
        public int DisposeCount { get; private set; }

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            acquisitionFailure is null ? Task.FromResult(stream ?? Stream.Null) : Task.FromException<Stream>(acquisitionFailure);

        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            CreateContentReadStreamAsync();

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) =>
            throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCount++;
            base.Dispose(disposing);
            if (disposing && disposeFailure is not null)
                throw disposeFailure;
        }
    }

    private sealed class FailingDisposeStream(Exception? failure) : MemoryStream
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

    // HttpListener cannot bind port 0, so a free port is reserved and released first; another process can take it in
    // between, hence the retry.
    private static HttpListener StartListener(out string url)
    {
        for (var attempt = 1; ; attempt++)
        {
            var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            url = $"http://127.0.0.1:{port}/";

            var listener = new HttpListener();
            listener.Prefixes.Add(url);
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                listener.Close();
            }
        }
    }
}
