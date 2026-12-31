using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

// Answers of a real server: without a body, compressed, damaged and broken off.
public sealed class RestClientAnswerSiteTests
{
    // Long and not regular, so that a half of it, compressed, is no whole one.
    private static readonly string Text = string.Join(' ', Enumerable.Range(0, 5000).Select(i => i * 7919 % 10007));

    [Theory]
    [InlineData("GET", 204)]
    [InlineData("GET", 205)]
    [InlineData("HEAD", 200)]
    public async Task A_typed_call_whose_answer_has_no_body_succeeds_without_a_value(string method, int status)
    {
        await using var site = new HttpSite(call => call.AnswerAsync(status, status == 200 ? "{\"value\":4}" : ""));
        using var client = JsonClient();

        var response = await client.ExecuteAsync<NetPayload>(new RestRequest(HttpMethod.Parse(method), site.Url));

        Assert.True(response.IsSuccessful);
        Assert.Null(response.ErrorException);
        Assert.Null(response.Data);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    public async Task An_empty_answer_where_JSON_was_promised_fails(int status)
    {
        await using var site = new HttpSite(call => call.AnswerAsync(status, "", "Content-Type: application/json"));
        using var client = JsonClient();

        var response = await client.Get(site.Url).ExecuteAsync<NetPayload>();

        Assert.False(response.IsSuccessful);
        Assert.IsAssignableFrom<JsonException>(response.ErrorException);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
    }

    [Theory]
    [InlineData("gzip", false)]
    [InlineData("gzip", true)]
    [InlineData("deflate", false)]
    [InlineData("deflate", true)]
    [InlineData("br", false)]
    [InlineData("br", true)]
    public async Task A_compressed_body_is_read(string encoding, bool redirected)
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/from"
                ? call.AnswerAsync(302, "", "Location: /to")
                : call.AnswerAsync(200, Compress(encoding), $"Content-Encoding: {encoding}", "Content-Type: text/plain")
        );
        using var client = new RestClient();

        var response = await client.Get(site.Url + (redirected ? "from" : "to")).ExecuteAsync();

        Assert.Null(response.ErrorException);
        Assert.Equal(Text, response.Content);
        Assert.Equal("/to", response.ResponseUri!.AbsolutePath);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    public async Task A_compressed_body_that_breaks_off_is_a_failed_response(string encoding)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(BrokenOff(encoding));
            connection.Close();
        });
        using var client = new RestClient();

        AssertBrokenOff(await client.Get(server.Url).ExecuteAsync());
    }

    // Not over the loopback, as in RestClientContentTests.A_body_that_is_no_brotli_is_a_failed_response.
    [Fact]
    public async Task A_brotli_body_that_breaks_off_is_a_failed_response()
    {
        using var client = CannedClient(BrokenOff("br"));

        AssertBrokenOff(await client.Get("http://stub.test/").ExecuteAsync());
    }

    [Theory]
    [InlineData("GET", 2)]
    [InlineData("POST", 1)]
    public async Task A_damaged_body_is_asked_for_again_when_that_is_safe(string method, int calls)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(
                connection.Index == 0 ? Damaged("gzip") : LoopbackServer.Response(200, "whole"u8.ToArray())
            );
            connection.Close();
        });
        using var client = new RestClient(o => o.Retry = new RetryOptions { MaxRetries = 1, BaseDelay = TimeSpan.Zero });

        var response = await client.ExecuteAsync(new RestRequest(HttpMethod.Parse(method), server.Url));

        Assert.Equal(calls, server.RequestHeads);
        Assert.Equal(calls == 2 ? "whole" : null, response.Content);
        if (calls == 1)
            Assert.Equal(
                HttpRequestError.InvalidResponse,
                Assert.IsType<HttpRequestException>(response.ErrorException).HttpRequestError
            );
    }

    [Theory]
    [InlineData("gzip", false)]
    [InlineData("gzip", true)]
    [InlineData("deflate", false)]
    [InlineData("deflate", true)]
    public async Task A_damaged_body_that_is_read_as_a_stream_throws_at_the_read(string encoding, bool download)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(Damaged(encoding));
            connection.Close();
        });
        using var client = new RestClient();

        await AssertReadThrowsAsync<InvalidDataException>(client, server.Url, download);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stream_that_is_no_brotli_throws_at_the_read(bool download)
    {
        using var client = CannedClient(
            LoopbackServer.Response(200, "this is not compressed at all"u8.ToArray(), "Content-Encoding: br")
        );

        await AssertReadThrowsAsync<InvalidOperationException>(client, "http://stub.test/", download);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("chunk")]
    [InlineData("between-chunks")]
    public async Task A_body_that_breaks_off_is_a_failed_response(string where)
    {
        await using var server = BreakingOff(where);
        using var client = new RestClient();

        AssertBrokenOff(await client.Get(server.Url).ExecuteAsync());
    }

    [Theory]
    [InlineData("length", false)]
    [InlineData("length", true)]
    [InlineData("chunk", false)]
    [InlineData("chunk", true)]
    [InlineData("between-chunks", false)]
    [InlineData("between-chunks", true)]
    public async Task A_stream_that_breaks_off_throws_at_the_read(string where, bool download)
    {
        await using var server = BreakingOff(where);
        using var client = new RestClient();

        var error = await AssertReadThrowsAsync<HttpIOException>(client, server.Url, download);

        Assert.Equal(HttpRequestError.ResponseEnded, error.HttpRequestError);
    }

    private static LoopbackServer BreakingOff(string where) =>
        new(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(
                where switch
                {
                    "length" => "HTTP/1.1 200 OK\r\nContent-Length: 10\r\n\r\nhalf",
                    "chunk" => "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\nA\r\nhalf",
                    _ => "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n4\r\nhalf\r\n",
                }
            );
            connection.Close();
        });

    private static RestClient JsonClient() => new(new RestClientOptions { TypeInfoResolver = NetPayloadContext.Default });

    private static RestClient CannedClient(byte[] answer)
    {
        var options = new RestClientOptions();
        var handler = RestClient.CreateHandler(options);
        handler.ConnectCallback = (_, _) => ValueTask.FromResult<Stream>(new CannedConnection(answer));
        return new RestClient(options, TimeProvider.System, handler);
    }

    private static byte[] Compress(string encoding)
    {
        using var compressed = new MemoryStream();
        using (
            Stream compressor = encoding switch
            {
                "gzip" => new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true),
                "deflate" => new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true),
                _ => new BrotliStream(compressed, CompressionLevel.Optimal, leaveOpen: true),
            }
        )
            compressor.Write(Encoding.UTF8.GetBytes(Text));
        return compressed.ToArray();
    }

    // The head promises all of it, and the connection ends behind the half.
    private static byte[] BrokenOff(string encoding)
    {
        var body = Compress(encoding);
        return LoopbackServer.Response(200, body, $"Content-Encoding: {encoding}")[..^(body.Length / 2)];
    }

    private static byte[] Damaged(string encoding)
    {
        var body = Compress(encoding);
        body.AsSpan(body.Length / 2, 200).Fill(0xFF);
        return LoopbackServer.Response(200, body, $"Content-Encoding: {encoding}");
    }

    private static void AssertBrokenOff(RestResponse response)
    {
        Assert.False(response.IsSuccessful);
        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.ResponseEnded, error.HttpRequestError);
    }

    private static async Task<T> AssertReadThrowsAsync<T>(RestClient client, string url, bool download)
        where T : Exception
    {
        var request = new RestRequest(HttpMethod.Get, url);
        if (download)
        {
            await using var stream = await client.DownloadStreamAsync(request);
            return await Assert.ThrowsAsync<T>(() => stream.CopyToAsync(Stream.Null));
        }

        await using var response = await client.OpenResponseAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Assert.ThrowsAsync<T>(() => response.Content.CopyToAsync(Stream.Null));
    }
}
