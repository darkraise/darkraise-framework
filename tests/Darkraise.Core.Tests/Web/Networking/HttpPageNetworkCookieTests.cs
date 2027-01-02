using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Cookies on their way between servers, the jar and scripts; CookieJarTests has the rules of the jar itself.
[Trait("Category", "Webview")]
public sealed class HttpPageNetworkCookieTests
{
    private const string Wiki = "https://wiki.example/";
    private const string Other = "https://other.example/";

    [Fact]
    public async Task Every_step_of_a_request_takes_and_sends_cookies()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "one.example",
            ask =>
                ask.Target == "/a"
                    ? PageSites.Reply(302, "", "Location: /b", "Set-Cookie: a=\u00e9; Path=/", "Set-Cookie: hidden=1; HttpOnly")
                    : PageSites.Reply(302, "", "Location: http://two.example/c", "Set-Cookie: b=2")
        );
        sites.Serve("two.example", _ => PageSites.Reply(200, "", "Set-Cookie: c=3", "Set-Cookie2: d=4", "X-A: 1"));

        using NetworkResponse answer = await sites.GetAsync("http://one.example/a");
        using NetworkResponse again = await sites.GetAsync("http://one.example/a");

        Assert.Equal(
            // The head was read as Latin-1, and cookies are UTF-8.
            [null, "a=\u00c3\u00a9; hidden=1", null, "a=\u00c3\u00a9; hidden=1; b=2", "a=\u00c3\u00a9; hidden=1; b=2", "c=3"],
            sites.Asked.Select(ask => ask.Header("Cookie"))
        );
        Assert.Equal(["Content-Length", "X-A"], answer.Headers.Select(header => header.Name).Order());
        Assert.Equal(
            "a=\u00e9; b=2",
            sites.Network.GetScriptCookies("http://one.example/page", PageSites.Page("http://one.example/page"))
        );
    }

    [Theory]
    [InlineData("user", "GET", NetworkDestination.Document, "lax=1; strict=1; none=1")]
    [InlineData(Wiki, "GET", NetworkDestination.Image, "lax=1; strict=1; none=1")]
    [InlineData("https://www.wiki.example/", "POST", NetworkDestination.Script, "lax=1; strict=1; none=1")]
    [InlineData(Other, "GET", NetworkDestination.Document, "lax=1; none=1")]
    // "lax" does not say what it is, and is new.
    [InlineData(Other, "POST", NetworkDestination.Document, "lax=1; none=1")]
    [InlineData(Other, "GET", NetworkDestination.Image, "none=1")]
    [InlineData(Other, "GET", NetworkDestination.Frame, "none=1")]
    [InlineData("http://wiki.example/", "GET", NetworkDestination.Image, "none=1")]
    public async Task The_page_that_asks_decides_which_cookies_go(
        string page,
        string method,
        NetworkDestination destination,
        string cookies
    )
    {
        await using var sites = SignedIn();

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Wiki,
                Destination = destination,
                Method = method,
                Initiator = page == "user" ? null : PageSites.Page(page),
            }
        );

        Assert.Equal((200, cookies), (answer.Status, sites.Asked.Single().Header("Cookie")));
    }

    [Fact]
    public async Task A_redirect_is_judged_by_where_it_leads()
    {
        await using var sites = SignedIn();
        sites.Serve("other.example", _ => PageSites.Reply(302, "", $"Location: {Wiki}"), tls: true);

        using NetworkResponse ofWiki = await sites.GetAsync($"{Other}a", PageSites.Page(Wiki));
        using NetworkResponse ofOther = await sites.GetAsync($"{Other}a", PageSites.Page(Other));

        Assert.Equal([null, "lax=1; strict=1; none=1", null, "none=1"], sites.Asked.Select(ask => ask.Header("Cookie")));
    }

    [Fact]
    public async Task An_answer_that_comes_after_the_clearing_leaves_nothing()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "clinic.example",
            ask =>
                ask.Target == "/"
                    ? PageSites.Reply(302, "", "Location: /b", "Set-Cookie: a=1; Max-Age=600")
                    : PageSites.Reply(200, "", "Set-Cookie: b=1; Max-Age=600", "Strict-Transport-Security: max-age=600"),
            tls: true
        );
        sites.Hold("clinic.example/");
        Task<NetworkResponse> asked = sites.GetAsync("https://clinic.example/");
        for (int i = 0; i < 1000 && sites.Asked.IsEmpty; i++)
            await Task.Delay(10);
        Assert.Single(sites.Asked);

        sites.Network.Clear();
        sites.LetGo("clinic.example/");
        using NetworkResponse late = await asked;

        Assert.Equal((200, "https://clinic.example/b"), (late.Status, late.Address));
        Assert.Empty(sites.Network.ExportCookies());
        Assert.Empty(sites.Network.ExportStrictHosts());
        using NetworkResponse next = await sites.GetAsync("https://clinic.example/b");
        Assert.Equal("b", Assert.Single(sites.Network.ExportCookies()).Name);
        Assert.Single(sites.Network.ExportStrictHosts());
    }

    [Fact]
    public async Task Clearing_forgets_the_cookies_and_the_answers()
    {
        await using var sites = new PageSites();
        sites.Serve("one.example", _ => PageSites.Reply(200, "x", "Cache-Control: max-age=600", "Set-Cookie: a=1; Max-Age=600"));
        async Task ReadAsync()
        {
            using NetworkResponse answer = await sites.GetAsync("http://one.example/");
            await answer.ReadAsync(100);
        }
        await ReadAsync();
        await ReadAsync();
        Assert.Single(sites.Asked);
        Assert.Single(sites.Network.ExportCookies());

        sites.Network.Clear();
        Assert.Empty(sites.Network.ExportCookies());
        sites.Network.SendsDoNotTrack = true;
        await ReadAsync();
        Assert.Equal([null, null], sites.Asked.Select(ask => ask.Header("Cookie")));
        Assert.Equal([null, "1"], sites.Asked.Select(ask => ask.Header("DNT")));
    }

    [Fact]
    public async Task A_part_of_another_site_sets_only_cookies_that_are_for_all_sites()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, "", "Set-Cookie: lax=1", "Set-Cookie: none=1; SameSite=None; Secure"),
            tls: true
        );

        using NetworkResponse answer = await sites.GetAsync(Wiki, PageSites.Page(Other));

        Assert.Equal("none=1", sites.Network.GetScriptCookies(Wiki, PageSites.Page(Wiki)));
    }

    [Fact]
    public async Task One_answer_sets_no_more_cookies_than_a_site_may_have()
    {
        await using var sites = new PageSites();
        sites.Options.MaxCookiesPerSite = 3;
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, "", [.. Enumerable.Range(0, 9).Select(i => $"Set-Cookie: c{i}=1")])
        );

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(
            "c0=1; c1=1; c2=1",
            sites.Network.GetScriptCookies("http://wiki.example/", PageSites.Page("http://wiki.example/"))
        );
    }

    [Fact]
    public async Task A_request_without_cookies_sends_and_takes_none()
    {
        await using var sites = SignedIn(_ => PageSites.Reply(200, "", "Set-Cookie: new=1"));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = Wiki,
                Destination = NetworkDestination.Fetch,
                Credentials = NetworkCredentials.Omit,
            }
        );

        Assert.Null(sites.Asked.Single().Header("Cookie"));
        Assert.Null(answer.Header("Set-Cookie"));
        Assert.DoesNotContain("new", sites.Network.GetScriptCookies(Wiki, PageSites.Page(Wiki)));
    }

    [Fact]
    public async Task Saved_cookies_are_sent_by_the_next_network()
    {
        await using var before = new PageSites { Time = new ManualClock() };
        before.Network.SetScriptCookie(Wiki, PageSites.Page(Wiki), "kept=1; Max-Age=60");
        before.Network.SetScriptCookie(Wiki, PageSites.Page(Wiki), "session=1");
        await using var after = new PageSites { Time = new ManualClock() };
        after.Serve("wiki.example", _ => PageSites.Reply(200), tls: true);

        after.Network.ImportCookies(before.Network.ExportCookies());
        using NetworkResponse answer = await after.GetAsync(Wiki);

        Assert.Equal("kept=1", after.Asked.Single().Header("Cookie"));
    }

    [Fact]
    public async Task The_settings_limit_the_cookies()
    {
        await using var few = new PageSites();
        (few.Options.MaxCookiesPerSite, few.Options.MaxCookies) = (2, 3);
        await using var none = new PageSites();
        none.Options.MaxCookies = 0;
        string[] pages = [Wiki, Other, "https://third.example/"];

        foreach (string page in pages)
        foreach (string cookie in (string[])["a=1", "b=1", "c=1"])
        {
            few.Network.SetScriptCookie(page, PageSites.Page(page), cookie);
            none.Network.SetScriptCookie(page, PageSites.Page(page), cookie);
        }

        Assert.Equal(
            3,
            pages.Sum(page =>
                few.Network.GetScriptCookies(page, PageSites.Page(page)).Split("; ", StringSplitOptions.RemoveEmptyEntries).Length
            )
        );
        Assert.Equal("c=1", few.Network.GetScriptCookies(pages[2], PageSites.Page(pages[2])));
        Assert.All(pages, page => Assert.Equal("", none.Network.GetScriptCookies(page, PageSites.Page(page))));
    }

    private static PageSites SignedIn(Func<PageAsk, byte[]>? answer = null)
    {
        var sites = new PageSites();
        sites.Serve("wiki.example", answer ?? (_ => PageSites.Reply(200)), tls: true);
        sites.Network.SetScriptCookie(Wiki, PageSites.Page(Wiki), "lax=1");
        sites.Network.SetScriptCookie(Wiki, PageSites.Page(Wiki), "strict=1; SameSite=Strict");
        sites.Network.SetScriptCookie(Wiki, PageSites.Page(Wiki), "none=1; SameSite=None; Secure");
        return sites;
    }
}
