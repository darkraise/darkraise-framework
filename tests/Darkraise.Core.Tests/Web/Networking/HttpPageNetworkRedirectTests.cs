using System.Globalization;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class HttpPageNetworkRedirectTests
{
    [Theory]
    [InlineData(301, "POST", "GET")]
    [InlineData(302, "POST", "GET")]
    [InlineData(303, "POST", "GET")]
    [InlineData(307, "POST", "POST")]
    [InlineData(308, "POST", "POST")]
    [InlineData(301, "PUT", "PUT")]
    [InlineData(303, "PUT", "GET")]
    [InlineData(303, "HEAD", "HEAD")]
    [InlineData(302, "GET", "GET")]
    public async Task A_redirect_keeps_the_method_and_the_body_or_asks_with_GET(int status, string method, string then)
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            ask => ask.Target == "/a" ? PageSites.Reply(status, "", "Location: /b") : PageSites.Reply(200)
        );

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/a",
                Destination = NetworkDestination.Document,
                Method = method,
                Headers = [new("Content-Type", "text/plain"), new("X-Mine", "1")],
                Body = "words"u8.ToArray(),
            }
        );

        PageAsk last = sites.Asked.Last();
        bool hasBody = then is "POST" or "PUT";
        Assert.Equal((200, "http://wiki.example/b"), (answer.Status, answer.Address));
        Assert.Equal(($"{then} /b", hasBody ? "words" : ""), (last.Line, last.Body));
        Assert.Equal((hasBody ? "text/plain" : null, "1"), (last.Header("Content-Type"), last.Header("X-Mine")));
    }

    [Theory]
    [InlineData("b?q", "http://wiki.example/x/b?q#old")]
    [InlineData("/b#new", "http://wiki.example/b#new")]
    [InlineData("?q", "http://wiki.example/x/a?q#old")]
    [InlineData("//other.example/b", "http://other.example/b#old")]
    [InlineData("/b\r\nLocation: ", "http://wiki.example/b#old")]
    [InlineData("/caf\u00e9", "http://wiki.example/caf%C3%A9#old")]
    [InlineData("http://user:secret@other.example/\u00fc", "http://other.example/%C3%BC#old")]
    public async Task A_location_is_read_from_the_address_before_it(string location, string address)
    {
        await using var sites = new PageSites();
        byte[] Serve(PageAsk ask) =>
            ask.Line == "GET /x/a" ? PageSites.Reply(302, "", $"Location: {location}") : PageSites.Reply(200);
        sites.Serve("wiki.example", Serve);
        sites.Serve("other.example", Serve);

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/x/a#old");

        Assert.Equal((200, address), (answer.Status, answer.Address));
        Assert.Null(sites.Asked.Last().Header("Authorization"));
    }

    [Fact]
    public async Task The_page_says_where_a_redirect_may_lead()
    {
        await using var sites = new PageSites();
        var asked = new List<string>();
        sites.Serve(
            "wiki.example",
            ask => PageSites.Reply(302, "", $"Location: {(ask.Target == "/a" ? "/b" : "http://other.example/c")}")
        );
        sites.Serve("other.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/a",
                Destination = NetworkDestination.Image,
                MayRedirectTo = address =>
                {
                    asked.Add(address);
                    return !address.StartsWith("http://other.example/", StringComparison.Ordinal);
                },
            }
        );

        Assert.Equal(NetworkFailure.RefusedRedirect, answer.Failure);
        Assert.Equal(["http://wiki.example/b", "http://other.example/c"], asked);
        Assert.Equal(["GET /a", "GET /b"], sites.Asked.Select(ask => ask.Line));
    }

    [Fact]
    public async Task The_page_gives_another_address_for_that_of_a_redirect()
    {
        await using var sites = new PageSites();
        var asked = new List<string>();
        sites.Serve("wiki.example", _ => PageSites.Reply(302, "", "Location: http://other.example/c"));
        sites.Serve("third.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/a",
                Destination = NetworkDestination.Image,
                MayRedirectTo = address =>
                {
                    asked.Add(address);
                    return true;
                },
                Upgraded = address => address.With("host", "third.example")!,
            }
        );

        Assert.Equal((200, "http://third.example/c"), (answer.Status, answer.Address));
        Assert.Equal(["http://other.example/c"], asked);
    }

    [Fact]
    public async Task A_report_goes_to_another_origin_as_what_it_is_and_no_further()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(307, "", "Location: /b"), tls: true);

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "https://wiki.example/a",
                Destination = NetworkDestination.Report,
                Initiator = PageSites.Page("https://shop.example/"),
                Method = "POST",
                Headers = [new NetworkHeader("Content-Type", "application/csp-report")],
                Body = "{}"u8.ToArray(),
                Credentials = NetworkCredentials.SameOrigin,
                Redirect = NetworkRedirect.Error,
            }
        );

        Assert.Equal(NetworkFailure.RefusedRedirect, answer.Failure);
        PageAsk ask = Assert.Single(sites.Asked);
        Assert.Equal(
            ("application/csp-report", "report", "no-cors"),
            (ask.Header("Content-Type"), ask.Header("Sec-Fetch-Dest"), ask.Header("Sec-Fetch-Mode"))
        );
    }

    [Theory]
    [InlineData("http://", NetworkFailure.BadAnswer)]
    [InlineData("http://a b.example:99999/", NetworkFailure.BadAnswer)]
    [InlineData("/b\r\nLocation: /c", NetworkFailure.BadAnswer)]
    [InlineData("javascript:alert(1)", NetworkFailure.RefusedAddress)]
    [InlineData("file:///etc/passwd", NetworkFailure.RefusedAddress)]
    [InlineData("data:text/html,x", NetworkFailure.RefusedAddress)]
    [InlineData("http://wiki.example:22/", NetworkFailure.RefusedAddress)]
    public async Task A_location_that_is_not_opened_ends_the_request(string location, NetworkFailure failure)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(302, "", $"Location: {location}"));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(failure, answer.Failure);
        Assert.Single(sites.Asked);
    }

    [Theory]
    [InlineData(302, "X-A: b")]
    [InlineData(302, "Location:")]
    [InlineData(301, "Location: \r\nLocation: ")]
    [InlineData(300, "Location: /b")]
    [InlineData(304, "Location: /b")]
    [InlineData(201, "Location: /b")]
    public async Task An_answer_that_sends_nowhere_is_the_answer(int status, string header)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(status, "", header));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal((status, NetworkFailure.None), (answer.Status, answer.Failure));
    }

    [Theory]
    [InlineData("http://wiki.example/c", false)]
    [InlineData("http://other.example/b", true)]
    public async Task An_answer_says_whether_another_origin_led_to_it(string location, bool hasLeft)
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            ask =>
                ask.Target == "/a"
                    ? PageSites.Reply(302, "", $"Location: {location}")
                    : PageSites.Reply(200, "x", "Cache-Control: max-age=60")
        );
        sites.Serve("other.example", _ => PageSites.Reply(302, "", "Location: http://wiki.example/c"));

        // The second time from the cache, which has one answer for every way there.
        for (int i = 0; i < 2; i++)
        {
            using NetworkResponse answer = await sites.GetAsync("http://wiki.example/a");
            Assert.Equal(("http://wiki.example/c", 200, hasLeft), (answer.Address, answer.Status, answer.HasLeftOrigin));
            await answer.ReadAsync(10);
        }
        Assert.Single(sites.Asked, ask => ask.Target == "/c");
        using NetworkResponse direct = await sites.GetAsync("http://wiki.example/c");
        Assert.False(direct.HasLeftOrigin);
    }

    [Theory]
    [InlineData(20, NetworkFailure.None)]
    [InlineData(21, NetworkFailure.TooManyRedirects)]
    public async Task Twenty_redirects_are_followed(int redirects, NetworkFailure failure)
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            ask =>
                int.Parse(ask.Target[1..], CultureInfo.InvariantCulture) is var step && step < redirects
                    ? PageSites.Reply(302, "", $"Location: /{step + 1}")
                    : PageSites.Reply(200)
        );

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/0");

        Assert.Equal((failure, 21), (answer.Failure, sites.Asked.Count));
        Assert.Equal("http://wiki.example/20", answer.Address);
    }

    [Theory]
    [InlineData(NetworkDestination.Document, NetworkFailure.None)]
    [InlineData(NetworkDestination.Frame, NetworkFailure.RefusedInsecure)]
    [InlineData(NetworkDestination.Style, NetworkFailure.RefusedInsecure)]
    [InlineData(NetworkDestination.Fetch, NetworkFailure.RefusedInsecure)]
    public async Task A_part_of_a_secure_page_does_not_leave_https_at_a_redirect(
        NetworkDestination destination,
        NetworkFailure failure
    )
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(302, "", "Location: http://other.example/b"), tls: true);
        sites.Serve("other.example", _ => PageSites.Reply(200));
        NetworkRequest Ask(string address) =>
            new()
            {
                Address = address,
                Destination = destination,
                Initiator = PageSites.Page("https://wiki.example/"),
            };

        using NetworkResponse redirected = await sites.Network.SendAsync(Ask("https://wiki.example/a"));
        using NetworkResponse direct = await sites.Network.SendAsync(Ask("http://other.example/b"));

        Assert.Equal((failure, failure), (redirected.Failure, direct.Failure));
        Assert.Equal("http://other.example/b", redirected.Address);
        Assert.Equal(failure == NetworkFailure.None ? 2 : 0, sites.Asked.Count(ask => ask.Host == "other.example"));
    }

    [Fact]
    public async Task The_origin_the_referrer_and_the_authorization_are_cut_for_each_server()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "one.example",
            ask => PageSites.Reply(307, "", $"Location: {(ask.Target == "/a" ? "/b" : "http://two.example/c")}")
        );
        sites.Serve("two.example", _ => PageSites.Reply(307, "", "Location: http://three.example/d"));
        sites.Serve("three.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://one.example/a",
                Destination = NetworkDestination.Document,
                Initiator = PageSites.Page("http://one.example/"),
                Method = "POST",
                Headers = [new("Authorization", "Bearer x")],
                Body = "words"u8.ToArray(),
                Referrer = "http://user:secret@one.example/page?q#f",
            }
        );

        string?[][] told =
        [
            .. sites.Asked.Select(ask =>
                new[] { ask.Line, ask.Header("Origin"), ask.Header("Referer"), ask.Header("Authorization") }
            ),
        ];
        Assert.Equal(200, answer.Status);
        Assert.Equal(["POST /a", "http://one.example", "http://one.example/page?q", "Bearer x"], told[0]);
        Assert.Equal(["POST /b", "http://one.example", "http://one.example/page?q", "Bearer x"], told[1]);
        Assert.Equal(["POST /c", "http://one.example", "http://one.example/", null], told[2]);
        Assert.Equal(["POST /d", "null", "http://one.example/", null], told[3]);
    }
}
