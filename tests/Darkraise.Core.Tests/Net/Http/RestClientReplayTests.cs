using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Internal;
using Darkraise.Net.Http.Middleware;
using Darkraise.Net.Http.Retry;

namespace Darkraise.Tests.Net.Http;

// What is sent again once a server has answered, against servers that keep the rules; RestClientRetryTests has the calls that no
// redirect is part of.
public sealed class RestClientReplayTests
{
    // A hang bound only: the waits that are measured run on a clock that the test moves.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OneMillisecond = TimeSpan.FromMilliseconds(1.0);

    [Theory]
    [InlineData(300)]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    public async Task A_post_that_a_server_took_is_not_sent_again_when_its_page_says_429(int status)
    {
        await using var pages = new HttpSite(call => call.AnswerAsync(429, "later"));
        await using var orders = new HttpSite(call => call.AnswerAsync(status, "", $"Location: {pages.Url}receipt"));
        using var client = Client();

        var response = await client.Post($"{orders.Url}order").WithStringBody("one").ExecuteAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("POST one", Assert.Single(Sent(orders)));
        Assert.Equal("GET ", Assert.Single(Sent(pages)));
    }

    [Theory]
    [InlineData(302)]
    [InlineData(303)]
    public async Task A_post_that_a_server_took_is_not_sent_again_when_its_page_cannot_be_reached(int status)
    {
        var closed = LoopbackServer.UnusedPort();
        await using var orders = new HttpSite(call =>
            call.AnswerAsync(status, "", $"Location: http://127.0.0.1:{closed}/receipt")
        );
        using var client = Client();

        var response = await client.Post($"{orders.Url}order").WithStringBody("one").ExecuteAsync();

        var error = Assert.IsType<HttpRequestException>(response.ErrorException);
        Assert.Equal(HttpRequestError.ConnectionError, error.HttpRequestError);
        Assert.Equal("POST one", Assert.Single(Sent(orders)));

        // A stream goes through the same policy.
        var streamed = Post($"{orders.Url}order");
        var thrown = await Assert.ThrowsAsync<HttpRequestException>(() => client.OpenResponseAsync(streamed));
        Assert.Equal(HttpRequestError.ConnectionError, thrown.HttpRequestError);
        Assert.Equal(2, orders.Requests.Count);
    }

    [Theory]
    [InlineData("GET", 300)]
    [InlineData("GET", 301)]
    [InlineData("GET", 302)]
    [InlineData("GET", 303)]
    [InlineData("PATCH", 300)]
    [InlineData("PATCH", 301)]
    [InlineData("PATCH", 302)]
    [InlineData("PATCH", 303)]
    public async Task A_request_that_is_not_safe_to_repeat_and_keeps_its_method_is_not_sent_again_either(
        string method,
        int status
    )
    {
        var closed = LoopbackServer.UnusedPort();
        await using var pages = new HttpSite(call => call.AnswerAsync(429, "later"));
        await using var orders = new HttpSite(call =>
            call.AnswerAsync(
                status,
                "",
                call.Request.Target == "/busy" ? $"Location: {pages.Url}receipt" : $"Location: http://127.0.0.1:{closed}/receipt"
            )
        );
        using var client = Client();

        var busy = await client.ExecuteAsync(Unsafe("busy"));
        var down = await client.ExecuteAsync(Unsafe("down"));

        Assert.Equal(HttpStatusCode.TooManyRequests, busy.StatusCode);
        Assert.Equal(HttpRequestError.ConnectionError, Assert.IsType<HttpRequestException>(down.ErrorException).HttpRequestError);
        Assert.Equal(["/busy", "/down"], orders.Requests.Select(request => request.Target));
        Assert.Single(pages.Requests);

        RestRequest Unsafe(string page) => new(HttpMethod.Parse(method), orders.Url + page) { SafeToRetry = false };
    }

    [Theory]
    [InlineData(303, 302)]
    [InlineData(303, 307)]
    [InlineData(307, 303)]
    public async Task What_one_step_says_holds_for_the_steps_behind_it(int first, int second)
    {
        await using var site = new HttpSite(call =>
            call.Request.Target switch
            {
                "/order" => call.AnswerAsync(first, "", "Location: /next"),
                "/next" => call.AnswerAsync(second, "", "Location: /receipt"),
                _ => call.AnswerAsync(429),
            }
        );
        using var client = Client();

        var response = await client.Post($"{site.Url}order").WithStringBody("one").ExecuteAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(["/order", "/next", "/receipt"], site.Requests.Select(request => request.Target));
    }

    [Theory]
    [InlineData("GET", null)]
    [InlineData("PUT", null)]
    [InlineData("POST", true)]
    public async Task What_is_safe_to_repeat_is_sent_again_after_a_redirect(string method, bool? safe)
    {
        var landings = 0;
        await using var site = new HttpSite(call =>
            call.Request.Target == "/start" ? call.AnswerAsync(303, "", "Location: /landing")
            : Interlocked.Increment(ref landings) == 1 ? call.AnswerAsync(429)
            : call.AnswerAsync(200, "landed")
        );
        using var client = Client();

        var response = await client.ExecuteAsync(
            new RestRequest(HttpMethod.Parse(method), $"{site.Url}start") { SafeToRetry = safe }
        );

        Assert.Equal("landed", response.Content);
        Assert.Equal(["/start", "/landing", "/start", "/landing"], site.Requests.Select(request => request.Target));
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_post_that_was_only_sent_on_is_sent_again_after_a_429(int status)
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/order" ? call.AnswerAsync(status, "", "Location: /desk")
            : call.Request.Headers["X-Attempt"] == "1" ? call.AnswerAsync(429)
            : call.AnswerAsync(200, "taken")
        );
        using var client = Client();
        client.Middleware.AddRequest(new AttemptMiddleware());

        var response = await client.Post($"{site.Url}order").WithStringBody("one").ExecuteAsync();

        Assert.Equal("taken", response.Content);
        Assert.Equal(["POST one", "POST one", "POST one", "POST one"], Sent(site));
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_post_that_was_only_sent_on_is_sent_again_after_a_failed_connection(int status)
    {
        var closed = LoopbackServer.UnusedPort();
        await using var site = new HttpSite(call =>
            call.Request.Target == "/desk" ? call.AnswerAsync(200, "taken")
            : call.Request.Headers["X-Attempt"] == "1" ? call.AnswerAsync(status, "", $"Location: http://127.0.0.1:{closed}/desk")
            : call.AnswerAsync(status, "", "Location: /desk")
        );
        using var client = Client();
        client.Middleware.AddRequest(new AttemptMiddleware());

        var response = await client.Post($"{site.Url}order").WithStringBody("one").ExecuteAsync();

        Assert.Equal("taken", response.Content);
        Assert.Equal(["/order", "/order", "/desk"], site.Requests.Select(request => request.Target));
    }

    [Theory]
    [InlineData(200, HttpRequestError.ConnectionError)]
    [InlineData(200, HttpRequestError.NameResolutionError)]
    [InlineData(503, HttpRequestError.ConnectionError)]
    public async Task A_post_whose_answer_a_middleware_fails_on_is_not_sent_again(int status, HttpRequestError error)
    {
        var handler = new ScriptedHandler(
            ScriptedHandler.Respond((HttpStatusCode)status),
            ScriptedHandler.Respond(HttpStatusCode.OK)
        );
        using var client = ScriptedHandler.Client(handler, options => options.Retry = Policy());
        var middleware = new FailingMiddleware(error);
        client.Middleware.AddResponse(middleware);

        var response = await client.ExecuteAsync(Post("order"));

        Assert.Same(middleware.Thrown, response.ErrorException);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task A_post_whose_429_a_middleware_fails_on_is_sent_again()
    {
        var handler = new ScriptedHandler(
            ScriptedHandler.Respond(HttpStatusCode.TooManyRequests),
            ScriptedHandler.Respond(HttpStatusCode.OK)
        );
        using var client = ScriptedHandler.Client(handler, options => options.Retry = Policy());
        client.Middleware.AddResponse(new FailingMiddleware(HttpRequestError.ConnectionError));

        var response = await client.ExecuteAsync(Post("order"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task A_post_whose_429_stands_behind_a_redirect_and_a_middleware_fails_on_is_not_sent_again()
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(
            sent.Answer(HttpStatusCode.SeeOther, "/receipt"),
            sent.Answer(HttpStatusCode.TooManyRequests)
        );
        using var client = new RestClient(
            new RestClientOptions { Retry = Policy() },
            TimeProvider.System,
            new RedirectHandler(handler, 10)
        );
        var middleware = new FailingMiddleware(HttpRequestError.ConnectionError);
        client.Middleware.AddResponse(middleware);

        var response = await client.ExecuteAsync(Post("http://stub.test/order"));

        Assert.Same(middleware.Thrown, response.ErrorException);
        Assert.Equal(["POST", "GET"], sent.All.Select(request => request.Method));
    }

    [Theory]
    [InlineData(503, "20")]
    [InlineData(429, "20")]
    [InlineData(503, "Fri, 16 Oct 2026 00:00:20 GMT")]
    [InlineData(429, "Fri, 16 Oct 2026 00:00:20 GMT")]
    public async Task A_server_that_is_busy_is_asked_again_when_it_said(int status, string retryAfter)
    {
        await using var site = new HttpSite(call =>
            call.Request.Headers["X-Attempt"] == "1"
                ? call.AnswerAsync(status, "", $"Retry-After: {retryAfter}")
                : call.AnswerAsync(200, "done")
        );
        // The clock begins on 16 October 2026 at midnight. Without a timeout, the wait is the only timer on it.
        var clock = new ManualClock();
        using var client = new RestClient(new RestClientOptions { Retry = Policy(), Timeout = Timeout.InfiniteTimeSpan }, clock);
        client.Middleware.AddRequest(new AttemptMiddleware());

        var call = client.Get(site.Url).ExecuteAsync();
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(20) - OneMillisecond);
        // Still armed, so the wait has not ended.
        Assert.Equal(1, clock.Armed);
        Assert.Single(site.Requests);
        clock.Advance(OneMillisecond);

        Assert.Equal("done", (await call.WaitAsync(Bound)).Content);
        Assert.Equal(2, site.Requests.Count);
    }

    [Fact]
    public async Task A_server_that_is_busy_and_says_nothing_is_asked_again_after_the_back_off()
    {
        await using var site = new HttpSite(call =>
            call.Request.Headers["X-Attempt"] == "1" ? call.AnswerAsync(503) : call.AnswerAsync(200, "done")
        );
        var clock = new ManualClock();
        using var client = new RestClient(
            new RestClientOptions
            {
                Retry = new RetryOptions { BaseDelay = TimeSpan.FromSeconds(10) },
                Timeout = Timeout.InfiniteTimeSpan,
            },
            clock
        );
        client.Middleware.AddRequest(new AttemptMiddleware());

        var call = client.Get(site.Url).ExecuteAsync();
        // The jitter takes half to one and a half of the ten seconds.
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromSeconds(5) - OneMillisecond);
        Assert.Equal(1, clock.Armed);
        clock.Advance(TimeSpan.FromSeconds(10) + OneMillisecond);

        Assert.Equal("done", (await call.WaitAsync(Bound)).Content);
        Assert.Equal(2, site.Requests.Count);
    }

    private static RetryOptions Policy() => new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(1) };

    private static RestClient Client() => new(new RestClientOptions { Retry = Policy() });

    private static RestRequest Post(string resource) => new(HttpMethod.Post, resource) { BodyBytes = "one"u8.ToArray() };

    private static IEnumerable<string> Sent(HttpSite site) => site.Requests.Select(request => $"{request.Method} {request.Text}");

    /// <summary>Numbers the attempts of a call, so that a server can tell them apart.</summary>
    private sealed class AttemptMiddleware : IRequestMiddleware
    {
        private int _attempts;

        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            request.Headers.Add("X-Attempt", $"{Interlocked.Increment(ref _attempts)}");
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Fails on the first answer, as one that calls a server of its own does when that is down.</summary>
    private sealed class FailingMiddleware(HttpRequestError error) : IResponseMiddleware
    {
        private int _calls;

        public HttpRequestException Thrown { get; } = new(error, "a connection of the middleware's own");

        public ValueTask ProcessAsync(HttpResponseMessage response) =>
            Interlocked.Increment(ref _calls) == 1 ? throw Thrown : ValueTask.CompletedTask;
    }
}
