using System.Text.RegularExpressions;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// What a frame may do beyond its own box, one power of a page after another.
[Trait("Category", "Webview")]
public sealed class WebPageFrameSecurityTests
{
    private const string Fill = "style='position:absolute;inset:0'";

    private readonly FakeNetwork _network = new();

    private static void HasRefused(NetworkPage page, string why) =>
        Assert.Contains(page.Issues, issue => issue.Message.Contains(why, StringComparison.Ordinal));

    [Theory]
    [InlineData("default-src * 'unsafe-inline'", "ran", "https://other.test", "k=v")]
    [InlineData("sandbox", "", "opaque", "")]
    [InlineData("SANDBOX allow-scripts; sandbox allow-same-origin", "ran", "null", "")]
    [InlineData("sandbox allow-scripts allow-same-origin", "ran", "https://other.test", "k=v")]
    [InlineData("sandbox allow-scripts allow-same-origin, sandbox allow-scripts", "ran", "null", "")]
    public void A_server_puts_its_page_in_a_sandbox_in_a_frame_and_in_the_window(
        string policy,
        string ran,
        string origin,
        string cookies
    )
    {
        const string Html = "<!doctype html><script>console.log('ran')</script>";
        _network.Cookies = "k=v";
        _network.Give(FrameSites.Other, "text/html", Html, headers: ("Content-Security-Policy", policy));
        using NetworkPage around = _network.OpenTop($"<iframe src='{FrameSites.Other}'></iframe>");
        using NetworkPage window = _network.Open(FrameSites.Other);
        window.Rest();

        foreach ((NetworkPage page, WebPage shown) in new[] { (around, around.Frame()), (window, window.View) })
        {
            Assert.Equal(ran.Length == 0 ? [] : [ran], page.Log);
            Assert.Equal(ran.Length == 0, shown.Dom is null);
            if (shown.Dom is null)
                continue;
            Assert.Equal(origin, shown.Eval("origin"));
            Assert.Equal(cookies, shown.Eval("(() => { try { return document.cookie } catch { return '' } })()"));
        }
        // What it says holds for its own answer: another page in its place has all that the window has.
        window.Load(new WebNavigation { Address = FrameSites.Top });
        window.Rest();
        Assert.Equal("https://site.test", window.Eval("origin"));
    }

    [Theory]
    [InlineData("top.location = 'https://evil.test/'")]
    [InlineData("top.location.href = 'https://evil.test/'")]
    [InlineData("parent.location.replace('https://evil.test/')")]
    [InlineData("window.open('https://evil.test/', '_top')")]
    [InlineData("window.open('https://evil.test/', '_blank')")]
    [InlineData(
        "a = document.createElement('a'); a.href = 'https://evil.test/'; a.target = '_top'; document.body.append(a); a.click()"
    )]
    [InlineData(
        "a = document.createElement('a'); a.href = 'https://evil.test/'; a.target = '_blank'; document.body.append(a); a.click()"
    )]
    [InlineData("a = document.createElement('a'); a.href = 'mailto:a@b.test'; document.body.append(a); a.click()")]
    [InlineData("location = 'mailto:a@b.test'")]
    [InlineData(
        "a = document.createElement('a'); a.href = 'https://other.test/evil'; a.download = 'x.exe'; document.body.append(a); a.click()"
    )]
    [InlineData("document.body.innerHTML = '<form id=q action=https://evil.test/ target=_top></form>'; q.submit()")]
    [InlineData("document.body.innerHTML = '<form id=q action=https://evil.test/ target=_blank></form>'; q.submit()")]
    public void Without_the_users_act_a_frame_stays_in_its_box(string script)
    {
        string button = $"<button onclick=\"{script}\" {Fill}>B</button>";
        using (NetworkPage page = _network.OpenFrame(button))
        {
            page.Frame().Dom!.Engine.Evaluate(script);
            page.Rest();
            Assert.Empty(page.Asked);
            Assert.DoesNotContain(_network.Asked, address => address.Contains("evil", StringComparison.Ordinal));
            Assert.Contains(page.Issues, issue => Regex.IsMatch(issue.Message, "refused|A file was not saved"));
        }

        using NetworkPage clicked = _network.OpenFrame(button);
        clicked.ClickIn();
        Assert.Matches("^(mailto:|https://evil.test/|https://other.test/evil)", Assert.Single(clicked.Asked).Location);
        Assert.DoesNotContain(_network.Asked, address => address.Contains("evil", StringComparison.Ordinal));
    }

    [Fact]
    public void An_act_on_the_page_is_none_in_its_frame()
    {
        using NetworkPage page = _network.OpenFrame("<script>onmessage = () => top.location = 'https://evil.test/'</script>");

        WebInteraction.Click(page.View, (700, 500));
        page.Run("f.contentWindow.postMessage(1, '*')");
        page.Rest();

        Assert.Empty(page.Asked);
        HasRefused(page, "no click or key press in the frame led to it");
    }

    [Fact]
    public void One_act_does_one_thing_in_the_whole_window()
    {
        using NetworkPage page = _network.OpenFrame(
            $"<button {Fill} onclick=\"window.open('https://a.test/'); parent.postMessage(1, '*')\">B</button>"
        );
        page.Run("onmessage = () => open('https://b.test/')");

        page.ClickIn();

        Assert.Equal("https://a.test/", Assert.Single(page.Asked).Location);
    }

    [Theory]
    [InlineData("", "", "")]
    [InlineData("sandbox", "", "opaque")]
    [InlineData("sandbox='allow-scripts'", "ran", "null")]
    [InlineData("sandbox='allow-scripts allow-same-origin'", "ran", "https://site.test")]
    public void A_sandbox_takes_scripts_and_origin(string attributes, string ran, string origin)
    {
        using NetworkPage page = _network.OpenFrame("<script>console.log('ran')</script>", FrameSites.Own, attributes);

        if (attributes.Length > 0)
            Assert.Equal(ran.Length == 0 ? [] : [ran], page.Log);
        if (page.Frame().Dom is not null && attributes.Length > 0)
            Assert.Equal(origin, page.Frame().Eval("origin"));
    }

    [Theory]
    [InlineData("top.location = 'https://evil.test/'", "allow-top-navigation-by-user-activation")]
    [InlineData("window.open('https://evil.test/')", "allow-popups")]
    [InlineData("location = 'mailto:a@b.test'", "allow-top-navigation-to-custom-protocols")]
    [InlineData(
        "a = document.createElement('a'); a.href = 'https://other.test/evil'; a.download = 'x'; document.body.append(a); a.click()",
        "allow-downloads"
    )]
    public void A_sandbox_refuses_also_what_the_user_does(string script, string token)
    {
        string button = $"<button {Fill} onclick=\"{script}\">B</button>";
        using (NetworkPage page = _network.OpenFrame(button, attributes: "sandbox='allow-scripts'"))
        {
            page.ClickIn();
            Assert.Empty(page.Asked);
            HasRefused(page, "the page is in a sandbox that does not allow it");
        }

        using NetworkPage free = _network.OpenFrame(button, attributes: $"sandbox='allow-scripts {token}'");
        free.ClickIn();
        Assert.Single(free.Asked);
    }

    [Fact]
    public void A_sandbox_refuses_forms()
    {
        const string html = "<form id=q action=https://other.test/b.html><input name=a value=1></form>";
        using NetworkPage page = _network.OpenFrame(html, attributes: "sandbox='allow-scripts'");
        page.Frame().Dom!.Engine.Evaluate("q.submit()");
        page.Rest();
        Assert.Equal(2, _network.Requests.Count);

        using NetworkPage free = _network.OpenFrame(html, attributes: "sandbox='allow-scripts allow-forms'");
        free.Frame().Dom!.Engine.Evaluate("q.submit()");
        free.Rest();
        Assert.Equal("https://other.test/b.html?a=1", _network.Asked.Last());
    }

    [Fact]
    public void What_a_sandbox_opens_is_in_the_sandbox()
    {
        string button = $"<button {Fill} onclick=\"window.open('https://b.test/')\">B</button>";
        using NetworkPage page = _network.OpenFrame(button, attributes: "sandbox='allow-scripts allow-popups'");
        page.ClickIn();
        _network.Html("https://b.test/", "<script>console.log(origin)</script>");
        using NetworkPage opened = _network.Page();
        opened.Load(page.Next);
        Assert.Equal(["null"], opened.Log);

        using NetworkPage free = _network.OpenFrame(
            button,
            attributes: "sandbox='allow-scripts allow-popups allow-popups-to-escape-sandbox'"
        );
        free.ClickIn();
        using NetworkPage escaped = _network.Page();
        escaped.Load(free.Next);
        Assert.Equal(["https://b.test"], escaped.Log);
    }

    [Theory]
    [InlineData("location.reload()")]
    [InlineData("location.replace(location.href)")]
    [InlineData("location.href = '?again'")]
    [InlineData("history.go(0)")]
    [InlineData("document.head.innerHTML = '<meta http-equiv=refresh content=0>'")]
    public void A_frame_that_is_loaded_again_stays_in_its_sandbox(string script)
    {
        _network.Cookies = "k=v";
        _network.Html(FrameSites.Own + "?again", "<script></script>");
        using NetworkPage page = _network.OpenFrame("", FrameSites.Own, "sandbox='allow-scripts'");

        for (int i = 1; i <= 3; i++)
        {
            Assert.Equal("null", page.Frame().Eval("origin"));
            Assert.Equal("SecurityError", page.Frame().Throws("localStorage"));
            page.Frame().Dom!.Engine.Evaluate(script);
            page.Rest();
        }

        Assert.Equal(5, _network.Requests.Count);
        Assert.Equal("null", page.Frame().Eval("origin"));
        Assert.Empty(page.Asked);
    }

    [Fact]
    public void A_frame_that_the_page_loads_again_has_what_its_sandbox_allows_now()
    {
        using NetworkPage page = _network.OpenFrame("", FrameSites.Own, "sandbox='allow-scripts allow-same-origin'");
        Assert.Equal("https://site.test", page.Frame().Eval("origin"));

        page.Run("f.setAttribute('sandbox', 'allow-scripts')");
        page.Frame().Dom!.Engine.Evaluate("location.reload()");
        page.Rest();

        Assert.Equal("null", page.Frame().Eval("origin"));
    }

    [Theory]
    [InlineData("location.href = 'https://c.test/'")]
    [InlineData("location.replace('https://c.test/')")]
    [InlineData("location.reload()")]
    [InlineData("a = document.createElement('a'); a.href = 'https://c.test/'; document.body.append(a); a.click()")]
    [InlineData("document.head.innerHTML = '<meta http-equiv=refresh content=0;url=https://c.test/>'")]
    [InlineData("f = document.body.appendChild(document.createElement('iframe')); f.src = 'https://lead.test/'")]
    public void A_window_that_a_sandbox_opened_stays_in_it_until_the_user_goes_elsewhere(string script)
    {
        string button = $"<button {Fill} onclick=\"window.open('https://b.test/')\">B</button>";
        using NetworkPage page = _network.OpenFrame(
            button,
            attributes: "sandbox='allow-scripts allow-popups allow-top-navigation'"
        );
        page.ClickIn();
        _network
            .Html("https://b.test/", "<body><script>console.log('b ' + origin)</script>")
            .Html("https://c.test/", "<body><script>console.log('c ' + origin)</script>")
            .Html("https://lead.test/", $"<button {Fill} onclick=\"top.location = 'https://c.test/'\">B</button>");
        using NetworkPage opened = _network.Page();
        opened.Load(page.Next);
        opened.Rest();

        opened.Run(script);
        opened.Rest();
        if (opened.Asked.Count == 0)
        {
            WebInteraction.Click(opened.View, (20, 20));
            opened.Rest();
        }
        opened.Follow();
        opened.Rest();

        Assert.Equal(["b null", script.Contains("reload") ? "b null" : "c null"], opened.Log);
        opened.Log.Clear();

        opened.Go(0);
        Assert.EndsWith("null", Assert.Single(opened.Log));
        opened.Log.Clear();

        opened.Load(new WebNavigation { Address = "https://c.test/?x" });
        opened.Load(new WebNavigation { Address = "https://c.test/" });
        Assert.Equal(["c https://c.test"], opened.Log);
        opened.Log.Clear();
        opened.Go(-2);
        Assert.EndsWith("null", Assert.Single(opened.Log));
    }

    [Fact]
    public void A_frame_within_a_sandbox_has_no_more_than_the_sandbox()
    {
        _network.Html("https://deep.test/", "<script>console.log('deep')</script>");
        using NetworkPage page = _network.OpenFrame(
            "<iframe src=https://deep.test/ sandbox='allow-scripts'></iframe>",
            attributes: "sandbox"
        );

        Assert.Equal("https://deep.test/", page.Frame().FramePages[0].Address);
        Assert.Empty(page.Log);
    }

    [Theory]
    [InlineData(FrameSites.Other, "", 0)]
    [InlineData(FrameSites.Own, "", 1)]
    [InlineData(FrameSites.Own, "sandbox='allow-scripts allow-same-origin'", 0)]
    [InlineData(FrameSites.Own, "sandbox='allow-scripts allow-same-origin allow-modals'", 1)]
    public void Only_a_frame_of_the_pages_origin_shows_message_boxes(string address, string attributes, int shown)
    {
        using NetworkPage page = _network.OpenFrame(
            "<script>alert('a'); console.log(confirm('c'), prompt('p'))</script>",
            address,
            attributes
        );

        Assert.Equal(shown, page.Host.Alerts.Count);
        Assert.Equal(shown, page.Host.Confirms.Count);
        Assert.Equal(shown, page.Host.Prompts.Count);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("allow='clipboard-write'", "secret")]
    [InlineData("allow='camera; Clipboard-Write *; fullscreen'", "secret")]
    [InlineData("allow='clipboard-write https://a.test https://other.test'", "secret")]
    [InlineData("allow=\"clipboard-write 'src'\"", "secret")]
    [InlineData("allow=\"clipboard-write 'none'\"", null)]
    [InlineData("allow=\"clipboard-write 'self'\"", null)]
    [InlineData("allow='clipboard-write https://a.test'", null)]
    [InlineData("allow=\"clipboard-write *; clipboard-write 'none'\"", null)]
    [InlineData("allow='x-clipboard-write'", null)]
    [InlineData("allow='camera clipboard-write'", null)]
    [InlineData("allow='clipboard-write' sandbox='allow-scripts'", null)]
    public void A_frame_of_another_site_writes_the_clipboard_only_when_the_page_lets_it(string attributes, string? expected)
    {
        using NetworkPage page = _network.OpenFrame(
            $"<button {Fill} onclick=\"navigator.clipboard.writeText('secret')\">B</button>",
            attributes: attributes
        );

        page.ClickIn();

        Assert.Equal(expected, page.Host.ClipboardText);
    }

    [Theory]
    [InlineData(65_536, "secret")]
    [InlineData(65_537, null)]
    public void A_policy_that_is_too_long_allows_nothing(int length, string? expected)
    {
        using NetworkPage page = _network.OpenFrame(
            $"<button {Fill} onclick=\"navigator.clipboard.writeText('secret')\">B</button>",
            attributes: $"allow='{"clipboard-write *".PadRight(length)}'"
        );

        page.ClickIn();

        Assert.Equal(expected, page.Host.ClipboardText);
    }

    [Theory]
    [InlineData("allow='clipboard-write'", null)]
    [InlineData("allow='clipboard-write https://b.test'", "secret")]
    public void What_a_frame_may_goes_by_the_page_that_it_shows_now(string attributes, string? expected)
    {
        _network.Html(
            "https://b.test/",
            $"<!doctype html><body style='margin:0'><button {Fill} onclick=\"navigator.clipboard.writeText('secret')\">B</button>"
        );
        using NetworkPage page = _network.OpenFrame("", attributes: attributes);
        page.Frame().Dom!.Engine.Evaluate("location = 'https://b.test/'");
        page.Rest();

        page.ClickIn();

        Assert.Equal("https://b.test/", page.Frame().Address);
        Assert.Equal(expected, page.Host.ClipboardText);
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData("allow='clipboard-write'", "", null)]
    [InlineData("allow='clipboard-write'", "allow='clipboard-write'", "secret")]
    [InlineData("", "allow='clipboard-write'", null)]
    public void A_frame_within_a_frame_has_what_both_let_it(string outer, string inner, string? expected)
    {
        _network.Html(
            FrameSites.Own,
            $"<!doctype html><body style='margin:0'><button {Fill} onclick=\"navigator.clipboard.writeText('secret')\">B</button>"
        );
        using NetworkPage page = _network.OpenFrame(
            $"<iframe style='border:0;position:absolute;left:0;top:0;width:200px;height:100px' src='{FrameSites.Own}' {inner}></iframe>",
            attributes: outer
        );

        page.ClickIn();

        Assert.Equal(expected, page.Host.ClipboardText);
    }

    [Fact]
    public void A_frame_asks_nobody_to_send_a_form_again()
    {
        _network.Html("https://other.test/sent", "<script>console.log('sent')</script>");
        using NetworkPage page = _network.OpenFrame("<form id=q method=post action=sent></form>");
        page.Host.AllowsResend = true;
        page.Frame().Dom!.Engine.Evaluate("q.submit()");
        page.Rest();
        Assert.Equal(["sent"], page.Log);

        page.Frame().Dom!.Engine.Evaluate("location.reload()");
        page.Rest();

        Assert.Empty(page.Host.Resends);
        Assert.Equal(1, _network.Requests.Count(request => request.Method == "POST"));
    }

    [Fact]
    public void A_frame_prints_nothing()
    {
        using NetworkPage page = _network.OpenFrame("<script>print()</script>");
        bool printed = false;
        page.View.PrintRequested += (_, _) => printed = true;

        page.Frame().Dom!.Engine.Evaluate("print()");
        page.Rest();

        Assert.False(printed);
    }

    [Theory]
    [InlineData("src='file:///etc/passwd'")]
    [InlineData("src='javascript:top.stolen=1'")]
    [InlineData("src='mailto:a@b.test'")]
    [InlineData("src='blob:https://site.test/00000000-0000-0000-0000-000000000000'")]
    public void A_web_page_frames_no_file_no_program_and_no_script(string attributes)
    {
        using NetworkPage page = _network.OpenTop($"<iframe {attributes}></iframe>");

        Assert.Null(page.Frame().Address);
        Assert.Equal([FrameSites.Top], _network.Asked);
        Assert.Empty(page.Asked);
        HasRefused(page, "is not shown");
    }

    // HTML §7.4.2, "can have its URL rewritten": the scheme counts, and of any but http and https the path and the query too.
    [Theory]
    [InlineData("src='data:text/html,<script></script>'", "javascript:alert(1)")]
    [InlineData("src='data:text/html,<script></script>'", "data:text/html,other")]
    [InlineData("srcdoc='<script></script>'", "about:blank")]
    [InlineData("srcdoc='<script></script>'", "data:text/html,other")]
    [InlineData("src='https://other.test/frame.html'", "blob:https://other.test/0-0")]
    [InlineData("src='https://other.test/frame.html'", "http://other.test/frame.html")]
    public void A_page_takes_no_address_of_another_kind(string attributes, string address)
    {
        _network.Html(FrameSites.Other, "<script></script>");
        using NetworkPage page = _network.OpenTop($"<iframe {attributes}></iframe>");

        Assert.Equal(
            "SecurityError",
            page.Frame().Eval($"(() => {{ try {{ history.pushState(1, '', '{address}') }} catch (e) {{ return e.name }} }})()")
        );
    }

    [Fact]
    public void A_frame_does_not_lead_itself_to_a_file()
    {
        using NetworkPage page = _network.OpenFrame("x");

        page.Frame().Dom!.Engine.Evaluate("location = 'file:///etc/passwd'");
        page.Rest();

        Assert.Equal(FrameSites.Other, page.Frame().Address);
        Assert.Empty(page.Asked);
    }

    [Fact]
    public void Its_requests_name_it_and_the_page_of_the_window()
    {
        _network.Html("https://deep.test/", "<img src=a.png>");
        using NetworkPage page = _network.OpenFrame("<img src=a.png><iframe src=https://deep.test/></iframe>");

        NetworkInitiator own = _network.Requests.Single(request => request.Address == "https://other.test/a.png").Initiator!;
        Assert.Equal(
            ("https://other.test", "https://site.test", false),
            (own.Origin.ToString(), own.TopLevel.ToString(), own.IsBelowOtherSite)
        );
        NetworkInitiator deep = _network.Requests.Single(request => request.Address == "https://deep.test/a.png").Initiator!;
        Assert.Equal(
            ("https://deep.test", "https://site.test", true),
            (deep.Origin.ToString(), deep.TopLevel.ToString(), deep.IsBelowOtherSite)
        );
        Assert.False(own.IsLocalNetwork);
    }

    [Theory]
    [InlineData("", "https://site.test/page.html")]
    [InlineData("referrerpolicy=no-referrer", null)]
    [InlineData("referrerpolicy=origin", "https://site.test/")]
    public void Its_referrer_is_the_page_by_the_frames_policy(string attributes, string? expected)
    {
        using NetworkPage page = _network.OpenFrame("x", attributes: attributes);

        Assert.Equal(expected, _network.Requests[1].Referrer);
    }

    [Fact]
    public void A_sandboxed_frame_has_no_databases()
    {
        using NetworkPage page = _network.OpenFrame("", FrameSites.Own, "sandbox='allow-scripts'");

        Assert.Equal("SecurityError", page.Frame().Throws("indexedDB.open('a')"));
    }

    [Fact]
    public void A_sandboxed_frame_has_no_cookies()
    {
        _network.Cookies = "a=1";
        using NetworkPage page = _network.OpenFrame(
            "<script>for (const use of [() => document.cookie, () => document.cookie = 'b=2']) try { use() } catch (e) { console.log(e.name) }</script>",
            FrameSites.Own,
            "sandbox='allow-scripts'"
        );

        Assert.Equal(["SecurityError", "SecurityError"], page.Log);
        Assert.Empty(_network.CookiesSet);
    }

    [Fact]
    public void Storage_of_a_frame_is_kept_apart_by_the_page_of_the_window()
    {
        var storage = new WebStorage();
        using (
            NetworkPage own = _network
                .Html(FrameSites.Other, "<script>localStorage.a = 'own'</script>")
                .Open(FrameSites.Other, storage)
        )
            own.Rest();
        _network.Html(FrameSites.Other, "<script>console.log(localStorage.a)</script>");
        using NetworkPage page = _network
            .Html(FrameSites.Top, $"<iframe src='{FrameSites.Other}'></iframe>")
            .Open(FrameSites.Top, storage);
        page.Rest();

        Assert.Equal(["undefined"], page.Log);
    }

    [Theory]
    [InlineData("X-Frame-Options", "DENY", false)]
    [InlineData("X-Frame-Options", "SAMEORIGIN", false)]
    [InlineData("Content-Security-Policy", "default-src *; frame-ancestors 'none'", false)]
    [InlineData("Content-Security-Policy", "frame-ancestors https://site.test", true)]
    public void A_server_says_who_may_show_its_page(string name, string value, bool isShown)
    {
        _network.Give(FrameSites.Other, "text/html", "Secret", headers: (name, value));
        using NetworkPage page = _network.OpenTop($"<iframe src='{FrameSites.Other}'></iframe>");

        Assert.Equal(isShown ? FrameSites.Other : null, page.Frame().Address);
        if (!isShown)
            HasRefused(page, "Its server does not let this page show it in a frame.");
    }

    [Fact]
    public void A_page_is_not_shown_twice_over_what_its_server_says()
    {
        _network.Give(FrameSites.Own, "text/html", "x", headers: ("X-Frame-Options", "DENY"));
        using NetworkPage page = _network.Page();

        Assert.True(page.Load(new WebNavigation { Address = FrameSites.Own }).IsLoaded);
    }

    [Fact]
    public void A_file_of_a_frame_is_saved_only_after_an_act_in_it()
    {
        _network.Give(
            "https://other.test/x.zip",
            "application/zip",
            "PK",
            headers: ("Content-Disposition", "attachment; filename=x.zip")
        );
        using NetworkPage page = _network.OpenFrame($"<a href=x.zip {Fill}>Get</a>");
        var files = new List<string?>();
        page.View.FileGiven += result =>
        {
            files.Add(result.DownloadName);
            result.Download!.Dispose();
        };

        page.Frame().Dom!.Engine.Evaluate("location = 'x.zip'");
        page.Rest();
        Assert.Empty(files);
        HasRefused(page, "A file was not saved: no click or key press in the frame led to it");

        page.ClickIn();
        Assert.Equal(["x.zip"], files);
        Assert.Equal(FrameSites.Other, page.Frame().Address);
    }

    [Fact]
    public void A_link_names_a_frame_of_the_page_but_a_strange_page_does_not()
    {
        _network.Html("https://third.test/", "<a id=a href=https://evil.test/ target=inner>x</a><script></script>");
        _network.Html("https://site.test/b.html", "Led");
        using NetworkPage page = _network.OpenFrame("First");
        page.Run(
            "document.body.insertAdjacentHTML('beforeend', '<iframe src=https://third.test/></iframe><a id=l href=b.html target=inner>x</a>')"
        );
        page.Rest();

        page.Frame(1).Dom!.Engine.Evaluate("a.click()");
        page.Rest();
        Assert.Equal(FrameSites.Other, page.Frame().Address);
        HasRefused(page, "it is a frame of another site");

        page.Run("l.click()");
        page.Rest();
        Assert.Equal("https://site.test/b.html", page.Frame().Address);
    }

    [Fact]
    public void A_script_reads_nothing_of_what_the_user_selects_in_a_frame()
    {
        using NetworkPage page = _network.OpenFrame("<input id=i value='secret' autofocus><p>Text</p>");
        page.ClickIn(20, 10);
        page.Frame().Dom!.Engine.Evaluate("i.select()");

        Assert.Equal("", page.Eval("getSelection()"));
        Assert.Equal("f", page.Eval("document.activeElement.id"));
    }

    [Theory]
    [InlineData("top:20px;left:20px", 1)]
    [InlineData("top:205px;left:20px", 0)]
    [InlineData("top:450px;left:20px", 0)]
    [InlineData("top:-30px;left:450px", 0)]
    public void The_list_of_a_select_opens_only_where_the_frame_shows_it(string place, int lists)
    {
        var editor = new RecordingEditor();
        _network.Html(
            FrameSites.Other,
            $"<!doctype html><body style='margin:0'><select id=s style='position:fixed;width:80px;height:20px;{place}'><option>A</select>"
                + "<script>onclick = () => s.focus()</script>"
        );
        _network.Html(FrameSites.Top, $"<!doctype html><iframe style='{FrameSites.Placed}' src='{FrameSites.Other}'></iframe>");
        using NetworkPage page = _network.Page(editor: editor);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        page.ClickIn(150, 150);
        WebInteraction.Key(page.View, "Enter");
        page.Rest();
        Assert.Equal(lists, editor.Calls.Count(call => call.StartsWith("options", StringComparison.Ordinal)));
    }
}
