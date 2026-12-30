using System.Text;
using Darkraise.Css;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Images;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Loads from web servers, what of an answer is a page, and the ways a page asks for another one.
[Trait("Category", "Webview")]
public sealed class WebNavigationTests
{
    private const string Address = "https://site.test/dir/page.html";
    private const string Script = "<script>0</script>";

    [Fact]
    public void A_load_sends_the_navigation_and_tells_the_last_address_and_the_status()
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/form",
            _ => FakeNetwork.Answer("https://www.site.test/done?x#part", "text/html", "<title>Done</title>"u8.ToArray(), 404)
        );
        using NetworkPage page = network.Page();
        var initiator = new NetworkInitiator(WebOrigin.Of("https://a.test"), WebOrigin.Of("https://a.test"), false);

        WebLoadResult result = page.Load(
            new WebNavigation
            {
                Address = "https://site.test/form",
                Method = "POST",
                Body = "a=b"u8.ToArray(),
                ContentType = "application/x-www-form-urlencoded",
                Initiator = initiator,
                Referrer = "https://a.test/x",
                CacheMode = NetworkCacheMode.Reload,
            }
        );

        Assert.Equal(
            (true, "https://www.site.test/done?x#part", 404, NetworkFailure.None),
            (result.IsLoaded, result.Address, result.Status, result.NetworkFailure)
        );
        Assert.Equal(("Done", "https://www.site.test/done?x#part"), (page.View.Title, page.View.Address));
        NetworkRequest asked = Assert.Single(network.Requests);
        Assert.Equal(
            ("POST", NetworkDestination.Document, "https://a.test/x", NetworkCacheMode.Reload),
            (asked.Method, asked.Destination, asked.Referrer, asked.CacheMode)
        );
        Assert.Same(initiator, asked.Initiator);
        Assert.Equal([new NetworkHeader("Content-Type", "application/x-www-form-urlencoded")], asked.Headers);
        Assert.Equal("a=b", Encoding.UTF8.GetString(asked.Body!.Value.Span));
    }

    [Fact]
    public void A_request_without_an_answer_leaves_the_page_and_says_why()
    {
        using NetworkPage page = new FakeNetwork()
            .Fail("https://gone.test/", NetworkFailure.HostNotFound, "The server gone.test was not found.")
            .OpenHtml("<title>Before</title>");

        WebLoadResult result = page.Load(new WebNavigation { Address = "https://gone.test/" });

        Assert.Equal(
            (ResourceFailure.Network, NetworkFailure.HostNotFound, "The server gone.test was not found.", "https://gone.test/"),
            (result.Failure, result.NetworkFailure, result.Reason, result.Address)
        );
        Assert.Equal(("Before", Address), (page.View.Title, page.View.Address));
    }

    [Theory]
    [InlineData(204, "The server answered 204: there is no page to show.")]
    [InlineData(500, "The server answered 500.")]
    public void An_answer_with_nothing_to_show_leaves_the_page(int status, string reason)
    {
        using NetworkPage page = new FakeNetwork()
            .Give("https://site.test/none", "text/html", "", status)
            .OpenHtml("<title>Before</title>");

        WebLoadResult result = page.Load(new WebNavigation { Address = "https://site.test/none" });

        Assert.Equal(
            (ResourceFailure.Network, NetworkFailure.None, status, reason),
            (result.Failure, result.NetworkFailure, result.Status, result.Reason)
        );
        Assert.Equal("Before", page.View.Title);
    }

    [Theory]
    [InlineData("text/plain", "a <b>\r\n\tc")]
    [InlineData("application/json", "{\"a\": \"<b>\"}")]
    [InlineData("application/ld+json", "[1]")]
    [InlineData("text/javascript", "let a = 1 < 2;")]
    [InlineData("text/css", "a > b {}")]
    [InlineData("application/xml", "<a><b/></a>")]
    [InlineData("application/rss+xml", "<rss/>")]
    public void Text_of_any_kind_is_shown_as_it_is_written(string type, string text)
    {
        FakeNetwork network = new FakeNetwork().Give(Address, type, text);
        using NetworkPage page = network.Open(Address);

        Assert.Equal(text.Replace("\r\n", "\n", StringComparison.Ordinal), WebInteraction.Element(page.View, "pre").InnerText);
        Assert.Equal("pre-wrap", WebInteraction.Computed(page.View, "pre", "white-space"));
    }

    [Fact]
    public void An_image_is_shown_alone_and_asked_for_once()
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/a/dot.png?x",
            "image/png",
            WebImageStoreTests.Png(30, 20)
        );
        using NetworkPage page = network.Open("https://site.test/a/dot.png?x");
        page.Host.RunUntilIdle();
        page.View.Update();

        Assert.Equal("dot.png (30×20)", page.View.Title);
        Assert.Equal((30f, 20f), (WebInteraction.Box(page.View, "img").Width, WebInteraction.Box(page.View, "img").Height));
        Assert.Equal(WebImageState.Shown, page.View.Images!.StateOf(Assert.Single(page.View.Frame!.Items.OfType<ImageItem>())));
        Assert.Single(network.Requests);
    }

    [Theory]
    [InlineData("application/zip", "")]
    [InlineData("text/csv", "")]
    [InlineData("image/tiff", "")]
    [InlineData("text/html", "attachment; filename=x.html")]
    [InlineData("text/html", "ATTACHMENT")]
    public async Task A_file_to_save_is_given_to_the_host_unread(string type, string disposition)
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            type,
            "content",
            headers: disposition.Length == 0 ? [] : [("Content-Disposition", disposition)]
        );
        using NetworkPage page = network.OpenHtml("<title>Before</title>");

        WebLoadResult result = page.Load(new WebNavigation { Address = "https://site.test/file" });

        Assert.Equal((ResourceFailure.Download, 200, "Before"), (result.Failure, result.Status, page.View.Title));
        using NetworkResponse file = result.Download!;
        NetworkContent content = await file.ReadAsync(100);
        Assert.Equal("content", Encoding.UTF8.GetString(content.Bytes.Span));
    }

    [Theory]
    [InlineData(null, "  <!doctype html><title>T</title>", "T")]
    [InlineData(null, "<p>x", "")]
    [InlineData(null, "just <b>text", null)]
    [InlineData("text/plain", "<title>T</title>", null)]
    public void An_untyped_answer_is_what_it_looks_like_and_text_stays_text(string? type, string body, string? title)
    {
        using NetworkPage page = new FakeNetwork().Give(Address, type, body).Open(Address);

        Assert.Equal(title is null, page.View.Document!.QuerySelector("pre") is not null);
        Assert.Equal(title ?? "", page.View.Title);
    }

    [Theory]
    [InlineData(null, "nosniff", "<!doctype html><script>document.title = 'run'</script>")]
    [InlineData(null, "NoSniff, x", "\u0001<html>")]
    [InlineData("text/plain", "nosniff, x", "\u0001<html>")]
    public void An_answer_whose_type_may_not_be_guessed_is_text(string? type, string options, string body)
    {
        using NetworkPage page = new FakeNetwork()
            .Give(Address, type, body, headers: ("X-Content-Type-Options", options))
            .Open(Address);

        Assert.Equal(body, WebInteraction.Element(page.View, "pre").InnerText);
        Assert.Equal("", page.View.Title);
    }

    [Theory]
    [InlineData("application/unknown")]
    [InlineData("unknown/unknown")]
    public void A_type_that_says_nothing_and_may_not_be_guessed_is_a_file(string type)
    {
        using NetworkPage page = new FakeNetwork()
            .Give(Address, type, "<html><title>T</title>", headers: ("X-Content-Type-Options", "nosniff"))
            .Page();

        WebLoadResult result = page.Load(new WebNavigation { Address = Address });

        Assert.Equal(ResourceFailure.Download, result.Failure);
        result.Download!.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("text/plain")]
    public async Task Bytes_that_are_no_text_are_a_file_with_all_of_them(string? type)
    {
        byte[] bytes = [.. Enumerable.Range(0, 5000).Select(i => (byte)i)];
        using NetworkPage page = new FakeNetwork().Give(Address, type, bytes).Page();

        WebLoadResult result = page.Load(new WebNavigation { Address = Address });

        using NetworkResponse file = result.Download!;
        Assert.Equal(bytes, (await file.ReadAsync(10_000)).Bytes.ToArray());
    }

    [Theory]
    [InlineData("windows-1252", "<title>\u00e9</title>", "windows-1252", "windows-1252")]
    [InlineData(null, "<meta charset=windows-1251><title>\u0416</title>", "windows-1251", "windows-1251")]
    [InlineData("shift_jis", "<meta charset=utf-8><title>\u3042</title>", "shift_jis", "Shift_JIS")]
    [InlineData("nonsense", "<title>\u00e9</title>", "utf-8", "UTF-8")]
    [InlineData("iso-8859-1", "\ufeff<title>\u20ac</title>", "utf-8", "UTF-8")]
    public void The_servers_encoding_counts_then_the_documents(string? charset, string html, string written, string named)
    {
        byte[] bytes = (CodePagesEncodingProvider.Instance.GetEncoding(written) ?? Encoding.GetEncoding(written)).GetBytes(html);
        FakeNetwork network = new FakeNetwork()
            .Give(
                Address,
                "text/html",
                [.. bytes, .. "<link rel=stylesheet href=s.css><p><script src=s.js></script>"u8],
                charset: charset
            )
            .Give("https://site.test/dir/s.css", "text/css", "p::before { content: '\u00e9' }", charset: "utf-8")
            .Give("https://site.test/dir/s.js", "text/javascript", "window.a = '\u00e9'", charset: "utf-8");
        using NetworkPage page = network.Open(Address);

        Assert.Equal(html[(html.IndexOf("<title>", StringComparison.Ordinal) + 7)..^8], page.View.Title);
        Assert.Equal((named, "\u00e9"), (page.Eval("document.characterSet"), page.Eval("a")));
        Assert.Equal("\"\u00e9\"", page.Eval("getComputedStyle(document.querySelector('p'), '::before').content"));
    }

    [Fact]
    public void Without_a_network_a_web_address_is_not_loaded()
    {
        using WebPage page = WebPage.Create(WebPages.Options(), new ManualWebHost());

        Task<WebLoadResult> load = page.LoadAsync(new WebNavigation { Address = Address });

        Assert.Equal((ResourceFailure.Network, "Network access is off."), (load.Result.Failure, load.Result.Reason));
    }

    [Theory]
    [InlineData("ftp://site.test/x", "The ftp: scheme is not supported.")]
    [InlineData("https://", "The address is not valid.")]
    [InlineData("file://server/share/x.html", "A file on another computer (file://host/) is not read.")]
    public void An_address_of_no_page_is_refused(string address, string reason)
    {
        using NetworkPage page = new FakeNetwork().Page();

        WebLoadResult result = page.Load(new WebNavigation { Address = address });

        Assert.Equal((ResourceFailure.Refused, reason), (result.Failure, result.Reason));
    }

    [Fact]
    public void A_web_page_leads_to_no_local_file()
    {
        using var folder = new TempFolder();
        string path = folder.Write("secret.html", "x");
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a href='file://{path}'>x</a>");

        WebInteraction.Click(page.View, "a");
        WebLoadResult result = page.Load(
            new WebNavigation
            {
                Address = path,
                Initiator = new NetworkInitiator(WebOrigin.Of(Address), WebOrigin.Of(Address), false),
            }
        );

        Assert.Empty(page.Asked);
        Assert.Contains(page.Issues, issue => issue.Kind == PageIssueKind.File);
        Assert.Equal(ResourceFailure.Refused, result.Failure);
    }

    [Fact]
    public void A_later_load_and_the_token_end_a_request()
    {
        FakeNetwork network = new FakeNetwork().Hold("https://site.test/slow").Html(Address, "<title>T</title>");
        using NetworkPage page = network.Page();
        Task<WebLoadResult> first = page.View.LoadAsync(new WebNavigation { Address = "https://site.test/slow" });
        page.Host.RunUntilIdle();
        using var stop = new CancellationTokenSource();

        page.Load(new WebNavigation { Address = Address });
        Task<WebLoadResult> last = page.View.LoadAsync(new WebNavigation { Address = "https://site.test/slow" }, stop.Token);
        page.Host.RunUntilIdle();
        stop.Cancel();
        SpinWait.SpinUntil(() => page.Host.PendingCount > 0, 10_000);
        page.Host.RunUntilIdle();

        Assert.True(first.IsCanceled && last.IsCanceled);
        Assert.All(network.Tokens.Where((_, i) => i != 1), token => Assert.True(token.IsCancellationRequested));
        Assert.Equal("T", page.View.Title);
    }

    [Fact]
    public void A_fragment_scrolls_and_makes_the_target_also_what_a_script_adds()
    {
        const string Tall = "<div style='height: 2000px'></div>";
        FakeNetwork network = new FakeNetwork()
            .Html(Address, $"{Tall}<p id=a>x{Tall}")
            .Html(
                "https://site.test/b",
                $"{Tall}<script>document.body.append(Object.assign(document.createElement('p'), {{ id: 'b' }}))</script>"
            );
        using NetworkPage page = network.Open(Address + "#a");
        float top = page.View.Layout!.ScrollY;

        page.Load(new WebNavigation { Address = Address + "#top" });
        Assert.Equal((true, 0f), (top > 1900, page.View.Layout!.ScrollY));
        Assert.Single(network.Requests);
        page.Load(new WebNavigation { Address = "https://site.test/b#b" });
        Assert.True(page.View.Layout!.ScrollY > 1000);
    }

    [Theory]
    [InlineData("<a href='next?a b#c'>x</a>", "https://site.test/dir/next?a%20b#c", false, Address)]
    [InlineData("<a href='next' target=_blank>x</a>", "https://site.test/dir/next", true, Address)]
    [InlineData("<a href='next' target=_blank rel='noopener NoReferrer'>x</a>", "https://site.test/dir/next", true, null)]
    [InlineData("<a href='next' target=_top rel=noreferrer>x</a>", "https://site.test/dir/next", false, null)]
    [InlineData("<base target=other><a href='next'>x</a>", "https://site.test/dir/next", true, Address)]
    [InlineData("<a href=''>x</a>", Address, false, Address)]
    public void A_link_asks_the_host_for_its_page(string markup, string address, bool newWindow, string? referrer)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(markup);

        WebInteraction.Click(page.View, "a");

        Assert.Equal((address, referrer), (page.Next.Address, page.Next.Referrer));
        Assert.Equal((newWindow, address), (page.Asked[0].NewWindow, page.Asked[0].Location));
        Assert.Equal((address == Address, "GET"), (page.Next.ReplacesEntry, page.Next.Method));
    }

    [Fact]
    public void A_link_of_another_scheme_is_the_hosts_and_no_load()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<a href='mailto:a@b.test'>x</a>");

        WebInteraction.Click(page.View, "a");

        WebNavigationEventArgs asked = Assert.Single(page.Asked);
        Assert.Equal(("mailto:a@b.test", null), (asked.Location, asked.Navigation));
    }

    [Fact]
    public void A_fragment_of_the_page_is_no_navigation()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a href='{Address}#x%20y'>x</a>{Script}");

        WebInteraction.Click(page.View, "a");

        Assert.Empty(page.Asked);
        Assert.Equal("#x%20y", page.Eval("location.hash"));
    }

    [Theory]
    [InlineData("location = 'next'", true)]
    [InlineData("onload = () => setTimeout(() => location = 'next', 10)", false)]
    [InlineData("onload = () => setTimeout(() => location.replace('next'), 10)", true)]
    public void A_script_leaves_the_page_without_the_users_doing(string script, bool replaces)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<script>{script}</script>");
        page.Settle();
        page.Advance(20);

        Assert.Equal(("https://site.test/dir/next", replaces), (page.Next.Address, page.Next.ReplacesEntry));
    }

    [Fact]
    public void A_script_opens_no_window_without_the_users_doing()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a id=a target=_blank href=next>x</a>{Script}");
        page.Settle();

        page.Run("a.click(); open('next')");

        Assert.Empty(page.Asked);
        Assert.Equal(2, page.Issues.Count(issue => issue.Kind == PageIssueKind.Script));
    }

    [Fact]
    public void A_reload_asks_the_server_whether_the_page_still_holds()
    {
        using NetworkPage page = new FakeNetwork().Html(Address, Script).Page();
        page.Load(new WebNavigation { Address = Address + "#a", Referrer = "https://a.test/x" });

        page.Run("location.reload()");

        Assert.Equal(
            (Address + "#a", NetworkCacheMode.Revalidate, true, "https://a.test/"),
            (page.Next.Address, page.Next.CacheMode, page.Next.ReplacesEntry, page.Next.Referrer)
        );
    }

    [Theory]
    [InlineData("0; url=next", 0, "https://site.test/dir/next")]
    [InlineData("2;URL='next?a;b' x", 2, "https://site.test/dir/next?a;b")]
    [InlineData("1.5,next", 1, "https://site.test/dir/next")]
    [InlineData("3", 3, Address)]
    public void A_refresh_leads_on_when_it_is_due(string content, int seconds, string address)
    {
        FakeNetwork network = new FakeNetwork().Html(Address, $"<meta http-equiv=Refresh content=\"{content}\">");
        using NetworkPage page = network.Page();
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();

        Assert.Equal(TimeSpan.FromSeconds(seconds), page.View.NextWake);
        Assert.Empty(page.Asked);
        page.Advance(seconds * 1000);

        Assert.True(load.Result.IsLoaded);
        // Who had the time to read the page can go back to it.
        Assert.Equal((address, seconds <= 1 || address == Address), (page.Next.Address, page.Next.ReplacesEntry));
        Assert.Null(page.View.NextWake);
    }

    [Theory]
    [InlineData("")]
    [InlineData("x")]
    [InlineData("5x")]
    [InlineData("0; url=javascript:alert(1)")]
    public void Any_other_refresh_leads_nowhere(string content)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<meta http-equiv=refresh content='{content}'>");

        Assert.Null(page.View.NextWake);
    }

    [Theory]
    [InlineData("<a id=l href=/file.html download='my file.html'>", "my file.html")]
    [InlineData("<a id=l href=/file.html target=_blank download>", "file.html")]
    [InlineData("<a id=l href='#here' download=a.txt>", "a.txt")]
    public void A_link_can_give_a_file_of_its_site_to_save(string link, string name)
    {
        FakeNetwork network = new FakeNetwork().Html("https://site.test/file.html", "<title>Not shown</title>");
        using NetworkPage page = network.OpenHtml($"<title>Shown</title>{link}x</a>{Script}");
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.Eval("l.click()");
        Assert.False(Assert.Single(page.Asked).NewWindow);
        WebLoadResult result = page.Follow();
        Assert.Equal((ResourceFailure.Download, name), (result.Failure, result.DownloadName));
        result.Download!.Dispose();
        Assert.Equal(("Shown", 1), (page.View.Title, page.View.History.Count));
    }

    [Fact]
    public void A_file_to_save_that_is_not_there_is_no_place_in_the_history()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a id=l href=/gone download>x</a>{Script}");
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.Eval("l.click()");
        WebLoadResult result = page.Follow();
        Assert.Equal((false, 404), (result.IsLoaded, result.Status));
        Assert.Null(result.Download);
        Assert.Single(page.View.History);
    }

    [Fact]
    public void A_file_of_another_origin_is_not_forced_to_be_saved()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<a id=l href=https://b.test/x download=a.txt>x</a>{Script}");
        page.Eval("l.click()");
        Assert.Null(page.Next.DownloadName);
    }

    [Fact]
    public void A_refresh_that_a_script_puts_there_counts()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml($"<p>Text{Script}");
        page.Run(
            """
            for (const url of ['/one', '/two']) {
                const meta = document.createElement('meta');
                meta.setAttribute('http-equiv', 'refresh'); meta.setAttribute('content', '1;url=' + url);
                document.head.append(meta);
            }
            """
        );
        page.Host.Advance(TimeSpan.FromSeconds(1));
        page.View.Update();
        Assert.Equal("https://site.test/one", page.Next.Address);
    }
}
