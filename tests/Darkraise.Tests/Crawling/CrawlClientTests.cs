using System.Text;
using System.Diagnostics;
using Darkraise.Crawling;
using Darkraise.Crawling.Internal;
using Darkraise.Crawling.Models;
using Darkraise.Crawling.Policy;

namespace Darkraise.Tests.Crawling;

public sealed class CrawlClientTests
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
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nDisallow: /search/");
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
        var transport = new RecordingTransport()
            .Add("https://isach.info/robots.txt", 200, "text/plain", "User-agent: *\nAllow: /\nCrawl-delay: 0.1")
            .Add("https://isach.info/search/story_result.php?search=first", 200, "text/html", "<html>first</html>")
            .Add("https://isach.info/search/story_result.php?search=second", 200, "text/html", "<html>second</html>");
        var client = new CrawlClient(transport, TimeProvider.System);
        var policy = Policy();

        await client.FetchAsync(SearchRequest("first"), policy);
        var elapsed = Stopwatch.StartNew();
        await client.FetchAsync(SearchRequest("second"), policy);

        Assert.True(elapsed.Elapsed >= TimeSpan.FromMilliseconds(85), $"The second request was delayed only {elapsed.Elapsed.TotalMilliseconds:N0} ms.");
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

    private static CrawlRequest SearchRequest(string search = "test") => new(
        $"search-{search}",
        new Uri($"https://isach.info/search/story_result.php?search={search}"),
        CrawlExpectedContent.Html);

    private static CrawlPolicy Policy(int maxBodyBytes = 1_048_576) => CrawlPolicy.Create(
        ["isach.info"],
        "Darkbrary/1.0",
        maxBodyBytes: maxBodyBytes,
        minimumHostInterval: TimeSpan.Zero);

    private sealed class RecordingTransport : ICrawlTransport
    {
        private readonly Dictionary<string, (int StatusCode, string? ContentType, string Body, IReadOnlyDictionary<string, IReadOnlyList<string>> Headers)> _responses = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Stream> _customStreams = new(StringComparer.Ordinal);

        public List<Uri> Opened { get; } = [];

        public RecordingTransport Add(string uri, int statusCode, string? contentType, string body)
        {
            _responses.Add(uri, (statusCode, contentType, body, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)));
            return this;
        }

        public RecordingTransport AddRedirect(string uri, string location)
        {
            _responses.Add(uri, (
                302,
                null,
                string.Empty,
                new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Location"] = [location],
                }));
            return this;
        }

        public RecordingTransport AddStream(string uri, int statusCode, string? contentType, Stream content)
        {
            _responses.Add(uri, (statusCode, contentType, string.Empty, new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)));
            _customStreams.Add(uri, content);
            return this;
        }

        public Task<CrawlTransportResponse> OpenAsync(Uri uri, string userAgent, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Opened.Add(uri);
            var response = _responses[uri.AbsoluteUri];
            return Task.FromResult(new CrawlTransportResponse(
                uri,
                response.StatusCode,
                response.ContentType,
                _customStreams.TryGetValue(uri.AbsoluteUri, out var customStream)
                    ? customStream
                    : new MemoryStream(Encoding.UTF8.GetBytes(response.Body)),
                response.Headers));
        }
    }

    private sealed class ThrowOnReadStream : Stream
    {
        public bool ReadAttempted { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 0;
        public override long Position { get => 0; set => throw new NotSupportedException(); }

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

        public void Release() => _released.TrySetResult();

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _body.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }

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
