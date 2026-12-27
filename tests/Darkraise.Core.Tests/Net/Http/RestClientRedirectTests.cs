using System.Collections.Concurrent;
using System.Net;
using Darkraise.Net.Http;
using Darkraise.Net.Http.Auth;
using Darkraise.Net.Http.Internal;

namespace Darkraise.Tests.Net.Http;

// Two servers on one address have two ports, and so are two origins.
public sealed class RestClientRedirectTests
{
    private const string Ok = "ok";

    [Fact]
    public void The_client_follows_redirects_itself()
    {
        using var following = RestClient.CreateTransport(new RestClientOptions());
        using var returning = RestClient.CreateTransport(new RestClientOptions { FollowRedirects = false });

        var redirects = Assert.IsType<RedirectHandler>(following);
        Assert.False(Assert.IsType<SocketsHttpHandler>(redirects.InnerHandler).AllowAutoRedirect);
        Assert.False(Assert.IsType<SocketsHttpHandler>(returning).AllowAutoRedirect);
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, 1)]
    public async Task The_options_say_how_far_redirects_are_followed(bool followRedirects, int requests)
    {
        var heads = new ConcurrentQueue<string>();
        await using var server = Serve(heads, _ => LoopbackServer.Response(302, "", "Location: /next"));
        using var client = new RestClient(new RestClientOptions { FollowRedirects = followRedirects, MaxRedirects = 2 });

        var response = await client.Get(server.Url).ExecuteAsync();

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(requests, heads.Count);
    }

    [Fact]
    public async Task An_api_key_in_a_header_stays_with_its_origin()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        await using var other = Serve(otherHeads, _ => LoopbackServer.Response(200, Ok));
        await using var first = Serve(firstHeads, _ => LoopbackServer.Response(302, "", $"Location: {other.Url}landing"));
        using var client = Client(first, new ApiKeyAuthenticator("X-Api-Key", "S3CRET"));

        var response = await client
            .Get("start")
            .AddHeader("Cookie", "id=S3CRET")
            .AddHeader("X-Request", "travels")
            .ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.Equal($"{other.Url}landing", response.ResponseUri?.AbsoluteUri);
        var firstHead = Assert.Single(firstHeads);
        Assert.Contains("X-Api-Key: S3CRET\r\n", firstHead, StringComparison.Ordinal);
        Assert.Contains("Cookie: id=S3CRET\r\n", firstHead, StringComparison.Ordinal);
        var otherHead = Assert.Single(otherHeads);
        Assert.StartsWith("GET /landing HTTP/1.1\r\n", otherHead, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", otherHead, StringComparison.Ordinal);
        Assert.Contains("X-Request: travels\r\n", otherHead, StringComparison.Ordinal);
        Assert.Contains("X-Default: travels\r\n", otherHead, StringComparison.Ordinal);
        Assert.Contains($"Host: 127.0.0.1:{other.Port}\r\n", otherHead, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_api_key_in_a_header_does_not_come_back()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        LoopbackServer? home = null;
        await using var other = Serve(otherHeads, _ => LoopbackServer.Response(302, "", $"Location: {home!.Url}home"));
        await using var first = Serve(
            firstHeads,
            head =>
                head.StartsWith("GET /home ", StringComparison.Ordinal)
                    ? LoopbackServer.Response(200, Ok)
                    : LoopbackServer.Response(302, "", $"Location: {other.Url}")
        );
        home = first;
        using var client = Client(first, new ApiKeyAuthenticator("X-Api-Key", "S3CRET"));

        var response = await client.Get("start").ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.Single(otherHeads);
        Assert.Equal([true, false], firstHeads.Select(head => head.Contains("S3CRET", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_api_key_in_a_header_goes_along_within_its_origin()
    {
        var heads = new ConcurrentQueue<string>();
        await using var server = Serve(
            heads,
            head =>
                head.StartsWith("GET /start ", StringComparison.Ordinal)
                    ? LoopbackServer.Response(302, "", "Location: /landing")
                    : LoopbackServer.Response(200, Ok)
        );
        using var client = Client(server, new ApiKeyAuthenticator("X-Api-Key", "S3CRET"));

        var response = await client.Get("start").ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.Equal([true, true], heads.Select(head => head.Contains("X-Api-Key: S3CRET\r\n", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_body_is_sent_again_to_where_a_307_leads()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        var bodies = new ConcurrentQueue<byte[]>();
        await using var other = new LoopbackServer(async connection =>
        {
            var head = await connection.ReadRequestHeadAsync();
            otherHeads.Enqueue(head!);
            bodies.Enqueue(await connection.ReadBodyAsync(head!));
            await connection.SendAsync(LoopbackServer.Response(200, Ok));
            connection.Close();
        });
        await using var first = Serve(firstHeads, _ => LoopbackServer.Response(307, "", $"Location: {other.Url}"));
        using var client = Client(first, new BearerTokenAuthenticator("S3CRET"));

        var response = await client.Post("start").WithStringBody("payload").ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.Equal("payload"u8.ToArray(), Assert.Single(bodies));
        Assert.Contains("Authorization: Bearer S3CRET\r\n", Assert.Single(firstHeads), StringComparison.Ordinal);
        var otherHead = Assert.Single(otherHeads);
        Assert.StartsWith("POST / HTTP/1.1\r\n", otherHead, StringComparison.Ordinal);
        Assert.DoesNotContain("Authorization", otherHead, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task An_api_key_in_the_query_is_not_carried_along()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        await using var other = Serve(otherHeads, _ => LoopbackServer.Response(200, Ok));
        await using var first = Serve(firstHeads, _ => LoopbackServer.Response(302, "", $"Location: {other.Url}landing?q=2"));
        using var client = Client(first, new ApiKeyAuthenticator("appid", "S3CRET", ApiKeyLocation.QueryString));

        var response = await client.Get("start").AddQueryParameter("q", "1").ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.StartsWith("GET /start?q=1&appid=S3CRET HTTP/1.1\r\n", Assert.Single(firstHeads), StringComparison.Ordinal);
        var otherHead = Assert.Single(otherHeads);
        Assert.StartsWith("GET /landing?q=2 HTTP/1.1\r\n", otherHead, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", otherHead, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Credentials_among_the_default_headers_stay_with_their_origin()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        await using var other = Serve(otherHeads, _ => LoopbackServer.Response(200, Ok));
        await using var first = Serve(firstHeads, _ => LoopbackServer.Response(302, "", $"Location: {other.Url}"));
        var options = new RestClientOptions { BaseUrl = new Uri(first.Url) };
        options.DefaultHeaders["Authorization"] = "Bearer S3CRET";
        options.DefaultHeaders["Cookie"] = "id=S3CRET";
        using var client = new RestClient(options);

        var response = await client.Get("start").ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        var firstHead = Assert.Single(firstHeads);
        Assert.Contains("Authorization: Bearer S3CRET\r\n", firstHead, StringComparison.Ordinal);
        Assert.Contains("Cookie: id=S3CRET\r\n", firstHead, StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", Assert.Single(otherHeads), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_client_tells_the_handler_which_headers_the_authenticator_added_or_changed()
    {
        IReadOnlyCollection<string>? names = null;
        var handler = new ScriptedHandler(
            (request, _) =>
            {
                request.Options.TryGetValue(RedirectHandler.CredentialHeaders, out names);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            }
        );
        using var client = ScriptedHandler.Client(handler, o => o.Authenticator = new HeaderAuthenticator());

        await client
            .Post("x")
            .WithStringBody("body")
            .AddHeader("X-Changed", "before")
            .AddHeader("X-Extended", "before")
            .AddHeader("X-Untouched", "before")
            .ExecuteAsync();

        Assert.NotNull(names);
        Assert.Equal(["X-Added", "X-Body-Signature", "X-Changed", "X-Extended"], names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_key_of_the_requests_own_authenticator_stays_with_its_origin()
    {
        var firstHeads = new ConcurrentQueue<string>();
        var otherHeads = new ConcurrentQueue<string>();
        await using var other = Serve(otherHeads, _ => LoopbackServer.Response(200, Ok));
        await using var first = Serve(firstHeads, _ => LoopbackServer.Response(302, "", $"Location: {other.Url}landing"));
        using var client = new RestClient(new RestClientOptions());

        var response = await client
            .Get($"{first.Url}start")
            .WithAuthenticator(new ApiKeyAuthenticator("X-Api-Key", "S3CRET"))
            .ExecuteAsync();

        Assert.Equal(Ok, response.Content);
        Assert.Contains("X-Api-Key: S3CRET\r\n", Assert.Single(firstHeads), StringComparison.Ordinal);
        Assert.DoesNotContain("S3CRET", Assert.Single(otherHeads), StringComparison.Ordinal);
    }

    private static RestClient Client(LoopbackServer server, IAuthenticator authenticator)
    {
        var options = new RestClientOptions { BaseUrl = new Uri(server.Url), Authenticator = authenticator };
        options.DefaultHeaders["X-Default"] = "travels";
        return new RestClient(options);
    }

    private static LoopbackServer Serve(ConcurrentQueue<string> heads, Func<string, string> answer) =>
        new(async connection =>
        {
            if (await connection.ReadRequestHeadAsync() is not { } head)
                return;

            heads.Enqueue(head);
            await connection.ReadBodyAsync(head);
            await connection.SendAsync(answer(head));
            connection.Close();
        });

    private sealed class HeaderAuthenticator : IAuthenticator
    {
        public ValueTask AuthenticateAsync(HttpRequestMessage request)
        {
            request.Headers.TryAddWithoutValidation("X-Added", "new");
            request.Headers.Remove("X-Changed");
            request.Headers.TryAddWithoutValidation("X-Changed", "after");
            request.Headers.TryAddWithoutValidation("X-Extended", "after");
            request.Content!.Headers.TryAddWithoutValidation("X-Body-Signature", "new");
            return ValueTask.CompletedTask;
        }
    }
}
