using System.Text;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class HttpPageNetworkCrossOriginTests
{
    private const string Page = "https://site.example/page";
    private const string Api = "https://api.example/data";
    private const string Anyone = "Access-Control-Allow-Origin: *";
    private const string Site = "Access-Control-Allow-Origin: https://site.example";
    private const string WithCookies = "Access-Control-Allow-Credentials: true";

    private static NetworkRequest Request(
        string address = Api,
        string method = "GET",
        NetworkMode mode = NetworkMode.Cors,
        NetworkCredentials credentials = NetworkCredentials.SameOrigin,
        NetworkRedirect redirect = NetworkRedirect.Follow,
        params NetworkHeader[] headers
    ) =>
        new()
        {
            Address = address,
            Destination = NetworkDestination.Fetch,
            Initiator = PageSites.Page(Page),
            Method = method,
            Mode = mode,
            Credentials = credentials,
            Redirect = redirect,
            Headers = headers,
            Referrer = Page,
        };

    private static PageSites Serving(Func<PageAsk, byte[]> answer)
    {
        var sites = new PageSites();
        sites.Serve("api.example", answer, tls: true);
        return sites;
    }

    private static async Task<string> TextOf(NetworkResponse answer) =>
        Encoding.UTF8.GetString((await answer.ReadAsync(1000)).Bytes.Span);

    [Fact]
    public async Task An_answer_that_lets_the_page_read_it_comes_with_the_headers_it_names()
    {
        await using var sites = Serving(_ =>
            PageSites.Reply(
                201,
                "text",
                Site,
                "Content-Type: text/plain; charset=utf-8",
                "ETag: x",
                "X-Total: 7",
                "Access-Control-Expose-Headers: x-total"
            )
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request());

        Assert.Equal((201, NetworkResponseType.Cors, "text"), (answer.Status, answer.Type, await TextOf(answer)));
        Assert.Equal(["Content-Length", "Content-Type", "X-Total"], answer.Headers.Select(h => h.Name).Order());
        PageAsk ask = sites.Asked.Single();
        Assert.Equal(("GET /data", "https://site.example"), (ask.Line, ask.Header("Origin")));
    }

    [Theory]
    [InlineData(NetworkCredentials.Omit, "*", "X-B")]
    [InlineData(NetworkCredentials.Include, "*", null)]
    [InlineData(NetworkCredentials.Include, "*, X-B", "X-B")]
    public async Task A_star_names_every_header_where_no_cookies_go(NetworkCredentials credentials, string exposed, string? read)
    {
        await using var sites = Serving(_ =>
            PageSites.Reply(200, "", Site, WithCookies, "X-B: 1", $"Access-Control-Expose-Headers: {exposed}")
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request(credentials: credentials));

        Assert.Equal(NetworkFailure.None, answer.Failure);
        Assert.Equal(read, answer.Headers.SingleOrDefault(header => header.Name == "X-B").Name);
    }

    [Theory]
    [InlineData(NetworkCredentials.SameOrigin, "")]
    [InlineData(NetworkCredentials.SameOrigin, "Access-Control-Allow-Origin: https://other.example")]
    [InlineData(NetworkCredentials.Include, Anyone)]
    [InlineData(NetworkCredentials.Include, Site)]
    public async Task An_answer_that_does_not_is_a_failure(NetworkCredentials credentials, string header)
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "secret", header.Length == 0 ? [] : [header]));

        using NetworkResponse answer = await sites.Network.SendAsync(Request(credentials: credentials));

        Assert.Equal(
            (NetworkFailure.RefusedCrossOrigin, 0, "api.example did not let the page read its answer."),
            (answer.Failure, answer.Status, answer.Reason)
        );
        Assert.Empty(answer.Headers);
    }

    [Fact]
    public async Task An_answer_without_the_servers_word_tells_nothing()
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "secret", "Content-Type: text/plain"));

        using NetworkResponse answer = await sites.Network.SendAsync(
            Request(mode: NetworkMode.NoCors, headers: [new("X-Mine", "1"), new("Accept", "a/b"), new("Range", "bytes=0-1")])
        );

        Assert.Equal(
            (0, NetworkResponseType.Opaque, "", null),
            (answer.Status, answer.Type, await TextOf(answer), answer.MediaType)
        );
        Assert.Empty(answer.Headers);
        PageAsk ask = sites.Asked.Single();
        Assert.Equal(
            (null, null, null, "a/b"),
            (ask.Header("Origin"), ask.Header("X-Mine"), ask.Header("Range"), ask.Header("Accept"))
        );
    }

    [Fact]
    public async Task An_answer_without_the_servers_word_does_not_tell_where_it_came_from()
    {
        await using var sites = Serving(ask =>
            ask.Target == "/data"
                ? PageSites.Reply(302, "", "Location: https://api.example/of-the-user-anna")
                : PageSites.Reply(200, "secret")
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request(mode: NetworkMode.NoCors));

        Assert.Equal(2, sites.Asked.Count);
        Assert.Equal(
            (NetworkResponseType.Opaque, Api, false, false),
            (answer.Type, answer.Address, answer.IsRedirected, answer.HasLeftOrigin)
        );
    }

    [Fact]
    public async Task An_image_is_opaque_and_whole_unless_its_server_keeps_it()
    {
        await using var sites = Serving(ask =>
            PageSites.Reply(200, "bytes", ask.Target == "/kept" ? ["Cross-Origin-Resource-Policy: same-site"] : [])
        );

        using NetworkResponse shown = await sites.GetAsync(Api, PageSites.Page(Page));
        using NetworkResponse kept = await sites.GetAsync("https://api.example/kept", PageSites.Page(Page));

        Assert.Equal((200, NetworkResponseType.Opaque, "bytes"), (shown.Status, shown.Type, await TextOf(shown)));
        Assert.Equal(NetworkFailure.RefusedCrossOrigin, kept.Failure);
    }

    [Theory]
    [InlineData("PUT", NetworkMode.NoCors, NetworkRedirect.Follow)]
    [InlineData("GET", NetworkMode.NoCors, NetworkRedirect.Manual)]
    [InlineData("GET", NetworkMode.SameOrigin, NetworkRedirect.Follow)]
    public async Task What_needs_the_servers_word_is_not_sent_without_it(
        string method,
        NetworkMode mode,
        NetworkRedirect redirect
    )
    {
        await using var sites = Serving(_ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(Request(method: method, mode: mode, redirect: redirect));

        Assert.Equal(NetworkFailure.RefusedCrossOrigin, answer.Failure);
        Assert.Empty(sites.Dialed);
    }

    [Fact]
    public async Task A_request_that_no_form_could_send_is_asked_about_first()
    {
        await using var sites = Serving(ask =>
            ask.Method == "OPTIONS"
                ? PageSites.Reply(
                    204,
                    "",
                    Site,
                    "Access-Control-Allow-Methods: PUT",
                    "Access-Control-Allow-Headers: Content-Type, X-B"
                )
                : PageSites.Reply(200, "done", Site)
        );
        NetworkRequest request = Request(
            method: "PUT",
            headers: [new("X-B", "1"), new("Content-Type", "application/json"), new("Accept", "a/b")]
        );

        using NetworkResponse answer = await sites.Network.SendAsync(request);

        Assert.Equal("done", await TextOf(answer));
        PageAsk[] asked = [.. sites.Asked];
        Assert.Equal(["OPTIONS /data", "PUT /data"], asked.Select(ask => ask.Line));
        Assert.Equal(
            """
            OPTIONS /data HTTP/1.1
            Host: api.example
            User-Agent: Mozilla/5.0 (compatible; Darkraise)
            Accept-Language: en-US,en;q=0.9
            Accept: */*
            Origin: https://site.example
            Referer: https://site.example/
            Sec-Fetch-Dest: empty
            Sec-Fetch-Mode: cors
            Sec-Fetch-Site: cross-site
            Accept-Encoding: gzip, deflate, br
            Access-Control-Request-Method: PUT
            Access-Control-Request-Headers: content-type,x-b
            """.ReplaceLineEndings("\r\n"),
            asked[0].Head.TrimEnd()
        );
    }

    [Theory]
    [InlineData("PUT", "*", "*", NetworkCredentials.Omit, true)]
    [InlineData("PUT", "*", "*", NetworkCredentials.Include, false)]
    [InlineData("PUT", "put", "x-b", NetworkCredentials.Omit, false)]
    [InlineData("PUT", "PUT", "", NetworkCredentials.Omit, false)]
    [InlineData("POST", "", "X-B", NetworkCredentials.Include, true)]
    [InlineData("PUT", "PUT, ;", "x-b", NetworkCredentials.Omit, false)]
    public async Task The_server_names_what_it_takes(
        string method,
        string methods,
        string names,
        NetworkCredentials credentials,
        bool isTaken
    )
    {
        await using var sites = Serving(ask =>
            ask.Method == "OPTIONS"
                ? PageSites.Reply(
                    200,
                    "",
                    Site,
                    WithCookies,
                    $"Access-Control-Allow-Methods: {methods}",
                    $"Access-Control-Allow-Headers: {names}"
                )
                : PageSites.Reply(200, "", Site, WithCookies)
        );

        using NetworkResponse answer = await sites.Network.SendAsync(
            Request(method: method, credentials: credentials, headers: new NetworkHeader("X-B", "1"))
        );

        Assert.Equal(isTaken ? NetworkFailure.None : NetworkFailure.RefusedCrossOrigin, answer.Failure);
        Assert.Equal(isTaken ? 2 : 1, sites.Asked.Count);
    }

    [Fact]
    public async Task A_star_does_not_name_Authorization()
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "", Anyone, "Access-Control-Allow-Headers: *"));

        using NetworkResponse answer = await sites.Network.SendAsync(Request(headers: new NetworkHeader("Authorization", "x")));

        Assert.Equal((NetworkFailure.RefusedCrossOrigin, 1), (answer.Failure, sites.Asked.Count));
    }

    [Theory]
    [InlineData(404, "")]
    [InlineData(302, "Location: https://api.example/other")]
    public async Task A_question_is_answered_with_yes_or_not_at_all(int status, string header)
    {
        await using var sites = Serving(_ =>
            PageSites.Reply(
                status,
                "",
                [Site, "Access-Control-Allow-Methods: PUT", .. header.Length > 0 ? [header] : Array.Empty<string>()]
            )
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request(method: "PUT"));

        Assert.Equal((NetworkFailure.RefusedCrossOrigin, 1), (answer.Failure, sites.Asked.Count));
    }

    [Fact]
    public async Task What_a_server_agreed_to_holds_for_as_long_as_it_said()
    {
        var clock = new ManualClock();
        await using var sites = new PageSites { Time = clock };
        sites.Serve(
            "api.example",
            _ => PageSites.Reply(200, "", Anyone, "Access-Control-Allow-Methods: PUT, DELETE", "Access-Control-Max-Age: 60"),
            tls: true
        );

        await SendAsync("PUT");
        await SendAsync("PUT");
        await SendAsync("DELETE");
        clock.Advance(TimeSpan.FromSeconds(61));
        await SendAsync("PUT");

        Assert.Equal("OPTIONS PUT PUT DELETE OPTIONS PUT", string.Join(' ', sites.Asked.Select(ask => ask.Method)));

        async Task SendAsync(string method)
        {
            using NetworkResponse answer = await sites.Network.SendAsync(Request(method: method));
            Assert.Equal(200, answer.Status);
        }
    }

    [Fact]
    public async Task A_redirect_is_checked_and_asked_about_again()
    {
        await using var sites = Serving(ask =>
            ask.Method == "OPTIONS" ? PageSites.Reply(204, "", Anyone, "Access-Control-Allow-Headers: x-b")
            : ask.Target == "/data" ? PageSites.Reply(307, "", Site, "Location: https://third.example/end")
            : PageSites.Reply(200, "", Site)
        );
        sites.Serve(
            "third.example",
            ask =>
                ask.Method == "OPTIONS"
                    ? PageSites.Reply(204, "", Anyone, "Access-Control-Allow-Headers: x-b")
                    : PageSites.Reply(200, "end", "Access-Control-Allow-Origin: null"),
            tls: true
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request(headers: new NetworkHeader("X-B", "1")));

        Assert.Equal(("end", true, "https://third.example/end"), (await TextOf(answer), answer.IsRedirected, answer.Address));
        Assert.Equal(
            "api OPTIONS https://site.example, api GET https://site.example, third OPTIONS null, third GET null",
            string.Join(", ", sites.Asked.Select(ask => $"{ask.Host.Split('.')[0]} {ask.Method} {ask.Header("Origin")}"))
        );
    }

    [Fact]
    public async Task A_redirect_that_does_not_let_the_page_read_it_is_not_followed()
    {
        await using var sites = Serving(_ => PageSites.Reply(302, "", "Location: https://site.example/x"));
        sites.Serve("site.example", _ => PageSites.Reply(200, "own"), tls: true);

        using NetworkResponse answer = await sites.Network.SendAsync(Request());

        Assert.Equal((NetworkFailure.RefusedCrossOrigin, 1), (answer.Failure, sites.Asked.Count));
    }

    [Fact]
    public async Task A_way_back_to_the_page_still_needs_the_servers_word()
    {
        await using var sites = Serving(_ => PageSites.Reply(302, "", Site, "Location: https://site.example/x"));
        sites.Serve("site.example", _ => PageSites.Reply(200, "own"), tls: true);

        using NetworkResponse answer = await sites.Network.SendAsync(Request());

        Assert.Equal((NetworkFailure.RefusedCrossOrigin, 2), (answer.Failure, sites.Asked.Count));
        Assert.Equal("null", sites.Asked.Last().Header("Origin"));
    }

    [Fact]
    public async Task A_redirect_to_an_address_with_a_user_is_not_followed_across_origins()
    {
        await using var sites = Serving(_ => PageSites.Reply(302, "", Site, "Location: https://a:b@api.example/x"));

        using NetworkResponse answer = await sites.Network.SendAsync(Request());

        Assert.Equal((NetworkFailure.RefusedCrossOrigin, 1), (answer.Failure, sites.Asked.Count));
    }

    [Theory]
    [InlineData(NetworkRedirect.Error, NetworkFailure.RefusedRedirect, NetworkResponseType.Basic)]
    [InlineData(NetworkRedirect.Manual, NetworkFailure.None, NetworkResponseType.OpaqueRedirect)]
    public async Task A_redirect_that_the_page_does_not_want_followed_tells_nothing(
        NetworkRedirect redirect,
        NetworkFailure failure,
        NetworkResponseType type
    )
    {
        await using var sites = Serving(_ => PageSites.Reply(302, "body", Site, "Location: /secret", "X-A: 1"));

        using NetworkResponse answer = await sites.Network.SendAsync(Request(redirect: redirect));

        Assert.Equal((failure, type, 0, Api), (answer.Failure, answer.Type, answer.Status, answer.Address));
        Assert.Empty(answer.Headers);
        Assert.Single(sites.Asked);
    }

    [Theory]
    [InlineData(NetworkCredentials.Include, "own=1", "api=1")]
    [InlineData(NetworkCredentials.SameOrigin, "own=1", null)]
    [InlineData(NetworkCredentials.Omit, null, null)]
    public async Task The_request_says_whose_cookies_go_along(NetworkCredentials credentials, string? own, string? other)
    {
        await using var sites = new PageSites();
        foreach (string host in (string[])["api.example", "site.example"])
        {
            sites.Serve(
                host,
                _ => PageSites.Reply(200, "", Site, WithCookies, "Set-Cookie: new=1; SameSite=None; Secure"),
                tls: true
            );
            sites.Network.SetScriptCookie(
                $"https://{host}/",
                PageSites.Page($"https://{host}/"),
                $"{(host == "api.example" ? "api" : "own")}=1; SameSite=None; Secure"
            );
        }

        foreach (string address in (string[])[Page, Api])
            using (await sites.Network.SendAsync(Request(address, credentials: credentials))) { }

        Assert.Equal([own, other], sites.Asked.Select(ask => ask.Header("Cookie")));
        Assert.Equal(other is null ? "api=1" : "api=1; new=1", sites.Network.GetScriptCookies(Api, PageSites.Page(Api)));
    }

    [Fact]
    public async Task An_answer_kept_for_an_image_is_asked_for_again_when_a_script_wants_to_read_it()
    {
        await using var sites = Serving(ask =>
            ask.Header("Origin") is null
                ? PageSites.Reply(200, "bytes", "Cache-Control: max-age=60")
                : PageSites.Reply(200, "bytes", "Cache-Control: max-age=60", Anyone)
        );
        using (NetworkResponse image = await sites.GetAsync(Api, PageSites.Page(Page)))
            await TextOf(image);

        using NetworkResponse read = await sites.Network.SendAsync(Request(credentials: NetworkCredentials.Include));
        using NetworkResponse kept = await sites.Network.SendAsync(Request(credentials: NetworkCredentials.Omit));

        Assert.Equal(NetworkFailure.RefusedCrossOrigin, read.Failure);
        Assert.Equal("bytes", await TextOf(kept));
        Assert.Equal(3, sites.Asked.Count);
    }

    [Theory]
    [InlineData(NetworkCacheMode.NoStore, 3, "no-cache")]
    [InlineData(NetworkCacheMode.OnlyKept, 1, null)]
    public async Task A_script_says_how_the_cache_is_used(NetworkCacheMode mode, int asks, string? told)
    {
        await using var sites = new PageSites();
        sites.Serve("site.example", _ => PageSites.Reply(200, "text", "Cache-Control: max-age=60"), tls: true);
        using (NetworkResponse first = await sites.Network.SendAsync(Request(Page)))
            await TextOf(first);

        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse again = await sites.Network.SendAsync(
                new NetworkRequest
                {
                    Address = Page,
                    Destination = NetworkDestination.Fetch,
                    Initiator = PageSites.Page(Page),
                    Credentials = NetworkCredentials.SameOrigin,
                    CacheMode = mode,
                }
            );
            Assert.Equal("text", await TextOf(again));
        }

        Assert.Equal(asks, sites.Asked.Count);
        Assert.Equal(told, sites.Asked.Last().Header("Cache-Control"));
    }

    [Fact]
    public async Task An_answer_that_is_not_kept_is_not_asked_for_where_only_a_kept_one_is_wanted()
    {
        await using var sites = Serving(_ => PageSites.Reply(200));

        using NetworkResponse none = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Api,
                Destination = NetworkDestination.Fetch,
                CacheMode = NetworkCacheMode.OnlyKept,
            }
        );

        Assert.Equal(NetworkFailure.ConnectionFailed, none.Failure);
        Assert.Empty(sites.Dialed);
    }

    [Fact]
    public async Task A_question_does_not_reach_the_local_network()
    {
        await using var sites = new PageSites();
        sites.Serve("router.example", _ => PageSites.Reply(200, "", Anyone), tls: true, address: "192.168.0.1");

        using NetworkResponse answer = await sites.Network.SendAsync(Request("https://router.example/", "DELETE"));

        Assert.Equal((NetworkFailure.RefusedLocalNetwork, 0), (answer.Failure, sites.Asked.Count));
    }

    [Theory]
    [InlineData(NetworkReferrerPolicy.NoReferrer, null, null)]
    [InlineData(NetworkReferrerPolicy.SameOrigin, "https://site.example/page", null)]
    [InlineData(NetworkReferrerPolicy.Origin, "https://site.example/", "https://site.example/")]
    [InlineData(NetworkReferrerPolicy.OriginWhenCrossOrigin, "https://site.example/page", "https://site.example/")]
    [InlineData(NetworkReferrerPolicy.UnsafeUrl, "https://site.example/page", "https://site.example/page")]
    [InlineData(NetworkReferrerPolicy.NoReferrerWhenDowngrade, "https://site.example/page", "https://site.example/page")]
    public async Task A_policy_says_what_servers_are_told_of_the_page(NetworkReferrerPolicy policy, string? own, string? other)
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "", Anyone));
        sites.Serve("site.example", _ => PageSites.Reply(200), tls: true);

        foreach (string address in (string[])[Page, Api])
            using (
                await sites.Network.SendAsync(
                    new NetworkRequest
                    {
                        Address = address,
                        Destination = NetworkDestination.Fetch,
                        Mode = NetworkMode.Cors,
                        Initiator = PageSites.Page(Page),
                        Referrer = Page,
                        ReferrerPolicy = policy,
                    }
                )
            ) { }

        Assert.Equal([own, other], sites.Asked.Select(ask => ask.Header("Referer")));
    }

    [Fact]
    public async Task A_redirect_may_name_another_policy()
    {
        await using var sites = Serving(ask =>
            ask.Target == "/data"
                ? PageSites.Reply(302, "", Anyone, "Location: /b", "Referrer-Policy: origin, no-referrer, what")
                : PageSites.Reply(200, "", Anyone)
        );

        using NetworkResponse answer = await sites.Network.SendAsync(Request());

        Assert.Equal(["https://site.example/", null], sites.Asked.Select(ask => ask.Header("Referer")));
    }

    // Each server may name another policy, and none gives back what one before it took away.
    [Theory]
    [InlineData("unsafe-url", "origin", "unsafe-url", "https://site.example/page", "https://site.example/")]
    [InlineData("no-referrer", "unsafe-url", "unsafe-url", null, null)]
    [InlineData("", "unsafe-url", "unsafe-url", "https://site.example/", "https://site.example/")]
    [InlineData("unsafe-url", "unsafe-url", "origin", "https://site.example/page", "https://site.example/page")]
    public async Task A_redirect_only_takes_away_from_the_referrer(
        string first,
        string second,
        string third,
        string? toSecond,
        string? toThird
    )
    {
        await using var sites = new PageSites();
        sites.Serve(
            "site.example",
            _ => PageSites.Reply(302, "", "Location: https://api.example/b", $"Referrer-Policy: {first}"),
            tls: true
        );
        sites.Serve(
            "api.example",
            ask =>
                ask.Target == "/b"
                    ? PageSites.Reply(302, "", "Location: /c", $"Referrer-Policy: {second}")
                    : PageSites.Reply(200, "", $"Referrer-Policy: {third}"),
            tls: true
        );

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "https://site.example/a",
                Destination = NetworkDestination.Document,
                Initiator = PageSites.Page(Page),
                Referrer = Page,
            }
        );

        Assert.Equal(200, answer.Status);
        Assert.Equal(["https://site.example/page", toSecond, toThird], sites.Asked.Select(ask => ask.Header("Referer")));
    }

    [Fact]
    public async Task Whoever_sends_a_body_hears_how_much_was_sent()
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "", Anyone));
        var sent = new List<long>();

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Api,
                Destination = NetworkDestination.Fetch,
                Initiator = PageSites.Page(Page),
                Mode = NetworkMode.Cors,
                Credentials = NetworkCredentials.Omit,
                Method = "POST",
                Body = new byte[70_000],
                AsksFirst = true,
                BodySent = sent.Add,
            }
        );

        Assert.Equal(200, answer.Status);
        Assert.Equal([65_536, 70_000], sent);
        Assert.Equal(["OPTIONS", "POST"], sites.Asked.Select(ask => ask.Method));
    }
}
