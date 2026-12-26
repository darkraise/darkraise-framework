using System.Net;
using System.Text;
using System.Text.Json;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientContentTests
{
    [Theory]
    [InlineData("GET", 204)]
    [InlineData("GET", 205)]
    [InlineData("HEAD", 200)]
    public async Task A_successful_response_without_a_body_stays_successful(string method, int status)
    {
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(ScriptedHandler.Respond((HttpStatusCode)status)),
            o => o.TypeInfoResolver = NetPayloadContext.Default
        );

        var response = await client.ExecuteAsync<NetPayload>(new RestRequest(HttpMethod.Parse(method), "x"));

        Assert.True(response.IsSuccessful);
        Assert.Null(response.ErrorException);
        Assert.Null(response.Data);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
    }

    [Fact]
    public async Task A_value_type_has_its_default_without_a_body()
    {
        using var client = ScriptedHandler.Client(new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.NoContent)));

        var response = await client.Get("x").ExecuteAsync<int>();

        Assert.True(response.IsSuccessful);
        Assert.Equal(0, response.Data);
    }

    [Theory]
    [InlineData("{\"value\":")]
    [InlineData("<html>not JSON</html>")]
    public async Task Malformed_JSON_keeps_the_status_the_text_and_the_bytes(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.Accepted, Body(bytes, "application/json"))),
            o => o.TypeInfoResolver = NetPayloadContext.Default
        );

        var response = await client.Get("x").ExecuteAsync<NetPayload>();

        Assert.False(response.IsSuccessful);
        Assert.IsAssignableFrom<JsonException>(response.ErrorException);
        Assert.Null(response.Data);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(text, response.Content);
        Assert.Equal(bytes, response.RawBytes);
        Assert.Equal("application/json", response.ContentType);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    public async Task A_body_that_does_not_decompress_is_a_failed_response(string encoding)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            await connection.ReadRequestHeadAsync();
            await connection.SendAsync(NotCompressed(encoding));
            connection.Close();
        });
        using var client = new RestClient();

        AssertDoesNotDecompress(await client.Get(server.Url).ExecuteAsync());
    }

    // Not over the loopback: a filter of the system that reads HTTP there may take away a body that says "br" and is none.
    [Fact]
    public async Task A_body_that_is_no_brotli_is_a_failed_response()
    {
        using var connection = new CannedConnection(Encoding.ASCII.GetBytes(NotCompressed("br")));
        var options = new RestClientOptions();
        var handler = RestClient.CreateHandler(options);
        handler.ConnectCallback = (_, _) => ValueTask.FromResult<Stream>(connection);
        using var client = new RestClient(options, TimeProvider.System, handler);

        AssertDoesNotDecompress(await client.Get("http://stub.test/").ExecuteAsync());
    }

    private static string NotCompressed(string encoding) =>
        LoopbackServer.Response(200, "this is not compressed at all", $"Content-Encoding: {encoding}");

    private static void AssertDoesNotDecompress(RestResponse response)
    {
        Assert.False(response.IsSuccessful);
        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.Null(response.Content);
        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.InvalidResponse, error.HttpRequestError);
        Assert.NotNull(error.InnerException);
    }

    [Fact]
    public async Task An_exception_of_a_middleware_goes_through_untouched()
    {
        using var client = ScriptedHandler.Client(new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.OK)));
        var thrown = new InvalidDataException("from the middleware");
        client.Middleware.AddResponse(new ThrowingMiddleware(thrown));

        Assert.Same(thrown, await Record.ExceptionAsync(() => client.Get("x").ExecuteAsync()));
    }

    [Theory]
    [InlineData("text/plain; charset=iso-8859-1", "E9", "\u00E9")]
    [InlineData("text/plain; charset=\"iso-8859-1\"", "E9", "\u00E9")]
    [InlineData("text/plain; charset=\"utf-8\"", "C3A9", "\u00E9")]
    [InlineData("text/plain; charset=\"\"", "C3A9", "\u00E9")]
    [InlineData("text/plain; charset=utf-7", "C3A9", "\u00E9")]
    [InlineData("text/plain; charset=x-nobody-knows", "C3A9", "\u00E9")]
    [InlineData("text/plain", "C3A9", "\u00E9")]
    [InlineData("text/plain; charset=utf-8", "EFBBBFC3A9", "\u00E9")]
    [InlineData("text/plain", "EFBBBFC3A9", "\u00E9")]
    [InlineData("text/plain; charset=utf-16", "FFFEE900", "\u00E9")]
    [InlineData("text/plain; charset=utf-16", "E900", "\u00E9")]
    [InlineData("text/plain; charset=utf-16BE", "FEFF00E9", "\u00E9")]
    [InlineData("text/plain; charset=utf-8", "EFBBBF", "")]
    [InlineData("text/plain; charset=utf-8", "EFBB", "\uFFFD")]
    [InlineData("text/plain; charset=utf-8", "61EFBBBF", "a\uFEFF")]
    public async Task The_text_follows_the_charset_and_leaves_out_a_byte_order_mark(string type, string hex, string text)
    {
        var bytes = Convert.FromHexString(hex);
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.OK, Body(bytes, type)))
        );

        var response = await client.Get("x").ExecuteAsync();

        Assert.Equal(text, response.Content);
        Assert.Equal(bytes, response.RawBytes);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("utf-16BE")]
    public async Task A_byte_order_mark_does_not_spoil_JSON(string charset)
    {
        var encoding = Encoding.GetEncoding(charset);
        byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes("{\"value\":4}")];
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(ScriptedHandler.Respond(HttpStatusCode.OK, Body(bytes, $"application/json; charset={charset}"))),
            o => o.TypeInfoResolver = NetPayloadContext.Default
        );

        var response = await client.Get("x").ExecuteAsync<NetPayload>();

        Assert.Null(response.ErrorException);
        Assert.Equal(4, response.Data?.Value);
    }

    [Fact]
    public async Task The_headers_of_a_response_compare_their_names_without_case()
    {
        using var client = ScriptedHandler.Client(
            new ScriptedHandler(
                (_, _) =>
                {
                    var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = Body([], "text/plain") };
                    answer.Headers.TryAddWithoutValidation("X-One", ["1", "2"]);
                    answer.Content.Headers.TryAddWithoutValidation("x-one", "3");
                    return Task.FromResult(answer);
                }
            )
        );

        var response = await client.Get("x").ExecuteAsync();

        Assert.Equal(["1", "2", "3"], response.Headers["X-ONE"]);
        Assert.Equal(["text/plain"], response.Headers["content-type"]);
    }

    [Fact]
    public void The_default_headers_of_a_response_compare_their_names_without_case()
    {
        var response = new RestResponse();
        response.Headers["X-One"] = ["1"];

        Assert.True(response.Headers.ContainsKey("x-one"));
    }

    [Theory]
    [InlineData(404, "Response status code does not indicate success: 404 (NotFound).")]
    [InlineData(503, "Response status code does not indicate success: 503 (ServiceUnavailable).")]
    public async Task A_refused_download_says_which_status_it_had(int status, string message)
    {
        using var client = ScriptedHandler.Client(new ScriptedHandler(ScriptedHandler.Respond((HttpStatusCode)status)));
        var request = client.Get("x").Build();

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.DownloadStreamAsync(request));

        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Equal(message, error.Message);
    }

    private static ByteArrayContent Body(byte[] bytes, string type)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.TryAddWithoutValidation("Content-Type", type);
        return content;
    }

    private sealed class ThrowingMiddleware(Exception thrown) : IResponseMiddleware
    {
        public ValueTask ProcessAsync(HttpResponseMessage response) => throw thrown;
    }
}
