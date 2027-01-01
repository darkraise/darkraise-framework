using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class HttpPageNetworkHeaderTests
{
    [Theory]
    [InlineData("Content-Length: 30", NetworkFailure.BadAnswer)]
    [InlineData("Content-Length: 1", NetworkFailure.BadAnswer)]
    [InlineData("Content-Length: 3", NetworkFailure.None)]
    public async Task An_answer_with_two_lengths_is_not_read(string second, NetworkFailure failure)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200, "abc", second));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        Assert.Equal(failure, answer.Failure);
    }

    [Fact]
    public async Task A_server_is_told_who_asks_and_for_what()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200), tls: true);

        using NetworkResponse answer = await sites.GetAsync("https://wiki.example/a");

        Assert.Equal(
            """
            GET /a HTTP/1.1
            Host: wiki.example
            User-Agent: Mozilla/5.0 (compatible; Darkraise)
            Accept-Language: en-US,en;q=0.9
            Accept: text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8
            Sec-Fetch-Dest: document
            Sec-Fetch-Mode: navigate
            Sec-Fetch-Site: none
            Accept-Encoding: gzip, deflate, br
            """.ReplaceLineEndings("\r\n"),
            sites.Asked.Single().Head.TrimEnd()
        );
    }

    [Fact]
    public async Task The_settings_decide_the_languages_the_name_and_the_wish_not_to_be_tracked()
    {
        await using var sites = new PageSites();
        sites.Options.UserAgent = "Other/1";
        sites.Options.Languages = ["vi", "de-DE", "en"];
        sites.Options.SendsDoNotTrack = true;
        sites.Serve("wiki.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.GetAsync("http://wiki.example/");

        PageAsk ask = sites.Asked.Single();
        Assert.Equal(
            ("Other/1", "vi,de-DE;q=0.9,en;q=0.8", "1"),
            (ask.Header("User-Agent"), ask.Header("Accept-Language"), ask.Header("DNT"))
        );
        Assert.Null(ask.Header("Sec-Fetch-Dest"));
        Assert.Equal("Other/1", sites.Network.UserAgent);
    }

    [Theory]
    [InlineData(NetworkDestination.Style, "https://wiki.example/", "style", "no-cors", "same-origin", null)]
    [InlineData(NetworkDestination.Script, "https://wiki.example:8443/", "script", "no-cors", "same-site", null)]
    [InlineData(NetworkDestination.Script, "https://www.wiki.example/", "script", "no-cors", "same-site", null)]
    [InlineData(NetworkDestination.Image, "https://other.example/", "image", "no-cors", "cross-site", null)]
    [InlineData(NetworkDestination.Frame, "https://other.example/", "iframe", "navigate", "cross-site", null)]
    [InlineData(NetworkDestination.Fetch, "https://wiki.example/", "empty", "cors", "same-origin", null)]
    [InlineData(NetworkDestination.Fetch, "https://other.example/", "empty", "cors", "cross-site", "https://other.example")]
    [InlineData(NetworkDestination.Script, "https://other.example/", "script", "cors", "cross-site", "https://other.example")]
    public async Task The_page_that_asks_is_told_by_its_relation_to_the_server(
        NetworkDestination destination,
        string page,
        string name,
        string mode,
        string relation,
        string? origin
    )
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200), tls: true);

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "https://wiki.example/",
                Destination = destination,
                Mode = mode == "cors" ? NetworkMode.Cors : NetworkMode.NoCors,
                Initiator = PageSites.Page(page),
            }
        );

        PageAsk ask = sites.Asked.Single();
        Assert.Equal(
            (name, mode, relation, origin),
            (ask.Header("Sec-Fetch-Dest"), ask.Header("Sec-Fetch-Mode"), ask.Header("Sec-Fetch-Site"), ask.Header("Origin"))
        );
    }

    [Theory]
    [InlineData("https://wiki.example/a?b#c", "https://wiki.example", "https://wiki.example/a?b")]
    [InlineData("https://other.example/a?b", "https://wiki.example", "https://other.example/")]
    [InlineData("http://wiki.example/a", "https://wiki.example", "http://wiki.example/")]
    [InlineData("https://wiki.example/a", "http://plain.example", null)]
    [InlineData("http://plain.example/a", "http://plain.example", "http://plain.example/a")]
    [InlineData("file:///home/me/secret.html", "http://plain.example", null)]
    [InlineData("no address", "http://plain.example", null)]
    public async Task A_referrer_is_cut_for_the_server_that_reads_it(string referrer, string server, string? told)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200), tls: true);
        sites.Serve("plain.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = $"{server}/x",
                Destination = NetworkDestination.Document,
                Initiator = PageSites.Page(referrer),
                Referrer = referrer,
            }
        );

        Assert.Equal(told, sites.Asked.Single().Header("Referer"));
    }

    [Theory]
    [InlineData("http://wiki.example/", "http://wiki.example")]
    [InlineData("http://other.example/", "http://other.example")]
    [InlineData("https://wiki.example/", "null")]
    [InlineData("file:///page.html", "null")]
    public async Task A_form_names_the_origin_of_its_page(string page, string origin)
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/",
                Destination = NetworkDestination.Document,
                Initiator = PageSites.Page(page),
                Method = "POST",
            }
        );

        PageAsk ask = sites.Asked.Single();
        Assert.Equal((origin, "0"), (ask.Header("Origin"), ask.Header("Content-Length")));
    }

    [Fact]
    public async Task What_a_page_may_not_say_is_left_out()
    {
        await using var sites = new PageSites();
        sites.Serve("wiki.example", _ => PageSites.Reply(200));

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/",
                Destination = NetworkDestination.Fetch,
                Headers =
                [
                    new("Host", "evil.example"),
                    new("cookie", "a=b"),
                    new("Transfer-Encoding", "chunked"),
                    new("Content-Length", "9"),
                    new("Connection", "close"),
                    new("Proxy-Authorization", "x"),
                    new("sec-fetch-site", "none"),
                    new("X-HTTP-Method-Override", "GET, trace"),
                    new("X-Line", "a\r\nX-Evil: 1"),
                    new("X-Nul", "a\0b"),
                    new("X-Wide", "\u4e00"),
                    new("X-Evil: 1\r\nX-B", "a"),
                    new("", "a"),
                    new("Accept", "application/json"),
                    new("X-Method-Override", "PATCH"),
                    new("X-Mine", " \u00fc\r\n"),
                ],
            }
        );

        Assert.Equal(
            """
            GET / HTTP/1.1
            Host: wiki.example
            User-Agent: Mozilla/5.0 (compatible; Darkraise)
            Accept-Language: en-US,en;q=0.9
            Accept: application/json
            X-Method-Override: PATCH
            X-Mine: ü
            Accept-Encoding: gzip, deflate, br
            """.ReplaceLineEndings("\r\n"),
            sites.Asked.Single().Head.TrimEnd()
        );
    }

    [Fact]
    public async Task More_headers_than_a_page_needs_are_not_sent()
    {
        await using var sites = new PageSites();

        using NetworkResponse answer = await sites.Network.SendAsync(
            new NetworkRequest
            {
                Address = "http://wiki.example/",
                Destination = NetworkDestination.Fetch,
                Headers = [.. Enumerable.Range(0, 201).Select(i => new NetworkHeader($"X-{i}", "a"))],
            }
        );

        Assert.Equal(NetworkFailure.TooLarge, answer.Failure);
        Assert.Empty(sites.Dialed);
    }
}
