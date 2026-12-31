using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Middleware;

namespace Darkraise.Tests.Net.Http;

// Redirects as a server that keeps the rules gives them; RestClientRedirectTests looks at the bytes. Two sites are two origins.
public sealed class RestClientRedirectSiteTests
{
    [Theory]
    [InlineData("POST", 300, "GET", "")]
    [InlineData("POST", 301, "GET", "")]
    [InlineData("POST", 302, "GET", "")]
    [InlineData("POST", 303, "GET", "")]
    [InlineData("POST", 307, "POST", "body")]
    [InlineData("POST", 308, "POST", "body")]
    [InlineData("PUT", 302, "PUT", "body")]
    [InlineData("PUT", 303, "GET", "")]
    [InlineData("DELETE", 307, "DELETE", "body")]
    public async Task A_step_within_a_site_has_the_method_and_the_body_that_the_status_asks_for(
        string method,
        int status,
        string nextMethod,
        string nextBody
    )
    {
        await using var site = Redirecting(status, "/landing");
        using var client = new RestClient();

        foreach (var isChunked in new[] { false, true })
        {
            var request = new RestRequest(HttpMethod.Parse(method), $"{site.Url}start")
            {
                BodyBytes = "body"u8.ToArray(),
                BodyContentType = "text/plain",
            };
            if (isChunked)
                request.Headers["Transfer-Encoding"] = "chunked";

            var response = await client.ExecuteAsync(request);

            Assert.Equal("landed", response.Content);
            var steps = site.Requests.TakeLast(2).ToArray();
            Assert.Equal($"{method} /start body", $"{steps[0].Method} {steps[0].Target} {steps[0].Text}");
            Assert.Equal($"{nextMethod} /landing {nextBody}", $"{steps[1].Method} {steps[1].Target} {steps[1].Text}");
            Assert.Equal(isChunked ? "chunked" : null, steps[0].Headers["Transfer-Encoding"]);
            Assert.Equal(isChunked && nextBody.Length > 0 ? "chunked" : null, steps[1].Headers["Transfer-Encoding"]);
        }

        Assert.Equal(4, site.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cookie_that_a_login_sets_goes_to_the_page_it_leads_to(bool useCookies)
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/login"
                ? call.AnswerAsync(302, "", "Location: /home", "Set-Cookie: sid=42; Path=/; HttpOnly")
                : call.AnswerAsync(200, call.Request.Headers["Cookie"] ?? "nobody")
        );
        using var client = new RestClient(new RestClientOptions { UseCookies = useCookies });

        var response = await client.Post($"{site.Url}login").WithFormBody(form => form["user"] = "a").ExecuteAsync();

        Assert.Equal(useCookies ? "sid=42" : "nobody", response.Content);
        Assert.Equal(["user=a", ""], site.Requests.Select(request => request.Text));
    }

    [Theory]
    [InlineData(302, "/again", true, 4)]
    [InlineData(302, "/again", false, 1)]
    [InlineData(201, "/again", true, 1)]
    [InlineData(302, "//127.0.0.1:99999/x", true, 1)]
    [InlineData(302, "ftp://127.0.0.1/x", true, 1)]
    [InlineData(302, null, true, 1)]
    public async Task What_is_not_followed_is_the_answer(int status, string? location, bool followRedirects, int requests)
    {
        await using var site = new HttpSite(call =>
            call.AnswerAsync(status, "moved", location is null ? [] : [$"Location: {location}"])
        );
        using var client = new RestClient(new RestClientOptions { FollowRedirects = followRedirects, MaxRedirects = 3 });

        var response = await client.Get($"{site.Url}again").ExecuteAsync();

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Equal("moved", response.Content);
        Assert.Null(response.ErrorException);
        Assert.Equal($"{site.Url}again", response.ResponseUri?.AbsoluteUri);
        Assert.Equal(requests, site.Requests.Count);
    }

    [Theory]
    [InlineData("/landing", "/landing", "#top")]
    [InlineData("landing", "/dir/landing", "#top")]
    [InlineData("../landing?a=1", "/landing?a=1", "#top")]
    [InlineData("?a=1", "/dir/start?a=1", "#top")]
    [InlineData("/landing#own", "/landing", "#own")]
    public async Task A_relative_location_and_the_fragment(string location, string target, string fragment)
    {
        await using var site = new HttpSite(call =>
            call.Request.Target == "/dir/start"
                ? call.AnswerAsync(302, "", $"Location: {location}")
                : call.AnswerAsync(200, "landed")
        );
        using var client = new RestClient();

        var response = await client.Get($"{site.Url}dir/start#top").ExecuteAsync();

        Assert.Equal("landed", response.Content);
        Assert.Equal(["/dir/start", target], site.Requests.Select(request => request.Target));
        Assert.Equal($"{site.Url.TrimEnd('/')}{target}{fragment}", response.ResponseUri?.AbsoluteUri);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_stream_and_a_download_are_redirected_as_a_call_is(bool isDownload)
    {
        await using var other = new HttpSite(call => call.AnswerAsync(200, "landed"));
        await using var site = Redirecting(302, $"{other.Url}landing");
        using var client = new RestClient(
            new RestClientOptions { BaseUrl = new Uri(site.Url), Authenticator = new ApiKeyAuthenticator("X-Key", "S3CRET") }
        );
        var request = new RestRequest(HttpMethod.Get, "start");

        string text;
        if (isDownload)
        {
            using var reader = new StreamReader(await client.DownloadStreamAsync(request));
            text = await reader.ReadToEndAsync();
        }
        else
        {
            using var response = await client.OpenResponseAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var reader = new StreamReader(response.Content);
            text = await reader.ReadToEndAsync();
        }

        Assert.Equal("landed", text);
        Assert.Equal("S3CRET", Assert.Single(site.Requests).Headers["X-Key"]);
        var step = Assert.Single(other.Requests);
        Assert.Equal("/landing", step.Target);
        Assert.Null(step.Headers["X-Key"]);
    }

    [Fact]
    public async Task Each_step_is_a_span_of_its_own_in_the_callers_trace()
    {
        await using var site = Redirecting(302, "/landing");
        using var client = new RestClient();
        using var activity = new Activity("caller").SetIdFormat(ActivityIdFormat.W3C).Start();

        var response = await client.Get($"{site.Url}start").ExecuteAsync();

        Assert.Equal("landed", response.Content);
        var parents = site.Requests.Select(request => ActivityContext.Parse(request.Headers["traceparent"]!, null)).ToArray();
        Assert.Equal(2, parents.Length);
        Assert.All(parents, parent => Assert.Equal(activity.TraceId, parent.TraceId));
        Assert.NotEqual(parents[0].SpanId, parents[1].SpanId);
    }

    [Fact]
    public async Task A_proxy_gets_the_whole_url_of_each_step_and_its_credentials_once()
    {
        await using var other = new HttpSite(call => call.AnswerAsync(200, "landed"));
        await using var site = Redirecting(302, $"{other.Url}landing");
        var heads = new ConcurrentQueue<string>();
        await using var proxy = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            heads.Enqueue(head!);
            await connection.ForwardAsync(head!);
        });
        using var client = new RestClient(new RestClientOptions { Proxy = new WebProxy(proxy.Url) });

        var response = await client.Get($"{site.Url}start").AddHeader("Proxy-Authorization", "Basic S3CRET").ExecuteAsync();

        Assert.Equal("landed", response.Content);
        Assert.Equal(
            [$"GET {site.Url}start HTTP/1.1", $"GET {other.Url}landing HTTP/1.1"],
            heads.Select(head => head.Split("\r\n")[0])
        );
        Assert.Equal(
            [true, false],
            heads.Select(head => head.Contains("Proxy-Authorization", StringComparison.OrdinalIgnoreCase))
        );
    }

    [Fact]
    public async Task A_header_that_the_authenticator_changed_stays_with_its_origin()
    {
        await using var other = new HttpSite(call => call.AnswerAsync(200, "landed"));
        await using var site = Redirecting(302, $"{other.Url}landing");
        using var client = new RestClient(
            new RestClientOptions { BaseUrl = new Uri(site.Url), Authenticator = new SigningAuthenticator() }
        );

        await client.Get("start").AddHeader("X-Signature", "draft").AddHeader("X-Request", "travels").ExecuteAsync();

        Assert.Equal("draft+S3CRET", Assert.Single(site.Requests).Headers["X-Signature"]);
        var step = Assert.Single(other.Requests);
        Assert.Null(step.Headers["X-Signature"]);
        Assert.Equal("travels", step.Headers["X-Request"]);
    }

    // What the documentation of the three says: only an authenticator's key is known as one.
    [Fact]
    public async Task A_key_that_no_authenticator_gave_follows_a_redirect()
    {
        await using var other = new HttpSite(call => call.AnswerAsync(200, "landed"));
        await using var site = Redirecting(302, $"{other.Url}landing");
        var options = new RestClientOptions { BaseUrl = new Uri(site.Url) };
        options.DefaultHeaders["X-Default-Key"] = "default";
        using var client = new RestClient(options);
        client.Middleware.AddRequest(new KeyMiddleware());

        await client.Get("start").AddHeader("X-Request-Key", "request").ExecuteAsync();

        var step = Assert.Single(other.Requests);
        Assert.Equal("default", step.Headers["X-Default-Key"]);
        Assert.Equal("request", step.Headers["X-Request-Key"]);
        Assert.Equal("middleware", step.Headers["X-Middleware-Key"]);
    }

    private static HttpSite Redirecting(int status, string location) =>
        new(call =>
            call.Request.Target == "/start"
                ? call.AnswerAsync(status, "", $"Location: {location}")
                : call.AnswerAsync(200, "landed")
        );

    private sealed class SigningAuthenticator : IAuthenticator
    {
        public ValueTask AuthenticateAsync(HttpRequestMessage request)
        {
            var draft = request.Headers.GetValues("X-Signature").Single();
            request.Headers.Remove("X-Signature");
            request.Headers.TryAddWithoutValidation("X-Signature", $"{draft}+S3CRET");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class KeyMiddleware : IRequestMiddleware
    {
        public ValueTask ProcessAsync(HttpRequestMessage request)
        {
            request.Headers.TryAddWithoutValidation("X-Middleware-Key", "middleware");
            return ValueTask.CompletedTask;
        }
    }
}
