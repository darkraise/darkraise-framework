using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Addresses that are asked for over https in place of http.
[Trait("Category", "Webview")]
public sealed class SecureAddressTests
{
    private const string Page = "https://wiki.example/";

    private readonly ManualClock _clock = new();

    [Fact]
    public async Task An_image_of_a_secure_page_is_asked_for_over_https()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            ask => ask.Target == "/a" ? PageSites.Reply(302, "", "Location: http://wiki.example/b") : PageSites.Reply(200),
            tls: true
        );

        using NetworkResponse ofPage = await sites.GetAsync("http://wiki.example/a#f", PageSites.Page(Page));
        using NetworkResponse ofNumber = await sites.GetAsync("http://203.0.113.1/", PageSites.Page(Page));
        using NetworkResponse ofThisComputer = await sites.GetAsync("http://localhost/", PageSites.Page(Page));

        Assert.Equal((200, "https://wiki.example/b#f"), (ofPage.Status, ofPage.Address));
        Assert.Equal(NetworkFailure.RefusedInsecure, ofNumber.Failure);
        // Nobody reads on the way to it, so what is left is the question whether the page may go there.
        Assert.Equal(NetworkFailure.RefusedLocalNetwork, ofThisComputer.Failure);
    }

    // A sandbox takes the page's origin, and with it its scheme, but the page came over https all the same.
    [Theory]
    [InlineData("https://wiki.example/sandboxed")]
    [InlineData("http://around.example/")]
    [InlineData("http://around.example/deep")]
    public async Task A_sandboxed_page_read_over_https_takes_no_part_over_http(string address)
    {
        await using var sites = new PageSites();
        const string Part = "<link rel=stylesheet href=http://plain.example/a.css><p>x";
        sites.Serve(
            "wiki.example",
            ask =>
                ask.Target switch
                {
                    "/sandboxed" => Html(Part, "Content-Security-Policy: sandbox"),
                    "/frame" => Html(
                        "<iframe src=\"data:text/html,<link rel=stylesheet href=http://plain.example/b.css>\"></iframe>"
                    ),
                    _ => Html(Part),
                },
            tls: true
        );
        sites.Serve(
            "around.example",
            ask =>
                Html(
                    ask.Target == "/deep"
                        ? "<iframe src=https://wiki.example/frame></iframe>"
                        : "<iframe sandbox src=https://wiki.example/></iframe>"
                )
        );
        sites.Serve("plain.example", _ => PageSites.Reply(200, "p { color: red }", "Content-Type: text/css"));
        using var page = new OpenedPage(sites);

        page.Load(address);
        page.RunUntil(() => page.View.IsComplete);

        Assert.Contains(sites.Asked, ask => ask.Host == "wiki.example");
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "plain.example");

        static byte[] Html(string markup, params string[] headers) =>
            PageSites.Reply(200, markup, [.. headers, "Content-Type: text/html"]);
    }

    [Fact]
    public async Task A_server_that_wants_https_alone_is_not_asked_over_http_again()
    {
        await using var sites = new PageSites { Time = _clock };
        sites.Serve("bank.example", _ => PageSites.Reply(200, "", "Strict-Transport-Security: max-age=60"), tls: true);
        sites.Serve(
            "shop.example",
            _ => PageSites.Reply(200, "", "Strict-Transport-Security: max-age=60"),
            address: "203.0.113.7"
        );

        using NetworkResponse first = await sites.GetAsync("https://bank.example/");
        using NetworkResponse typed = await sites.GetAsync("http://bank.example/a");
        using NetworkResponse plain = await sites.GetAsync("http://shop.example/");
        using NetworkResponse again = await sites.GetAsync("http://shop.example/");

        Assert.Equal((200, "https://bank.example/a"), (typed.Status, typed.Address));
        // Over http anybody could say it.
        Assert.Equal("http://shop.example/", again.Address);
    }

    [Theory]
    [InlineData("max-age=60", "bank.example", true)]
    [InlineData("max-age=60", "BANK", false)]
    [InlineData("max-age=60", "www.bank.example", false)]
    [InlineData("Max-Age=\"60\" ; IncludeSubDomains", "a.www.bank.example", true)]
    [InlineData("max-age=60; includeSubDomains", "notbank.example", false)]
    [InlineData("max-age=60; includeSubDomains", "bank.example.", true)]
    [InlineData("max-age=59", "bank.example", false)]
    [InlineData("max-age=99999999999999999999", "bank.example", true)]
    [InlineData("includeSubDomains", "bank.example", false)]
    [InlineData("max-age=x", "bank.example", false)]
    [InlineData("", "bank.example", false)]
    [InlineData("; max-age=60 ;; preload; note=\"a; max-age=0 \\\" b\"", "bank.example", true)]
    [InlineData("max-age=\"6\\0\"", "bank.example", true)]
    [InlineData("max-age=60; max-age=60", "bank.example", false)]
    [InlineData("max-age=60; includeSubDomains; INCLUDESUBDOMAINS", "bank.example", false)]
    [InlineData("max-age=60; includeSubDomains=1", "bank.example", false)]
    [InlineData("max-age=60; note=\"a", "bank.example", false)]
    [InlineData("max-age=60, max-age=60", "bank.example", false)]
    public void A_header_says_for_which_hosts_and_how_long(string header, string host, bool expected)
    {
        var hosts = new StrictHosts(_clock);
        hosts.Take("bank.example", header);
        _clock.Advance(TimeSpan.FromSeconds(59));

        Assert.Equal(expected, hosts.Contains(host));
    }

    [Fact]
    public async Task The_first_header_counts_and_the_port_stays()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "bank.example",
            _ => PageSites.Reply(200, "", "Strict-Transport-Security: max-age=60", "Strict-Transport-Security: max-age=0"),
            tls: true
        );

        using NetworkResponse first = await sites.GetAsync("https://bank.example/");
        using NetworkResponse standard = await sites.GetAsync("http://bank.example:80/");
        using NetworkResponse other = await sites.GetAsync("http://bank.example:8080/");

        Assert.Equal(("https://bank.example/", "https://bank.example:8080/"), (standard.Address, other.Address));
        Assert.Equal("bank.example", Assert.Single(sites.Network.ExportStrictHosts()).Host);
        sites.Network.Clear();
        Assert.Empty(sites.Network.ExportStrictHosts());
    }

    [Fact]
    public async Task A_part_over_http_tells_a_secure_page_nothing_of_where_the_user_has_been()
    {
        await using var sites = new PageSites();
        sites.Serve("bank.example", _ => PageSites.Reply(200), tls: true);
        sites.Network.ImportStrictHosts([new StrictHost("bank.example", DateTimeOffset.UtcNow.AddDays(1), false)]);

        using NetworkResponse part = await AskAsync(Page);
        using NetworkResponse ofPlainPage = await AskAsync("http://plain.example/");

        Assert.Equal(NetworkFailure.RefusedInsecure, part.Failure);
        Assert.Equal("https://bank.example/a.js", ofPlainPage.Address);

        Task<NetworkResponse> AskAsync(string page) =>
            sites.Network.SendAsync(
                new NetworkRequest
                {
                    Address = "http://bank.example/a.js",
                    Destination = NetworkDestination.Script,
                    Initiator = PageSites.Page(page),
                }
            );
    }

    [Fact]
    public void Hosts_are_saved_and_put_back_where_they_make_sense()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        var hosts = new StrictHosts(_clock, most: 3);
        hosts.Take("old.example", "max-age=10");
        hosts.Take("bank.example", "max-age=60; includeSubDomains");
        _clock.Advance(TimeSpan.FromSeconds(10));
        IReadOnlyList<StrictHost> saved = hosts.Export();
        Assert.Equal([new StrictHost("bank.example", now.AddSeconds(60), true)], saved);

        var later = new StrictHosts(_clock, most: 3);
        later.Take("said.example", "max-age=20");
        later.Import([
            null!,
            new StrictHost(null!, now.AddDays(1), false),
            new StrictHost("", now.AddDays(1), false),
            new StrictHost("BANK.example", now.AddDays(1), false),
            new StrictHost("dot.example.", now.AddDays(1), false),
            new StrictHost("a/b.example", now.AddDays(1), false),
            new StrictHost("203.0.113.1", now.AddDays(1), false),
            new StrictHost("ended.example", now, false),
            // Those saved last are at the end.
            new StrictHost("surplus.example", now.AddDays(1), false),
            .. saved,
            new StrictHost("said.example", now.AddDays(1), false),
            new StrictHost("long.example", DateTimeOffset.MaxValue, false),
        ]);

        Assert.Equal(
            [
                new StrictHost("said.example", now.AddSeconds(30), false),
                new StrictHost("bank.example", now.AddSeconds(60), true),
                new StrictHost("long.example", now.AddSeconds(10).AddDays(730), false),
            ],
            later.Export()
        );
        later.Clear();
        Assert.Empty(later.Export());
    }

    [Fact]
    public void A_site_with_many_hosts_pushes_out_its_own()
    {
        var hosts = new StrictHosts(_clock, most: 3);
        hosts.Take("bank.example", "max-age=10");
        hosts.Take("a.many.example", "max-age=60");
        hosts.Take("b.many.example", "max-age=61");
        hosts.Take("c.many.example", "max-age=62");
        hosts.Take("d.many.example", "max-age=63");

        Assert.Equal(
            ["bank.example", "c.many.example", "d.many.example"],
            hosts.Export().Select(host => host.Host).Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Hosts_are_forgotten_when_they_say_so_or_are_too_many()
    {
        var hosts = new StrictHosts(_clock, most: 2);
        hosts.Take("a.example", "max-age=60");
        hosts.Take("a.example", "max-age=0");
        hosts.Take("203.0.113.1", "max-age=60");
        Assert.False(hosts.Contains("a.example") || hosts.Contains("203.0.113.1"));

        hosts.Take("a.example", "max-age=60");
        hosts.Take("b.example", "max-age=50");
        hosts.Take("c.example", "max-age=60");
        Assert.Equal(
            (true, false, true),
            (hosts.Contains("a.example"), hosts.Contains("b.example"), hosts.Contains("c.example"))
        );
    }
}
