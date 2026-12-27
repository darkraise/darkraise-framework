using System.Net;
using Darkraise.Net;
using Darkraise.Net.ProxyProviders;
using Darkraise.Tests.Net.Http;

namespace Darkraise.Tests.Net.ProxyProviders;

public sealed class ProxyFetchTests
{
    private const string ListUrl = "http://stub.test/list";

    private const string Body = "1.2.3.4:80";

    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(3);

    [Theory]
    [InlineData("FreeProxyList")]
    [InlineData("GimmeProxy")]
    [InlineData("OpenProxy")]
    [InlineData("ProxyList")]
    [InlineData("ProxyScrape")]
    [InlineData("PubProxy")]
    [InlineData("SslProxies")]
    public async Task A_cancelled_call_throws_from_every_provider(string provider)
    {
        IProxyProvider subject = provider switch
        {
            "FreeProxyList" => new FreeProxyListProvider(),
            "GimmeProxy" => new GimmeProxyProvider(),
            "OpenProxy" => new OpenProxyProvider(),
            "ProxyList" => new ProxyListProvider(),
            "ProxyScrape" => new ProxyScrapeProvider(),
            "PubProxy" => new PubProxyProvider(),
            _ => new SslProxiesProvider(),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            subject.GetProxiesAsync(new CancellationToken(canceled: true)).WaitAsync(Guard)
        );
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("server-error")]
    [InlineData("connection-error")]
    [InlineData("timeout")]
    public async Task The_fetch_returns_the_body_or_null_and_disposes_the_response(string row)
    {
        var content = new CountingContent(Body);
        var handler = new ScriptedHandler(
            row switch
            {
                "ok" => ScriptedHandler.Respond(HttpStatusCode.OK, content),
                "server-error" => ScriptedHandler.Respond(HttpStatusCode.InternalServerError, content),
                "connection-error" => ScriptedHandler.Fail(HttpRequestError.ConnectionError),
                _ => ScriptedHandler.Stall(),
            }
        );
        using var client = new HttpClient(handler);
        if (row == "timeout")
            client.Timeout = TimeSpan.FromMilliseconds(50);

        var body = await HttpProxyProviderBase.FetchStringAsync(client, ListUrl, CancellationToken.None).WaitAsync(Guard);

        Assert.Equal(row == "ok" ? Body : null, body);
        Assert.Equal(1, handler.Calls);
        if (row is "ok" or "server-error")
            Assert.Equal(1, content.Disposals);
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("invalid-url")]
    public async Task The_fetch_lets_cancellation_and_other_failures_through(string row)
    {
        var handler = new ScriptedHandler(ScriptedHandler.Stall());
        using var client = new HttpClient(handler);

        if (row == "cancelled")
        {
            using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                HttpProxyProviderBase.FetchStringAsync(client, ListUrl, caller.Token).WaitAsync(Guard)
            );
            return;
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HttpProxyProviderBase.FetchStringAsync(client, "not a url", CancellationToken.None).WaitAsync(Guard)
        );
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(16 * 1024 * 1024 + 1, false)]
    [InlineData(16 * 1024 * 1024, true)]
    public async Task A_body_over_16_MiB_is_a_failed_fetch(int length, bool returned)
    {
        var handler = new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.OK, new ByteArrayContent(Bytes(length))));
        using var client = new HttpClient(handler);

        var body = await HttpProxyProviderBase.FetchStringAsync(client, ListUrl, CancellationToken.None).WaitAsync(Guard);

        if (returned)
            Assert.Equal(length, body!.Length);
        else
            Assert.Null(body);
    }

    [Fact]
    public async Task A_stalled_body_ends_at_the_client_timeout()
    {
        using var client = new HttpClient(new ScriptedHandler(StalledBody())) { Timeout = TimeSpan.FromMilliseconds(200) };

        var body = await HttpProxyProviderBase
            .FetchStringAsync(client, ListUrl, CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Null(body);

        // Its limit is far off, so that on a busy machine too it is the caller who ends the fetch.
        using var patient = new HttpClient(new ScriptedHandler(StalledBody())) { Timeout = TimeSpan.FromMinutes(5) };
        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HttpProxyProviderBase.FetchStringAsync(patient, ListUrl, caller.Token).WaitAsync(TimeSpan.FromSeconds(10))
        );
    }

    private static byte[] Bytes(int length)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, (byte)'a');
        return bytes;
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> StalledBody() =>
        (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) });

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CountingContent(string text) : StringContent(text)
    {
        private int _disposals;

        public int Disposals => Volatile.Read(ref _disposals);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Interlocked.Increment(ref _disposals);
            base.Dispose(disposing);
        }
    }
}
