using Darkraise.Tests.Web.Fonts;
using Darkraise.Tests.Web.Images;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

// Pages through the network itself, from servers on this computer: what the fakes of the two sides cannot show.
[Trait("Category", "Webview")]
public sealed class WebPageOverNetworkTests
{
    private const string Html = "Content-Type: text/html; charset=windows-1252";

    [Fact]
    public async Task A_page_comes_with_its_files_cookies_and_encoding_after_a_redirect()
    {
        await using var sites = new PageSites();
        sites.Serve("old.example", _ => PageSites.Reply(301, "", "Location: https://www.shop.example/start"));
        sites.Serve(
            "www.shop.example",
            ask =>
                ask.Target switch
                {
                    "/start" => PageSites.Reply(
                        200,
                        [
                            .. "<title>Caf"u8,
                            0xE9,
                            .. "</title><link rel=stylesheet href=a.css><img src=a.png><p>x<script src=a.js></script>"u8,
                        ],
                        Html,
                        "Set-Cookie: seen=1",
                        "Set-Cookie: hidden=1; HttpOnly"
                    ),
                    "/a.css" => PageSites.Reply(200, "p { width: 123px }", "Content-Type: text/css"),
                    "/a.js" => PageSites.Reply(
                        200,
                        "document.title += ` ${document.cookie} ${location.host} ${document.querySelector('p').offsetWidth}`;"
                            + "document.cookie = 'script=1';",
                        "Content-Type: text/javascript"
                    ),
                    "/a.png" => PageSites.Reply(200, WebImageStoreTests.Png(7, 5), "Content-Type: image/png"),
                    _ => PageSites.Reply(404),
                },
            tls: true
        );
        using var page = new OpenedPage(sites);

        WebLoadResult result = page.Load("http://old.example/");

        Assert.Equal((true, "https://www.shop.example/start"), (result.IsLoaded, result.Address));
        Assert.Equal("Café seen=1 www.shop.example 123", page.View.Title);
        page.RunUntil(() => page.Eval("document.querySelector('img').naturalWidth") == "7");
        Assert.All(sites.Asked.Skip(2), ask => Assert.StartsWith("seen=1; hidden=1", ask.Header("Cookie")));
        page.Load("https://www.shop.example/start");
        Assert.Equal("seen=1; hidden=1; script=1", sites.Asked.Last(ask => ask.Target == "/start").Header("Cookie"));
        Assert.Empty(page.View.Report.Items);
    }

    // A width tells of a font, so a page gets none that it may not read: of another site without its word, also by way of its own
    // server, of the local network, or of the computer.
    [Fact]
    public async Task Text_is_set_in_the_fonts_a_page_may_read_and_in_no_others()
    {
        byte[] font = TestFont.Of("a", 300).Bytes();
        using var folder = new TempFolder();
        string file = Path.Combine(folder.Path, "a.ttf");
        File.WriteAllBytes(file, font);
        string[] addresses =
        [
            "https://fonts.example/open",
            "https://fonts.example/shut",
            "https://fonts.example/other",
            "/moved",
            "https://router.example/open",
            new Uri(file).AbsoluteUri,
        ];
        string rules = string.Concat(addresses.Select((address, i) => $"@font-face{{font-family:F{i};src:url({address})}}"));
        string text = string.Concat(addresses.Select((_, i) => $"<b style='font:100px F{i}'>a</b>"));
        await using var sites = new PageSites();
        sites.Serve(
            "www.shop.example",
            ask =>
                ask.Target == "/moved" ? PageSites.Reply(302, "", "Location: https://fonts.example/shut")
                : ask.Target == "/" ? PageSites.Reply(200, $"<style>{rules}</style>{text}<script></script>", Html)
                : PageSites.Reply(404),
            tls: true
        );
        byte[] Fonts(PageAsk ask) =>
            ask.Target switch
            {
                "/open" => PageSites.Reply(200, font, "Access-Control-Allow-Origin: *", "Set-Cookie: a=1"),
                "/other" => PageSites.Reply(200, font, "Access-Control-Allow-Origin: https://other.example"),
                _ => PageSites.Reply(200, font),
            };
        sites.Serve("fonts.example", Fonts, tls: true);
        sites.Serve("router.example", Fonts, tls: true, address: "192.168.0.1");
        using var page = new OpenedPage(sites);

        page.Load("https://www.shop.example/");
        page.RunUntil(() => page.Eval("document.fonts.status") == "loaded");

        Assert.Equal(
            "loaded 30,error 100,error 100,error 100,error 100,error 100",
            page.Eval(
                "[...document.fonts].map((f, i) => f.status + ' ' + document.querySelectorAll('b')[i].getBoundingClientRect().width).join()"
            )
        );
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "router.example");
        Assert.All(
            sites.Asked.Where(ask => ask.Host == "fonts.example"),
            ask => Assert.Equal(("https://www.shop.example", ""), (ask.Header("Origin"), ask.Header("Cookie") ?? ""))
        );
    }

    [Fact]
    public async Task Scripts_read_what_other_servers_let_them_and_nothing_else()
    {
        const string Site = "Access-Control-Allow-Origin: https://www.shop.example";
        await using var sites = new PageSites();
        sites.Serve("www.shop.example", _ => PageSites.Reply(200, "<script></script>", Html, "Set-Cookie: a=1"), tls: true);
        sites.Serve(
            "api.example",
            ask =>
                ask.Target switch
                {
                    "/open" when ask.Line.StartsWith("OPTIONS", StringComparison.Ordinal) => PageSites.Reply(
                        204,
                        "",
                        Site,
                        "Access-Control-Allow-Methods: PUT",
                        "Access-Control-Allow-Headers: content-type"
                    ),
                    "/open" => PageSites.Reply(200, $"{{\"line\":\"{ask.Line}\"}}", Site, "X-Hidden: 1"),
                    "/large" => PageSites.Reply(200, new string('x', 3_000_000), Site),
                    _ => PageSites.Reply(200, "secret"),
                },
            tls: true
        );
        using var page = new OpenedPage(sites);
        page.Load("https://www.shop.example/");

        page.View.Dom!.Engine.Evaluate(
            """
            const done = [];
            const api = 'https://api.example';
            const ask = (method, url, body) => new Promise((resolve) => {
                const x = new XMLHttpRequest();
                x.open(method, url);
                x.onloadend = () => resolve(`${x.status} ${x.responseText.length}`);
                x.send(body);
            });
            (async () => {
                const put = await fetch(api + '/open', { method: 'PUT', body: '{}', headers: { 'Content-Type': 'application/json' } });
                done.push((await put.json()).line, String(put.headers.get('x-hidden')), put.type);
                done.push(await fetch(api + '/closed').catch((e) => e.message));
                const opaque = await fetch(api + '/closed', { mode: 'no-cors' });
                done.push(opaque.type, opaque.status, (await opaque.text()).length);
                done.push(await ask('POST', api + '/open', 'x'), await ask('GET', api + '/closed'), await ask('GET', api + '/large'));
                let length = 0;
                for await (const part of (await fetch(api + '/large')).body) length += part.length;
                done.push(length);
                done.push(await fetch('http://127.0.0.1/').catch((e) => e.message));
                done.end = true;
            })();
            """
        );
        page.RunUntil(() => page.Eval("done.end") == "true");

        Assert.Equal(
            "PUT /open|null|cors|Failed to fetch|opaque|0|0|200 21|0 0|200 3000000|3000000|Failed to fetch",
            page.Eval("done.join('|')")
        );
        Assert.All(sites.Asked.Skip(1), ask => Assert.Null(ask.Header("Cookie")));
        Assert.Contains(
            page.View.Report.Items,
            item => item.Message.StartsWith("A script's request to https://api.example/closed failed: ", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(sites.Asked, ask => ask.Header("Host") == "127.0.0.1");
    }

    [Fact]
    public async Task A_script_that_another_server_sent_back_to_the_page_s_own_tells_nothing_of_its_errors()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "www.shop.example",
            ask =>
                ask.Target switch
                {
                    "/own.js" => PageSites.Reply(302, "", "Location: /b.js"),
                    "/other.js" => PageSites.Reply(302, "", "Location: https://other.example/"),
                    "/b.js" => PageSites.Reply(200, "throw new Error('told')", "Content-Type: text/javascript"),
                    _ => PageSites.Reply(
                        200,
                        "<script>const log = []; onerror = message => { log.push(message) }</script>"
                            + "<script src=/own.js></script><script src=/other.js></script>",
                        Html
                    ),
                },
            tls: true
        );
        sites.Serve("other.example", _ => PageSites.Reply(302, "", "Location: https://www.shop.example/b.js"), tls: true);
        using var page = new OpenedPage(sites);
        page.Load("https://www.shop.example/");
        page.RunUntil(() => page.View.IsComplete);

        Assert.Equal("Uncaught Error: told,Script error.", page.Eval("log.join()"));
    }

    [Fact]
    public async Task A_sheet_that_another_server_sent_back_to_the_page_s_own_is_not_read_by_its_scripts()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "www.shop.example",
            ask =>
                ask.Target switch
                {
                    "/own.css" => PageSites.Reply(302, "", "Location: /b.css"),
                    "/other.css" => PageSites.Reply(302, "", "Location: https://other.example/"),
                    "/b.css" => PageSites.Reply(200, "p { color: red }", "Content-Type: text/css"),
                    _ => PageSites.Reply(
                        200,
                        "<link rel=stylesheet href=/own.css><link rel=stylesheet href=/other.css><script></script>",
                        Html
                    ),
                },
            tls: true
        );
        sites.Serve("other.example", _ => PageSites.Reply(302, "", "Location: https://www.shop.example/b.css"), tls: true);
        using var page = new OpenedPage(sites);
        page.Load("https://www.shop.example/");
        page.RunUntil(() => page.View.IsComplete);

        Assert.Equal("1", page.Eval("document.styleSheets[0].cssRules.length"));
        Assert.Equal(
            "SecurityError",
            page.Eval("(() => { try { return document.styleSheets[1].cssRules.length; } catch (e) { return e.name; } })()")
        );
    }

    [Fact]
    public async Task Modules_come_from_servers_that_let_the_page_read_them()
    {
        const string Script = "Content-Type: text/javascript";
        const string Any = "Access-Control-Allow-Origin: *";
        await using var sites = new PageSites();
        sites.Serve(
            "www.shop.example",
            ask =>
                ask.Target == "/"
                    ? PageSites.Reply(
                        200,
                        "<script>var told = []</script><script type=module src=/main.js></script>"
                            + "<script type=module src=https://cdn.example/closed.js onerror=\"told.push('closed')\"></script>"
                            + "<script type=module>import 'http://127.0.0.1/x.js'</script>",
                        Html,
                        "Set-Cookie: a=1"
                    )
                    : PageSites.Reply(200, "import u from 'https://cdn.example/latest.js'; told.push(u)", Script),
            tls: true
        );
        sites.Serve(
            "cdn.example",
            ask =>
                ask.Target switch
                {
                    "/latest.js" => PageSites.Reply(302, "", "Location: /v3/main.js", Any),
                    "/v3/main.js" => PageSites.Reply(200, "export { default } from './part.js'", Script, Any),
                    "/v3/part.js" => PageSites.Reply(200, "export default import.meta.url", Script, Any),
                    _ => PageSites.Reply(200, "told.push('never')", Script),
                },
            tls: true
        );
        using var page = new OpenedPage(sites);
        page.Load("https://www.shop.example/");
        page.RunUntil(() => page.View.IsComplete);

        Assert.Equal("https://cdn.example/v3/part.js|closed", page.Eval("told.join('|')"));
        PageAsk main = Assert.Single(sites.Asked, ask => ask.Target == "/main.js");
        PageAsk part = Assert.Single(sites.Asked, ask => ask.Target == "/v3/part.js");
        Assert.Equal(("a=1", null), (main.Header("Cookie"), main.Header("Origin")));
        Assert.Equal(
            (null, "https://www.shop.example", "cors", "script", "https://cdn.example/v3/main.js"),
            (
                part.Header("Cookie"),
                part.Header("Origin"),
                part.Header("Sec-Fetch-Mode"),
                part.Header("Sec-Fetch-Dest"),
                part.Header("Referer")
            )
        );
        Assert.DoesNotContain(sites.Asked, ask => ask.Target == "/x.js");
        Assert.Equal(2, page.View.Report.Items.Count(item => item.Message.StartsWith("Module http", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(303, 0, "GET /done")]
    [InlineData(302, 0, "GET /done")]
    [InlineData(307, 1, "POST /done")]
    public async Task A_form_is_asked_about_again_only_when_its_last_request_was_a_POST(int status, int resends, string last)
    {
        await using var sites = new PageSites();
        sites.Serve(
            "shop.example",
            ask =>
                ask.Target == "/form"
                    ? PageSites.Reply(status, "", "Location: /done")
                    : PageSites.Reply(200, "<title>Done</title>", Html)
        );
        using var page = new OpenedPage(sites);
        page.Host.AllowsResend = true;

        page.Load(
            new WebNavigation
            {
                Address = "http://shop.example/form",
                Method = "POST",
                Body = "a=1"u8.ToArray(),
                ContentType = "application/x-www-form-urlencoded",
            }
        );
        Assert.True(page.RunUntilDone(page.View.GoAsync(0)!).IsLoaded);

        Assert.Equal((resends, last), (page.Host.Resends.Count, sites.Asked.Last().Line));
    }

    [Fact]
    public async Task A_form_sent_to_an_address_that_a_kept_answer_has_is_not_answered_by_it()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "shop.example",
            ask => PageSites.Reply(200, $"<title>{ask.Method} {ask.Body}</title>", Html, "Cache-Control: max-age=600")
        );
        using var page = new OpenedPage(sites);

        page.Load("http://shop.example/cart");
        page.Load(
            new WebNavigation
            {
                Address = "http://shop.example/cart",
                Method = "POST",
                Body = "a=1"u8.ToArray(),
            }
        );
        Assert.Equal("POST a=1", page.View.Title);
        page.Load("http://shop.example/other");
        Assert.True(page.View.GoAsync(-1)!.IsCanceled);
        Assert.Equal(["http://shop.example/cart"], page.Host.Resends);
    }

    [Fact]
    public async Task A_page_of_the_internet_gets_nothing_of_the_local_network_and_says_so()
    {
        await using var sites = new PageSites();
        sites.Serve("news.example", _ => PageSites.Reply(200, "<img src=http://router.example/a.png>", Html));
        sites.Serve("router.example", _ => PageSites.Reply(200, "secret"), address: "192.168.0.1");
        using var page = new OpenedPage(sites);

        page.Load("http://news.example/");
        page.RunUntil(() => page.View.Report.Items.Count > 0);

        Assert.Equal(PageIssueKind.LocalNetwork, Assert.Single(page.View.Report.Items).Kind);
        Assert.Equal(["news.example"], sites.Asked.Select(ask => ask.Host));
    }

    [Fact]
    public async Task A_server_that_is_not_there_leaves_the_page_and_says_why()
    {
        await using var sites = new PageSites();
        sites.Serve("news.example", _ => PageSites.Reply(200, "<title>News</title>", Html));
        using var page = new OpenedPage(sites);
        page.Load("http://news.example/");

        WebLoadResult result = page.Load("http://nowhere.example/");

        Assert.Equal((false, NetworkFailure.HostNotFound), (result.IsLoaded, result.NetworkFailure));
        Assert.Equal(("News", "http://news.example/"), (page.View.Title, page.View.Address));
    }
}
