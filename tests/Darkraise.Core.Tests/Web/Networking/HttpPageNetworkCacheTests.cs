using System.IO.Compression;
using Darkraise.Tests.Net;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Kept answers in front of the servers; AnswerCacheTests has the rules of the cache itself.
[Trait("Category", "Webview")]
public sealed class HttpPageNetworkCacheTests
{
    private const string Address = "http://wiki.example/a";
    private const string Fresh = "Cache-Control: max-age=60";
    private const string Tag = "ETag: \"1\"";

    private readonly ManualClock _clock = new();

    [Fact]
    public async Task A_fresh_answer_is_given_again_and_an_old_one_is_asked_about()
    {
        await using var sites = Serving(ask =>
            ask.Header("If-None-Match") is null
                ? PageSites.Reply(
                    200,
                    "text",
                    Fresh,
                    Tag,
                    "Content-Type: text/css; charset=koi8-r",
                    "X-A: old",
                    "Set-Cookie: a=1"
                )
                : PageSites.Reply(304, "", Fresh, "X-A: new", "Set-Cookie: b=1")
        );

        string first = await ReadAsync(sites, Address);
        _clock.Advance(TimeSpan.FromSeconds(59));
        using NetworkResponse kept = await sites.GetAsync($"{Address}#part");
        Assert.Single(sites.Asked);
        Assert.Equal(("text", "text"), (first, await TextOf(kept)));
        Assert.Equal((200, $"{Address}#part", "old"), (kept.Status, kept.Address, kept.Header("X-A")));
        Assert.Equal(("text/css", "koi8-r", 4L), (kept.MediaType, kept.Charset, kept.Length));
        Assert.Null(kept.Header("Set-Cookie"));

        _clock.Advance(TimeSpan.FromSeconds(1));
        using NetworkResponse checkedAgain = await sites.GetAsync(Address);
        Assert.Equal((200, "new", "text"), (checkedAgain.Status, checkedAgain.Header("X-A"), await TextOf(checkedAgain)));
        Assert.Equal("\"1\"", sites.Asked.Last().Header("If-None-Match"));
        Assert.Equal("a=1; b=1", sites.Network.GetScriptCookies(Address, PageSites.Page(Address)));

        // The 304 has begun a new lifetime.
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal("text", await ReadAsync(sites, Address));
        Assert.Equal(2, sites.Asked.Count);
    }

    [Theory]
    [InlineData(NetworkCacheMode.Default, 0, null, null, 1)]
    [InlineData(NetworkCacheMode.Default, 60, "\"1\"", null, 1)]
    [InlineData(NetworkCacheMode.PreferKept, 60, null, null, 1)]
    [InlineData(NetworkCacheMode.Revalidate, 0, "\"1\"", "max-age=0", 1)]
    [InlineData(NetworkCacheMode.Reload, 0, null, "no-cache", 2)]
    public async Task The_mode_decides_whether_the_server_is_asked(
        NetworkCacheMode mode,
        int age,
        string? condition,
        string? told,
        int version
    )
    {
        int versions = 0;
        await using var sites = Serving(ask =>
            ask.Header("If-None-Match") is null ? PageSites.Reply(200, $"{++versions}", Fresh, Tag) : PageSites.Reply(304)
        );
        await ReadAsync(sites, Address);
        _clock.Advance(TimeSpan.FromSeconds(age));

        string text = await ReadAsync(sites, Address, mode);

        PageAsk[] later = [.. sites.Asked.Skip(1)];
        Assert.Equal($"{version}", text);
        Assert.Equal(condition is null && told is null ? 0 : 1, later.Length);
        Assert.All(later, ask => Assert.Equal((condition, told), (ask.Header("If-None-Match"), ask.Header("Cache-Control"))));
        Assert.Equal(text, await ReadAsync(sites, Address, NetworkCacheMode.PreferKept));
        Assert.Equal(1 + later.Length, sites.Asked.Count);
    }

    [Fact]
    public async Task A_new_answer_takes_the_place_of_one_that_no_longer_holds()
    {
        int versions = 0;
        await using var sites = Serving(_ => PageSites.Reply(200, $"{++versions}", Fresh, Tag));
        await ReadAsync(sites, Address);
        _clock.Advance(TimeSpan.FromSeconds(60));

        Assert.Equal("2", await ReadAsync(sites, Address));
        Assert.Equal("2", await ReadAsync(sites, Address));
        Assert.Equal(2, sites.Asked.Count);
    }

    [Fact]
    public async Task Only_an_answer_that_was_read_to_its_end_is_kept()
    {
        await using var sites = new PageSites { Time = _clock };
        sites.Serve("wiki.example", _ => PageSites.Reply(200, "text", Fresh));
        sites.Serve(
            "short.example",
            async connection =>
            {
                await connection.ReadRequestHeadAsync();
                await connection.SendAsync($"HTTP/1.1 200 OK\r\n{Fresh}\r\nContent-Length: 9\r\n\r\ntext");
                connection.Close();
            }
        );

        using (NetworkResponse left = await sites.GetAsync(Address))
            Assert.Equal(2, await left.Body.ReadAsync(new byte[2]));
        await ReadAsync(sites, Address);
        Assert.Equal(2, sites.Asked.Count);

        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse cut = await sites.GetAsync("http://short.example/");
            Assert.Equal(NetworkFailure.ConnectionLost, (await cut.ReadAsync(100)).Failure);
        }
    }

    [Fact]
    public async Task An_answer_that_varies_is_given_only_to_a_request_like_the_first()
    {
        await using var sites = Serving(ask => PageSites.Reply(200, ask.Header("Cookie") ?? "none", Fresh, "Vary: Cookie"));

        Assert.Equal("none", await ReadAsync(sites, Address));
        sites.Network.SetScriptCookie(Address, PageSites.Page(Address), "a=1");
        Assert.Equal("a=1", await ReadAsync(sites, Address));
        Assert.Equal("a=1", await ReadAsync(sites, Address));
        Assert.Equal(2, sites.Asked.Count);
    }

    [Fact]
    public async Task A_request_without_cookies_does_not_see_what_was_kept_with_them()
    {
        await using var sites = Serving(ask => PageSites.Reply(200, ask.Header("Cookie") ?? "none", Fresh));
        sites.Network.SetScriptCookie(Address, PageSites.Page(Address), "a=1");
        await ReadAsync(sites, Address);

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = NetworkDestination.Document,
                Credentials = NetworkCredentials.Omit,
            }
        );

        Assert.Equal("none", await TextOf(answer));
    }

    [Fact]
    public async Task Each_site_has_answers_of_its_own()
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "text", Fresh));

        foreach (string page in (string[])["http://one.example/", "http://www.one.example/", "http://two.example/"])
        {
            using NetworkResponse answer = await sites.GetAsync(Address, PageSites.Page(page));
            await TextOf(answer);
        }

        Assert.Equal(2, sites.Asked.Count);
    }

    [Theory]
    [InlineData(301, "X-A: 1", 0)]
    [InlineData(302, Fresh, 0)]
    [InlineData(302, "X-A: 1", 1)]
    [InlineData(301, "Cache-Control: no-store", 1)]
    public async Task A_kept_redirect_is_followed_without_its_server(int status, string header, int asks)
    {
        await using var sites = new PageSites { Time = _clock };
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(status, "moved", "Location: http://other.example/b", header, "Set-Cookie: a=1")
        );
        sites.Serve("other.example", _ => PageSites.Reply(200, "text", Fresh));
        await ReadAsync(sites, Address);

        using NetworkResponse again = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = NetworkDestination.Document,
                CacheMode = NetworkCacheMode.PreferKept,
            }
        );

        Assert.Equal((200, "http://other.example/b", "text"), (again.Status, again.Address, await TextOf(again)));
        Assert.Equal(2 + asks, sites.Asked.Count);
    }

    [Fact]
    public async Task A_post_makes_the_network_forget_the_answers_it_may_have_changed()
    {
        await using var sites = Serving(ask =>
            ask.Method == "POST" ? PageSites.Reply(303, "", "Location: /a") : PageSites.Reply(200, "text", Fresh)
        );
        await ReadAsync(sites, Address);
        await ReadAsync(sites, "http://wiki.example/form");

        using NetworkResponse posted = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/form",
                Destination = NetworkDestination.Document,
                Method = "POST",
            }
        );
        await TextOf(posted);
        await ReadAsync(sites, "http://wiki.example/form");

        Assert.Equal(["GET /a", "GET /form", "POST /form", "GET /a", "GET /form"], sites.Asked.Select(ask => ask.Line));
    }

    [Fact]
    public async Task An_answer_of_the_local_network_is_not_given_to_a_page_of_the_internet()
    {
        await using var sites = new PageSites { Time = _clock };
        sites.Serve("router.example", _ => PageSites.Reply(200, "secret", Fresh), address: "192.168.0.1");
        const string Router = "http://router.example/";
        await ReadAsync(sites, Router);
        var link = new NetworkRequest
        {
            Address = Router,
            Destination = NetworkDestination.Document,
            Initiator = PageSites.Page("http://wiki.example/"),
        };

        using NetworkResponse refused = await sites.Network.SendAsync(link);
        sites.Network.AllowLocalNetwork(WebOrigin.Of("http://wiki.example/"));
        using NetworkResponse allowed = await sites.Network.SendAsync(link);

        Assert.Equal(NetworkFailure.RefusedLocalNetwork, refused.Failure);
        Assert.Equal(("secret", true), (await TextOf(allowed), allowed.IsLocalNetwork));
        Assert.Single(sites.Asked);
    }

    [Fact]
    public async Task A_script_that_asks_with_its_own_condition_gets_the_servers_answer()
    {
        await using var sites = Serving(ask =>
            ask.Header("If-None-Match") is null ? PageSites.Reply(200, "text", Fresh, Tag) : PageSites.Reply(304)
        );
        await ReadAsync(sites, Address);

        using NetworkResponse own = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Address,
                Destination = NetworkDestination.Fetch,
                Headers = [new("If-None-Match", "\"1\"")],
            }
        );

        Assert.Equal(304, own.Status);
        Assert.Equal("text", await ReadAsync(sites, Address));
        Assert.Equal(2, sites.Asked.Count);
    }

    [Theory]
    [InlineData(0, 100, 2)]
    [InlineData(100_000, 3, 2)]
    [InlineData(100_000, 4, 1)]
    public async Task The_settings_limit_the_cache(long bytes, int answerBytes, int asks)
    {
        await using var sites = Serving(_ => PageSites.Reply(200, "text", Fresh));
        (sites.Options.MaxCacheBytes, sites.Options.MaxCachedAnswerBytes) = (bytes, answerBytes);

        await ReadAsync(sites, Address);
        await ReadAsync(sites, Address);

        Assert.Equal(asks, sites.Asked.Count);
    }

    [Fact]
    public async Task A_compressed_answer_of_a_real_server_is_kept_as_what_it_holds()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress))
            gzip.Write("text"u8);
        int asks = 0;
        await using var site = new HttpSite(call =>
        {
            asks++;
            return call.AnswerAsync(200, packed.ToArray(), Fresh, "Content-Encoding: gzip", "Vary: Accept-Encoding");
        });
        using var network = new HttpPageNetwork(new PageNetworkOptions { UseProxy = false });

        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse answer = await network.SendAsync(
                new NetworkRequest { Address = $"{site.Url}a", Destination = NetworkDestination.Document }
            );
            Assert.Equal((200, "text"), (answer.Status, await TextOf(answer)));
            Assert.Null(answer.Header("Content-Encoding"));
        }
        Assert.Equal(1, asks);
    }

    private PageSites Serving(Func<PageAsk, byte[]> answer)
    {
        var sites = new PageSites { Time = _clock };
        sites.Serve("wiki.example", answer);
        return sites;
    }

    private static async Task<string> ReadAsync(PageSites sites, string address, NetworkCacheMode mode = NetworkCacheMode.Default)
    {
        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = address,
                Destination = NetworkDestination.Document,
                CacheMode = mode,
            }
        );
        return await TextOf(answer);
    }

    private static async Task<string> TextOf(NetworkResponse answer)
    {
        NetworkContent content = await answer.ReadAsync(1000);
        Assert.Equal(NetworkFailure.None, content.Failure);
        return System.Text.Encoding.UTF8.GetString(content.Bytes.Span);
    }
}
