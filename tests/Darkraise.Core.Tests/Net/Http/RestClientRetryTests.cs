using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientRetryTests
{
    [Theory]
    [InlineData("GET", "503")]
    [InlineData("GET", "ResponseEnded")]
    [InlineData("GET", "Stall")]
    [InlineData("HEAD", "503")]
    [InlineData("HEAD", "ResponseEnded")]
    [InlineData("HEAD", "Stall")]
    [InlineData("PUT", "503")]
    [InlineData("PUT", "ResponseEnded")]
    [InlineData("PUT", "Stall")]
    [InlineData("DELETE", "503")]
    [InlineData("DELETE", "ResponseEnded")]
    [InlineData("DELETE", "Stall")]
    [InlineData("OPTIONS", "503")]
    [InlineData("OPTIONS", "ResponseEnded")]
    [InlineData("OPTIONS", "Stall")]
    [InlineData("TRACE", "503")]
    [InlineData("TRACE", "ResponseEnded")]
    [InlineData("TRACE", "Stall")]
    public async Task Idempotent_requests_are_replayed(string method, string failure)
    {
        var handler = Script($"{failure},{failure},200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request(method, stalls: failure == "Stall"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Idempotent_requests_are_replayed_by_OpenResponseAsync()
    {
        var handler = Script("503,503,200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        await using var response = await client.OpenResponseAsync(Request("GET"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("POST", "503")]
    [InlineData("POST", "408")]
    [InlineData("POST", "ResponseEnded")]
    [InlineData("POST", "Unknown")]
    [InlineData("POST", "Stall")]
    [InlineData("PATCH", "503")]
    [InlineData("PATCH", "408")]
    [InlineData("PATCH", "ResponseEnded")]
    [InlineData("PATCH", "Unknown")]
    [InlineData("PATCH", "Stall")]
    public async Task Unsafe_requests_are_sent_once_after_a_possible_send(string method, string first)
    {
        var handler = Script($"{first},200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request(method, stalls: first == "Stall"));

        Assert.Equal(1, handler.Calls);
        switch (first)
        {
            case "503":
                Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
                break;
            case "408":
                Assert.Equal(HttpStatusCode.RequestTimeout, response.StatusCode);
                break;
            case "Stall":
                Assert.IsAssignableFrom<OperationCanceledException>(AssertTransportFailure(response));
                break;
            default:
                var error = Assert.IsType<HttpRequestException>(AssertTransportFailure(response));
                Assert.Equal(Enum.Parse<HttpRequestError>(first), error.HttpRequestError);
                break;
        }
    }

    [Fact]
    public async Task Unsafe_requests_are_sent_once_by_OpenResponseAsync()
    {
        var handler = Script("503,200");
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        await using var response = await client.OpenResponseAsync(Request("POST"));

        Assert.Equal(1, handler.Calls);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Theory]
    [InlineData("429,429,200")]
    [InlineData("ConnectionError,ConnectionError,200")]
    [InlineData("NameResolutionError,NameResolutionError,200")]
    public async Task Unsafe_requests_are_replayed_when_nothing_was_sent(string script)
    {
        var handler = Script(script);
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());

        var response = await client.ExecuteAsync(Request("POST"));

        Assert.Equal(3, handler.Calls);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_post_to_a_closed_port_is_tried_until_the_attempts_run_out()
    {
        using var client = new RestClient(new RestClientOptions { Retry = Policy() });
        var counter = new CountingMiddleware();
        client.Middleware.AddRequest(counter);

        var response = await client
            .Post($"http://127.0.0.1:{LoopbackServer.UnusedPort()}/")
            .WithStringBody("0123456789")
            .ExecuteAsync();

        Assert.Equal(4, counter.Requests);
        var error = Assert.IsType<HttpRequestException>(AssertTransportFailure(response));
        Assert.Equal(HttpRequestError.ConnectionError, error.HttpRequestError);
    }

    [Theory]
    [InlineData("POST", true, "503,503,200", 3, HttpStatusCode.OK)]
    [InlineData("GET", false, "503,200", 1, HttpStatusCode.ServiceUnavailable)]
    [InlineData("GET", false, "429,200", 2, HttpStatusCode.OK)]
    public async Task The_mark_overrides_the_method(string method, bool safe, string script, int calls, HttpStatusCode status)
    {
        var handler = Script(script);
        using var client = ScriptedHandler.Client(handler, o => o.Retry = Policy());
        var builder = method == "POST" ? client.Post("resource") : client.Get("resource");

        var response = await builder.WithSafeToRetry(safe).ExecuteAsync();

        Assert.Equal(calls, handler.Calls);
        Assert.Equal(status, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "502,200", 2, HttpStatusCode.OK)]
    [InlineData("GET", "503,200", 1, HttpStatusCode.ServiceUnavailable)]
    [InlineData("POST", "502,200", 1, HttpStatusCode.BadGateway)]
    [InlineData("POST", "429,200", 1, HttpStatusCode.TooManyRequests)]
    public async Task A_custom_predicate_narrows_what_is_replayed(string method, string script, int calls, HttpStatusCode status)
    {
        var handler = Script(script);
        var policy = Policy();
        policy.ShouldRetry = r => r.StatusCode == HttpStatusCode.BadGateway;
        using var client = ScriptedHandler.Client(handler, o => o.Retry = policy);

        var response = await client.ExecuteAsync(Request(method));

        Assert.Equal(calls, handler.Calls);
        Assert.Equal(status, response.StatusCode);
    }

    [Theory]
    [InlineData("close")]
    [InlineData("reset")]
    [InlineData("reset-mid-body")]
    public async Task A_post_the_server_received_is_not_replayed(string row)
    {
        await using var server = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            if (row != "reset-mid-body")
                await connection.ReadBodyAsync(head!);

            if (row == "close")
                connection.Close();
            else
                connection.Reset();
        });
        using var client = new RestClient(new RestClientOptions { Retry = Policy() });
        var body = new string('x', row == "reset-mid-body" ? 16 * 1024 * 1024 : 10);

        var response = await client.Post(server.Url).WithStringBody(body).ExecuteAsync();

        AssertTransportFailure(response);
        Assert.Equal(1, server.Connections);
        Assert.Equal(1, server.RequestHeads);
    }

    private static RetryOptions Policy() => new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(1) };

    private static RestRequest Request(string method, bool stalls = false) =>
        new(HttpMethod.Parse(method), "resource") { Timeout = stalls ? TimeSpan.FromMilliseconds(50) : null };

    private static ScriptedHandler Script(string steps) => new([.. steps.Split(',').Select(Step)]);

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Step(string name) =>
        name switch
        {
            "Stall" => ScriptedHandler.Stall(),
            _ when int.TryParse(name, out var status) => ScriptedHandler.Respond((HttpStatusCode)status),
            _ => ScriptedHandler.Fail(Enum.Parse<HttpRequestError>(name)),
        };

    private static Exception AssertTransportFailure(RestResponse response)
    {
        Assert.Equal((HttpStatusCode)0, response.StatusCode);
        Assert.False(response.IsSuccessful);
        Assert.Null(response.Content);
        Assert.Null(response.RawBytes);
        var error = response.ErrorException;
        Assert.NotNull(error);
        Assert.Equal(error.Message, response.ErrorMessage);
        return error;
    }

    private sealed class CountingMiddleware : IRequestMiddleware
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            Interlocked.Increment(ref _requests);
            return ValueTask.CompletedTask;
        }
    }
}
