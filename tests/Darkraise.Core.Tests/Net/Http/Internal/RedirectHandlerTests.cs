using System.Net;
using Darkraise.Net.Http.Internal;

namespace Darkraise.Tests.Net.Http.Internal;

// RFC 9110, sections 10.2.2, 11.6.2 and 15.4.
public sealed class RedirectHandlerTests
{
    private const string Start = "http://one.test/a";

    // A hang bound only: nothing here takes time.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("POST", 300, "GET", null)]
    [InlineData("POST", 301, "GET", null)]
    [InlineData("POST", 302, "GET", null)]
    [InlineData("POST", 303, "GET", null)]
    [InlineData("POST", 307, "POST", "body")]
    [InlineData("POST", 308, "POST", "body")]
    [InlineData("PUT", 300, "PUT", "body")]
    [InlineData("PUT", 301, "PUT", "body")]
    [InlineData("PUT", 302, "PUT", "body")]
    [InlineData("PUT", 303, "GET", null)]
    [InlineData("PUT", 307, "PUT", "body")]
    [InlineData("PATCH", 302, "PATCH", "body")]
    [InlineData("PATCH", 303, "GET", null)]
    [InlineData("DELETE", 301, "DELETE", "body")]
    [InlineData("DELETE", 303, "GET", null)]
    [InlineData("GET", 301, "GET", "body")]
    [InlineData("GET", 303, "GET", "body")]
    [InlineData("HEAD", 302, "HEAD", "body")]
    [InlineData("HEAD", 303, "HEAD", "body")]
    public async Task A_step_has_the_method_and_the_body_that_the_status_asks_for(
        string method,
        int status,
        string nextMethod,
        string? nextBody
    )
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer((HttpStatusCode)status, "/b"), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = Request(method, Start);
        request.Content = new ByteArrayContent("body"u8.ToArray());

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, sent.All.Count);
        Assert.Equal(method, sent.All[0].Method);
        Assert.Equal("body", sent.All[0].Body);
        Assert.Equal(nextMethod, sent.All[1].Method);
        Assert.Equal("http://one.test/b", sent.All[1].Url);
        Assert.Equal(nextBody, sent.All[1].Body);
    }

    [Fact]
    public async Task The_mark_of_a_chunked_body_goes_with_the_body()
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.Found, "/b"), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = Request("POST", Start);
        request.Content = new ByteArrayContent("body"u8.ToArray());
        request.Headers.TransferEncodingChunked = true;

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.True(sent.All[0].Headers.ContainsKey("Transfer-Encoding"));
        Assert.False(sent.All[1].Headers.ContainsKey("Transfer-Encoding"));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(304)]
    [InlineData(305)]
    [InlineData(306)]
    [InlineData(309)]
    [InlineData(404)]
    public async Task Another_status_is_the_answer_whatever_location_it_has(int status)
    {
        var sent = new SentRequests();
        using var invoker = Invoker(new ScriptedHandler(sent.Answer((HttpStatusCode)status, "/b")));
        using var request = Request("GET", Start);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        Assert.Single(sent.All);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("//h.test:99999/x")]
    [InlineData("http://")]
    [InlineData("ftp://one.test/x")]
    [InlineData("file:///c:/x")]
    [InlineData("mailto:a@one.test")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://\u2488com/")]
    [InlineData("//a\u200Db.test/")]
    [InlineData("https://\u0378.test/x")]
    public async Task A_redirect_that_leads_nowhere_is_the_answer(string? location)
    {
        var sent = new SentRequests();
        using var invoker = Invoker(new ScriptedHandler(sent.Answer(HttpStatusCode.Found, location)));
        using var request = Request("GET", Start);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(Start, response.RequestMessage?.RequestUri?.AbsoluteUri);
        Assert.Single(sent.All);
    }

    [Theory]
    [InlineData("https://one.test/a", "http://one.test/b", 1)]
    [InlineData("https://one.test/a", "https://two.test/b", 2)]
    [InlineData("http://one.test/a", "https://one.test/b", 2)]
    public async Task No_step_leads_from_https_to_http(string from, string to, int sends)
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.Found, to), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = Request("GET", from);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(sends, sent.All.Count);
        Assert.Equal(sends == 1 ? HttpStatusCode.Found : HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("b", "http://one.test/dir/b#part")]
    [InlineData("?x=2", "http://one.test/dir/a?x=2#part")]
    [InlineData("../c", "http://one.test/c#part")]
    [InlineData("/d#own", "http://one.test/d#own")]
    [InlineData("//two.test/e", "http://two.test/e#part")]
    [InlineData("http://two.test/f#own", "http://two.test/f#own")]
    public async Task A_location_is_resolved_and_inherits_the_fragment(string location, string next)
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.Found, location), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = Request("GET", "http://one.test/dir/a?q=1#part");

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(next, sent.All[1].Url);
        Assert.Equal(next, response.RequestMessage?.RequestUri?.AbsoluteUri);
    }

    [Fact]
    public async Task After_the_last_step_the_redirect_is_the_answer()
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(
            sent.Answer(HttpStatusCode.Found, "/1"),
            sent.Answer(HttpStatusCode.Found, "/2"),
            sent.Answer(HttpStatusCode.Found, "/3")
        );
        using var invoker = Invoker(handler, maxRedirects: 2);
        using var request = Request("GET", Start);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(["http://one.test/a", "http://one.test/1", "http://one.test/2"], sent.All.Select(step => step.Url));
        Assert.Equal("http://one.test/2", response.RequestMessage?.RequestUri?.AbsoluteUri);
    }

    [Fact]
    public async Task The_response_of_a_step_is_disposed_before_the_next_send()
    {
        var sent = new SentRequests();
        var body = new DisposeProbe();
        var disposedInTime = false;
        var handler = new ScriptedHandler(
            sent.Answer(HttpStatusCode.Found, "/b", body),
            (_, _) =>
            {
                disposedInTime = body.IsDisposed;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        );
        using var invoker = Invoker(handler);
        using var request = Request("GET", Start);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.True(disposedInTime);
    }

    [Fact]
    public async Task A_step_can_be_cancelled()
    {
        var sent = new SentRequests();
        var body = new DisposeProbe();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.Found, "/b", body), ScriptedHandler.Stall());
        using var invoker = Invoker(handler);
        using var request = Request("GET", Start);
        using var stop = new CancellationTokenSource();

        var send = invoker.SendAsync(request, stop.Token);
        Assert.Equal(2, handler.Calls);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send.WaitAsync(Bound));
        Assert.True(body.IsDisposed);
    }

    [Fact]
    public async Task Within_one_origin_only_the_authorization_goes()
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(
            sent.Answer(HttpStatusCode.TemporaryRedirect, "http://ONE.test:80/b"),
            sent.Answer(HttpStatusCode.OK)
        );
        using var invoker = Invoker(handler);
        using var request = RequestWithCredentials();

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal("Bearer t", sent.All[0].Headers["Authorization"]);
        Assert.False(sent.All[1].Headers.ContainsKey("Authorization"));
        Assert.Equal("id=1", sent.All[1].Headers["Cookie"]);
        Assert.Equal("virtual.test", sent.All[1].Headers["Host"]);
        Assert.Equal("k", sent.All[1].Headers["X-Key"]);
        Assert.Equal("s", sent.All[1].Headers["X-Body-Signature"]);
        Assert.Equal("t", sent.All[1].Headers["X-Trace"]);
    }

    [Theory]
    [InlineData("http://two.test/b", "http://one.test/home")]
    [InlineData("http://one.test:81/b", "http://one.test/home")]
    [InlineData("https://one.test:8443/b", "https://two.test/home")]
    public async Task At_another_origin_the_credentials_go_and_do_not_come_back(string other, string last)
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(
            sent.Answer(HttpStatusCode.TemporaryRedirect, other),
            sent.Answer(HttpStatusCode.TemporaryRedirect, other + "/again"),
            sent.Answer(HttpStatusCode.TemporaryRedirect, last),
            sent.Answer(HttpStatusCode.OK)
        );
        using var invoker = Invoker(handler);
        using var request = RequestWithCredentials();

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(4, sent.All.Count);
        foreach (var step in sent.All.Skip(1))
        {
            Assert.False(step.Headers.ContainsKey("Authorization"));
            Assert.False(step.Headers.ContainsKey("Cookie"));
            Assert.False(step.Headers.ContainsKey("Host"));
            Assert.False(step.Headers.ContainsKey("X-Key"));
            Assert.False(step.Headers.ContainsKey("X-Body-Signature"));
            Assert.Equal("t", step.Headers["X-Trace"]);
            Assert.Equal("text/plain", step.Headers["Content-Type"]);
            Assert.Equal("body", step.Body);
        }
    }

    [Theory]
    [InlineData("http://one.test/b")]
    [InlineData("https://one.test/b")]
    [InlineData("http://two.test/b")]
    public async Task The_credentials_for_a_proxy_go_at_every_step(string target)
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.TemporaryRedirect, target), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = Request("GET", Start);
        request.Headers.TryAddWithoutValidation("Proxy-Authorization", "Basic S3CRET");

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal([true, false], sent.All.Select(step => step.Headers.ContainsKey("Proxy-Authorization")));
    }

    // A server that upgrades every call would otherwise take the key off each of them.
    [Theory]
    [InlineData("http://one.test/a", "https://one.test/b", true)]
    [InlineData("http://one.test:80/a", "https://ONE.test:443/b", true)]
    [InlineData("http://one.test/a", "https://one.test:8443/b", false)]
    [InlineData("http://one.test:8080/a", "https://one.test/b", false)]
    [InlineData("http://one.test:8080/a", "https://one.test:8080/b", false)]
    [InlineData("http://one.test/a", "https://www.one.test/b", false)]
    [InlineData("https://one.test/a", "https://one.test:8443/b", false)]
    public async Task An_upgrade_to_https_on_the_default_ports_keeps_the_credentials(string from, string to, bool areKept)
    {
        var sent = new SentRequests();
        var handler = new ScriptedHandler(sent.Answer(HttpStatusCode.PermanentRedirect, to), sent.Answer(HttpStatusCode.OK));
        using var invoker = Invoker(handler);
        using var request = RequestWithCredentials(from);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(2, sent.All.Count);
        var step = sent.All[1];
        foreach (var name in new[] { "Cookie", "Host", "X-Key", "X-Body-Signature" })
            Assert.Equal(areKept, step.Headers.ContainsKey(name));
        Assert.False(step.Headers.ContainsKey("Authorization"));
    }

    // The handler of .NET writes the trace headers of a step into the message, unless it finds some there.
    [Theory]
    [InlineData(null, "step 1", "step 2")]
    [InlineData("mine", "mine", "mine")]
    public async Task Each_step_has_trace_headers_of_its_own_unless_the_caller_wrote_them(
        string? own,
        string first,
        string second
    )
    {
        var seen = new List<string>();
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Step(HttpStatusCode status) =>
            (request, _) =>
            {
                if (!request.Headers.NonValidated.Contains("traceparent"))
                    request.Headers.TryAddWithoutValidation("traceparent", $"step {seen.Count + 1}");
                seen.Add(request.Headers.GetValues("traceparent").Single());
                var response = new HttpResponseMessage(status);
                response.Headers.TryAddWithoutValidation("Location", "/b");
                return Task.FromResult(response);
            };
        using var invoker = Invoker(new ScriptedHandler(Step(HttpStatusCode.Found), Step(HttpStatusCode.OK)));
        using var request = Request("GET", Start);
        if (own is not null)
            request.Headers.TryAddWithoutValidation("traceparent", own);

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal([first, second], seen);
    }

    private static HttpMessageInvoker Invoker(ScriptedHandler handler, int maxRedirects = 10) =>
        new(new RedirectHandler(handler, maxRedirects));

    private static HttpRequestMessage Request(string method, string url) => new(HttpMethod.Parse(method), url);

    private static HttpRequestMessage RequestWithCredentials(string url = Start)
    {
        var request = Request("POST", url);
        request.Content = new ByteArrayContent("body"u8.ToArray());
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "text/plain");
        request.Content.Headers.TryAddWithoutValidation("X-Body-Signature", "s");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer t");
        request.Headers.TryAddWithoutValidation("Cookie", "id=1");
        request.Headers.TryAddWithoutValidation("Host", "virtual.test");
        request.Headers.TryAddWithoutValidation("X-Key", "k");
        request.Headers.TryAddWithoutValidation("X-Trace", "t");
        request.Options.Set(RedirectHandler.CredentialHeaders, ["x-key", "x-body-signature"]);
        return request;
    }

    private sealed class DisposeProbe() : ByteArrayContent([])
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }
}
