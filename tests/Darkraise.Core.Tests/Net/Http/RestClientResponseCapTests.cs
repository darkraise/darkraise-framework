using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientResponseCapTests
{
    private const int Cap = 1024;

    [Theory]
    [InlineData("length")]
    [InlineData("no-length")]
    public async Task A_body_over_the_cap_is_refused_and_keeps_its_status_and_headers(string row)
    {
        var handler = new ScriptedHandler(
            Answer(
                HttpStatusCode.OK,
                () => row == "length" ? Bytes(4096) : new StreamContent(new ForwardOnlyStream(new byte[4096]))
            )
        );
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = Cap);

        var response = await client.Get("").ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.ContainsKey("X-Test"));
        Assert.Equal(new Uri("http://stub.test/"), response.ResponseUri);
        AssertRefused(response);
    }

    [Fact]
    public async Task A_refused_response_is_not_replayed()
    {
        var handler = new ScriptedHandler(
            Answer(HttpStatusCode.OK, () => Bytes(4096)),
            ScriptedHandler.Respond(HttpStatusCode.OK)
        );
        using var client = ScriptedHandler.Client(
            handler,
            o =>
            {
                o.MaxResponseBytes = Cap;
                o.Retry = Policy();
            }
        );

        var response = await client.Get("").ExecuteAsync();

        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertRefused(response);
    }

    [Fact]
    public async Task A_body_at_the_cap_is_returned_whole()
    {
        var handler = new ScriptedHandler(Answer(HttpStatusCode.OK, () => Bytes(Cap)));
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = Cap);

        var response = await client.Get("").ExecuteAsync();

        Assert.Equal(Cap, response.RawBytes!.Length);
        Assert.True(response.IsSuccessful);
        Assert.Null(response.ErrorException);
    }

    [Theory]
    [InlineData("HEAD", HttpStatusCode.OK, 4096L)]
    [InlineData("GET", HttpStatusCode.NoContent, 4096L)]
    [InlineData("GET", HttpStatusCode.NotModified, 4096L)]
    [InlineData("HEAD", HttpStatusCode.OK, 3_000_000_000L)]
    [InlineData("GET", HttpStatusCode.NoContent, 3_000_000_000L)]
    [InlineData("GET", HttpStatusCode.NotModified, 3_000_000_000L)]
    public async Task A_response_without_a_body_is_exempt(string method, HttpStatusCode status, long declaredLength)
    {
        var handler = new ScriptedHandler(
            Answer(
                status,
                () =>
                {
                    var content = new ByteArrayContent([]);
                    content.Headers.ContentLength = declaredLength;
                    return content;
                }
            )
        );
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = Cap);

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Parse(method), ""));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(status != HttpStatusCode.NotModified, response.IsSuccessful);
        Assert.Null(response.ErrorException);
        Assert.Empty(response.RawBytes!);
    }

    [Fact]
    public async Task Decompressed_bytes_count_against_the_cap()
    {
        const int size = 1024 * 1024;
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(new byte[size]);
        var answer = LoopbackServer.Response(200, compressed.ToArray(), "Content-Encoding: gzip");
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(answer);
        });
        using var client = new RestClient(new RestClientOptions { MaxResponseBytes = 65_536 });

        var response = await client.Get(server.Url).ExecuteAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertRefused(response);

        await using var opened = await client.OpenResponseAsync(client.Get(server.Url).Build());
        Assert.Equal(size, await CountAsync(opened.Content));

        await using var download = await client.DownloadStreamAsync(client.Get(server.Url).Build());
        Assert.Equal(size, await CountAsync(download));
    }

    [Fact]
    public async Task A_refused_503_is_replayed_for_a_safe_request()
    {
        var handler = new ScriptedHandler(
            Answer(HttpStatusCode.ServiceUnavailable, () => Bytes(100_000)),
            Answer(HttpStatusCode.OK, () => new StringContent("ok"))
        );
        using var client = ScriptedHandler.Client(
            handler,
            o =>
            {
                o.MaxResponseBytes = 65_536;
                o.Retry = Policy();
            }
        );

        var response = await client.Get("").ExecuteAsync();

        Assert.Equal(2, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", response.Content);
    }

    [Fact]
    public void The_cap_defaults_to_64_MiB_and_is_validated()
    {
        Assert.Equal(67_108_864, new RestClientOptions().MaxResponseBytes);

        foreach (var refused in new[] { 0, -1, (long)int.MaxValue + 1 })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new RestClient(new RestClientOptions { MaxResponseBytes = refused })
            );

        foreach (var accepted in new long[] { 1, int.MaxValue })
        {
            using var client = new RestClient(new RestClientOptions { MaxResponseBytes = accepted });
            Assert.Equal(accepted, client.Options.MaxResponseBytes);
        }
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(4096, 0)]
    public async Task Response_middleware_runs_after_the_body_is_buffered(int bodyBytes, int seenBytes)
    {
        var handler = new ScriptedHandler(Answer(HttpStatusCode.OK, () => Bytes(bodyBytes)));
        using var client = ScriptedHandler.Client(handler, o => o.MaxResponseBytes = Cap);
        var recorder = new RecordingMiddleware();
        client.Middleware.AddResponse(recorder);

        await client.Get("").ExecuteAsync();

        Assert.Equal(seenBytes, recorder.Length);
        Assert.Equal("text/plain", recorder.MediaType);
    }

    private static RetryOptions Policy() => new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(1) };

    private static ByteArrayContent Bytes(int count)
    {
        var content = new ByteArrayContent(new byte[count]);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        return content;
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer(
        HttpStatusCode status,
        Func<HttpContent> content
    ) =>
        (_, _) =>
        {
            var response = new HttpResponseMessage(status) { Content = content() };
            response.Headers.TryAddWithoutValidation("X-Test", "1");
            return Task.FromResult(response);
        };

    private static void AssertRefused(RestResponse response)
    {
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        Assert.False(response.IsSuccessful);
        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.ConfigurationLimitExceeded, error.HttpRequestError);
    }

    private static async Task<long> CountAsync(Stream stream)
    {
        var buffer = new byte[81_920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
            total += read;

        return total;
    }

    private sealed class ForwardOnlyStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }

    private sealed class RecordingMiddleware : IResponseMiddleware
    {
        public long Length { get; private set; } = -1;

        public string? MediaType { get; private set; }

        public ValueTask ProcessAsync(HttpResponseMessage response)
        {
            Length = response.Content.ReadAsStream().Length;
            MediaType = response.Content.Headers.ContentType?.MediaType;
            return ValueTask.CompletedTask;
        }
    }
}
