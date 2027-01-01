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
    public void A_header_says_for_which_hosts_and_how_long(string header, string host, bool expected)
    {
        var hosts = new StrictHosts(_clock);
        hosts.Take("bank.example", header);
        _clock.Advance(TimeSpan.FromSeconds(59));

        Assert.Equal(expected, hosts.Contains(host));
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
