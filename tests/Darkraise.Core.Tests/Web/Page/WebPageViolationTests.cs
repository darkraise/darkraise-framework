using System.Runtime.CompilerServices;
using System.Text;
using Darkraise.Tests.Web.Images;
using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// What a page and its servers are told of what goes against its Content-Security-Policy.
[Trait("Category", "Webview")]
public sealed class WebPageViolationTests
{
    private const string Listens =
        "<script>document.addEventListener('securitypolicyviolation', e => console.log("
        + "[e.target.id || e.target.nodeName, e.effectiveDirective, e.blockedURI, e.sample, e.disposition].join(' ')))</script>";

    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string html, params (string Name, string Value)[] headers)
    {
        _network.Give(FrameSites.Top, "text/html", "<!doctype html>" + html, headers: headers);
        NetworkPage page = _network.Open(FrameSites.Top);
        page.Rest();
        return page;
    }

    private static (string, string) Policy(string policy) => ("Content-Security-Policy", policy);

    private static (string, string) Watch(string policy) => ("Content-Security-Policy-Report-Only", policy);

    private IEnumerable<NetworkRequest> Reports =>
        _network.Requests.Where(request => request.Destination == NetworkDestination.Report);

    private static string TextOf(NetworkRequest request) => Encoding.UTF8.GetString(request.Body!.Value.Span);

    [Theory]
    [InlineData("img-src 'self'", "<img id=i src='https://u:p@cdn.test/a?b#c'>", "#document img-src https://cdn.test/a?b ")]
    [InlineData("img-src 'self'", "<img src='data:image/gif;base64,AAAA'>", "#document img-src data ")]
    [InlineData(
        "style-src 'self' 'unsafe-inline'",
        "<link rel=stylesheet href=https://cdn.test/a>",
        "#document style-src-elem https://cdn.test/a "
    )]
    [InlineData("frame-src 'none'", "<iframe src=https://cdn.test/a></iframe>", "#document frame-src https://cdn.test/a ")]
    [InlineData("frame-src 'none'", "<iframe src='data:text/html,a'></iframe>", "#document frame-src data ")]
    [InlineData("object-src 'none'", "<object type=image/png data=/a></object>", "#document object-src https://site.test/a ")]
    [InlineData("script-src 'unsafe-inline'", "<script src=/a></script>", "#document script-src-elem https://site.test/a ")]
    [InlineData(
        "script-src 'unsafe-inline'",
        "<script type=module src=/a></script>",
        "#document script-src-elem https://site.test/a "
    )]
    [InlineData(
        "script-src 'unsafe-inline'",
        "<script>import('/a').catch(() => 0)</script>",
        "#document script-src-elem https://site.test/a "
    )]
    [InlineData(
        "connect-src 'none'",
        "<script>fetch('/a').catch(() => 0)</script>",
        "#document connect-src https://site.test/a "
    )]
    [InlineData(
        "connect-src 'none'",
        "<script>navigator.sendBeacon('/a')</script>",
        "#document connect-src https://site.test/a "
    )]
    [InlineData(
        "connect-src 'none'",
        "<script>x = new XMLHttpRequest(); x.open('GET', '/a'); x.send()</script>",
        "#document connect-src https://site.test/a "
    )]
    [InlineData("style-src 'self'", "<style id=s>p { color: red }</style>", "s style-src-elem inline ")]
    [InlineData("style-src 'self' 'report-sample'", "<p id=p style='color: red'>a", "p style-src-attr inline color: red")]
    [InlineData("base-uri 'none'", "<base href=https://cdn.test/><img src=/a>", "#document base-uri inline ")]
    [InlineData("script-src 'unsafe-inline'", "<script>try { eval('1') } catch { }</script>", "#document script-src eval ")]
    [InlineData(
        "script-src 'unsafe-inline' 'report-sample'",
        "<script>setTimeout('let something = 1; let another = 2; more()')</script>",
        "#document script-src eval let something = 1; let another = 2; more"
    )]
    [InlineData(
        "require-trusted-types-for 'script'",
        "<p><script>try { document.querySelector('p').innerHTML = '<b>' } catch { }</script>",
        "#document require-trusted-types-for trusted-types-sink Element innerHTML|<b>"
    )]
    [InlineData(
        "require-trusted-types-for 'script'",
        "<script>try { new Function('a', 'b') } catch { }</script>",
        "#document require-trusted-types-for trusted-types-sink Function|(a\n) {\nb\n}"
    )]
    [InlineData(
        "trusted-types a",
        "<script>try { trustedTypes.createPolicy('b', {}) } catch { }</script>",
        "#document trusted-types trusted-types-policy b"
    )]
    public void The_page_hears_of_what_goes_against_its_policies(string policy, string html, string heard)
    {
        using (NetworkPage page = Open("<body>" + Listens + html, Policy(policy)))
            Assert.Equal([heard + " enforce"], page.Log);
        using NetworkPage watched = Open("<body>" + Listens + html, Watch(policy));

        Assert.Equal([heard + " report"], watched.Log);
        Assert.DoesNotContain(
            watched.Issues,
            issue => issue.Message.Contains("Content-Security-Policy", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Scripts_handlers_and_links_of_the_markup_are_told_with_their_start()
    {
        using NetworkPage page = Open(
            "<body><script nonce=n>"
                + "document.addEventListener('securitypolicyviolation', e => console.log(e.target.id, e.effectiveDirective, e.sample))</script>"
                + "<script id=s>console.log('ran')</script><p id=p onclick='a()' onfoo='b()'>a</p><a href='javascript:c()'>b</a>",
            Policy("script-src 'nonce-n' 'report-sample'")
        );
        page.Run("document.querySelector('p').click(); document.querySelector('a').click()");
        page.Rest();

        Assert.Equal(
            ["p script-src-attr a()", "s script-src-elem console.log('ran')", "undefined script-src-elem javascript:c()"],
            page.Log.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void What_a_script_adds_is_told_at_its_element_through_the_trees_around_it()
    {
        using NetworkPage page = Open("<body><script></script><div></div>", Policy("script-src 'self'; style-src 'self'"));
        page.Run(
            """
            addEventListener('securitypolicyviolation', e => console.log(e.target.localName, e.composedPath()[0].localName, e.composed, e.cancelable));
            const root = document.querySelector('div').attachShadow({ mode: 'open' });
            root.innerHTML = '<b onclick="a()">a</b>';
            const lost = document.createElement('i');
            lost.setAttribute('onclick', 'a()');
            """
        );
        page.Rest();

        Assert.Equal(["div b true false", "undefined undefined true false"], page.Log);
    }

    [Fact]
    public void An_event_comes_in_a_task_of_its_own_and_says_where_the_script_stands()
    {
        using NetworkPage page = Open(
            "<body><script>document.onsecuritypolicyviolation = e => console.log(e.sourceFile, e.lineNumber, e.columnNumber > 0,"
                + " e.statusCode, e.documentURI, e.originalPolicy, e.violatedDirective);\n"
                + "fetch('https://cdn.test/a').catch(() => 0); console.log('first')</script>",
            Policy("connect-src 'self'; img-src *")
        );

        Assert.Equal(
            [
                "first",
                "https://site.test/page.html 2 true 200 https://site.test/page.html connect-src 'self'; img-src * connect-src",
            ],
            page.Log
        );
    }

    [Fact]
    public void A_script_makes_the_event_itself()
    {
        using NetworkPage page = Open(
            """
            <body onsecuritypolicyviolation="console.log('body')"><script>
            const e = new SecurityPolicyViolationEvent('securitypolicyviolation', { blockedURI: 'b', lineNumber: 3, bubbles: true });
            console.log(e instanceof Event, e.disposition, e.blockedURI, e.lineNumber, e.sample === '', e.statusCode);
            try { new SecurityPolicyViolationEvent('a', { disposition: 'c' }) } catch (x) { console.log(x.name) }
            document.body.dispatchEvent(e);
            console.log('onsecuritypolicyviolation' in window, document.onsecuritypolicyviolation);
            </script>
            """
        );

        Assert.Equal(["true enforce b 3 true 0", "TypeError", "body", "true null"], page.Log);
    }

    [Fact]
    public void Where_a_redirect_led_is_not_told()
    {
        _network.Give("https://site.test/a", _ => FakeNetwork.Answer("https://cdn.test/secret", "text/plain", [1]));
        using NetworkPage page = Open(
            "<body>" + Listens + "<script>fetch('/a').catch(e => console.log(e.name))</script><img src=/a>",
            Policy("connect-src 'self'; img-src 'self'")
        );

        Assert.Equal(
            ["#document connect-src https://site.test/a  enforce", "#document img-src https://site.test/a  enforce", "TypeError"],
            page.Log.Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void Where_a_frame_goes_by_itself_is_told_by_its_kind_alone()
    {
        _network.Html(FrameSites.Other, "<!doctype html><a href=https://third.test/secret>a</a><script></script>");
        using NetworkPage page = Open(
            "<body>" + Listens + $"<iframe src={FrameSites.Other}></iframe>",
            Policy("frame-src https://other.test")
        );
        WebPage frame = Assert.Single(page.View.FramePages);
        Assert.Null(frame.Dom!.Engine.Evaluate("location.href = 'https://third.test/secret'").Error);
        page.Rest();

        Assert.Equal(["#document frame-src https  enforce"], page.Log);
        Assert.DoesNotContain("https://third.test/secret", _network.Asked);
    }

    [Fact]
    public void A_form_that_may_not_go_is_told()
    {
        using NetworkPage page = Open(
            "<body>" + Listens + "<form action=https://cdn.test/a method=post></form>",
            Policy("form-action 'self'")
        );
        page.Run("document.querySelector('form').submit()");
        page.Rest();

        Assert.Equal(["#document form-action https://cdn.test/a  enforce"], page.Log);
        Assert.Empty(page.Asked);
    }

    [Fact]
    public void A_policy_that_only_reports_lets_everything_through()
    {
        _network.Give("https://cdn.test/a", "text/javascript", "console.log('file')");
        using NetworkPage page = Open(
            "<body><script>eval(\"console.log('code')\")</script><script src=https://cdn.test/a></script>"
                + "<p style='color: red' onclick=\"console.log('handler')\">a</p>",
            Watch("default-src 'none'; require-trusted-types-for 'script'")
        );
        page.Run("const p = document.querySelector('p'); p.click(); p.innerHTML = '<b>'; console.log(getComputedStyle(p).color)");

        Assert.Equal(["code", "file", "handler", "rgb(255, 0, 0)"], page.Log);
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void The_default_policy_is_asked_where_its_absence_is_only_reported()
    {
        using NetworkPage page = Open(
            "<body>"
                + Listens
                + "<p></p><script>trustedTypes.createPolicy('default', { createHTML: x => x.replace('b', 'i') });"
                + "document.querySelector('p').innerHTML = '<b>'; console.log(document.querySelector('p').innerHTML)</script>",
            Watch("require-trusted-types-for 'script'")
        );

        Assert.Equal(["<i></i>"], page.Log);
    }

    [Fact]
    public void A_server_gets_a_report()
    {
        using NetworkPage page = Open(
            "<body><img src=https://cdn.test/a><img src=https://cdn.test/a>",
            Policy("img-src 'self'; report-uri /r https://reports.test/r"),
            Watch("style-src 'self'; report-uri /only"),
            Policy("img-src *; report-uri /never")
        );
        page.Rest();

        Assert.Equal(["https://site.test/r", "https://reports.test/r"], Reports.Select(report => report.Address));
        NetworkRequest sent = Reports.First();
        Assert.Equal(
            """{"csp-report":{"document-uri":"https://site.test/page.html","referrer":"","blocked-uri":"https://cdn.test/a","effective-directive":"img-src","violated-directive":"img-src","original-policy":"img-src \u0027self\u0027; report-uri /r https://reports.test/r","disposition":"enforce","status-code":200,"script-sample":""}}""",
            TextOf(sent)
        );
        Assert.Equal(
            ("POST", NetworkMode.NoCors, NetworkCredentials.SameOrigin, NetworkRedirect.Error, "application/csp-report"),
            (sent.Method, sent.Mode, sent.Credentials, sent.Redirect, sent.Headers.Single().Value)
        );
        Assert.Equal("https://site.test", sent.Initiator!.Origin.ToString());
    }

    [Theory]
    [InlineData("a=\"/r\", b=\"https://reports.test/b\"", "https://reports.test/b")]
    [InlineData("b=\"http://reports.test/b\"", null)]
    [InlineData("b=\"/b\";x=\"1,2\", b=3", null)]
    [InlineData("b=\"/b\", c=(\"d\" \"e\");f", "https://site.test/b")]
    public void A_server_names_its_endpoint_in_a_header(string endpoints, string? asked)
    {
        using NetworkPage page = Open(
            "<body><img src=https://cdn.test/a>",
            Watch("img-src 'self'; report-uri /old; report-to b"),
            ("Reporting-Endpoints", endpoints)
        );

        Assert.Equal(asked is null ? [] : [asked], Reports.Select(report => report.Address));
        if (asked is null)
            return;
        NetworkRequest sent = Reports.Single();
        Assert.Equal((NetworkMode.Cors, "application/reports+json"), (sent.Mode, sent.Headers.Single().Value));
        Assert.Equal(
            """[{"age":0,"type":"csp-violation","url":"https://site.test/page.html","user_agent":"Mozilla/5.0 (Tests)","body":{"documentURL":"https://site.test/page.html","referrer":"","blockedURL":"https://cdn.test/a","effectiveDirective":"img-src","originalPolicy":"img-src \u0027self\u0027; report-uri /old; report-to b","sourceFile":null,"sample":"","disposition":"report","statusCode":200,"lineNumber":0,"columnNumber":0}}]""",
            TextOf(sent)
        );
    }

    [Fact]
    public void A_policy_of_the_markup_reports_to_nobody()
    {
        using NetworkPage page = Open(
            "<head><meta http-equiv=Content-Security-Policy content=\"img-src 'self'; report-uri /r; frame-ancestors 'none'\"></head><body>"
                + "<script>document.onsecuritypolicyviolation = e => console.log(e.originalPolicy)</script><img src=https://cdn.test/a>"
        );

        Assert.Equal(["img-src 'self'"], page.Log);
        Assert.Empty(Reports);
    }

    [Fact]
    public void A_report_that_fails_or_goes_against_the_policy_is_no_reason_for_another()
    {
        using NetworkPage page = Open(
            "<body>" + Listens + "<script>fetch('/a').catch(() => 0)</script>",
            Policy("default-src 'unsafe-inline'; report-uri https://reports.test/r")
        );

        Assert.Equal(["https://reports.test/r"], Reports.Select(report => report.Address));
        Assert.Equal(["#document connect-src https://site.test/a  enforce"], page.Log);
    }

    [Fact]
    public void A_page_is_told_and_reports_no_more_than_so_much()
    {
        using NetworkPage page = Open(
            "<body><script>n = 0; document.onsecuritypolicyviolation = () => n++</script>",
            Policy("script-src 'unsafe-inline'; report-uri /r")
        );
        for (int i = 0; i < 6; i++)
        {
            page.Run($"for (let i = 0; i < 1000; i++) try {{ eval('a{i}' + i) }} catch {{ }}");
            page.Rest();
        }
        page.Rest();

        Assert.Equal("4096", page.Eval("n"));
        Assert.Single(Reports);
    }

    [Fact]
    public void Reports_that_are_not_taken_do_not_pile_up()
    {
        _network.Hold("https://site.test/r");
        using NetworkPage page = Open("<body><script></script>", Policy("connect-src 'none'; report-uri /r"));
        page.Run("for (let i = 0; i < 1000; i++) fetch('/a' + i).catch(() => 0)");
        page.Rest();
        Assert.Equal(8, Reports.Count());
        _network.LetGo("https://site.test/r");
        Assert.True(SpinWait.SpinUntil(() => Reports.ToArray().Length == 100, TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("Content-Security-Policy", "enforce", false)]
    [InlineData("Content-Security-Policy-Report-Only", "report", true)]
    public void A_server_hears_that_another_page_shows_its_own(string header, string disposition, bool isShown)
    {
        _network.Give(FrameSites.Other, "text/html", "<p>a", headers: (header, "frame-ancestors 'self'; report-uri /r"));
        using NetworkPage page = Open("<body>" + Listens + $"<iframe src={FrameSites.Other}></iframe>");

        NetworkRequest sent = Assert.Single(Reports);
        Assert.Equal("https://other.test/r", sent.Address);
        Assert.Contains("\"effective-directive\":\"frame-ancestors\"", TextOf(sent), StringComparison.Ordinal);
        Assert.Contains($"\"disposition\":\"{disposition}\"", TextOf(sent), StringComparison.Ordinal);
        Assert.DoesNotContain("site.test/page", TextOf(sent), StringComparison.Ordinal);
        Assert.Equal(isShown, !page.Issues.Any());
        Assert.Empty(page.Log);
    }

    [Fact]
    public void The_parts_of_a_page_are_asked_for_over_https_where_its_policy_says_so()
    {
        _network.Html("http://site.test/page.html", "");
        _network.Give(
            "http://site.test/page.html",
            "text/html",
            "<!doctype html><body>"
                + Listens
                + "<img src=http://cdn.test/i><script src=http://cdn.test/s></script><link rel=stylesheet href=http://cdn.test/c>"
                + "<iframe src=http://cdn.test/f></iframe><img src=http://localhost/l>"
                + "<script>fetch('http://cdn.test/d').catch(() => 0); x = new XMLHttpRequest(); x.open('GET', 'http://cdn.test/x'); x.send()</script>",
            headers: [Policy("upgrade-insecure-requests; img-src https: http://localhost"), Watch("img-src https:")]
        );
        _network.Give("https://cdn.test/f", "text/html", "<!doctype html><body><img src=http://third.test/i>");
        using NetworkPage page = _network.Open("http://site.test/page.html");
        page.Rest();

        Assert.Equal(
            [
                "http://localhost/l",
                "https://cdn.test/c",
                "https://cdn.test/d",
                "https://cdn.test/f",
                "https://cdn.test/i",
                "https://cdn.test/s",
                "https://cdn.test/x",
                "https://third.test/i",
            ],
            _network.Asked.Where(address => address != "http://site.test/page.html").Distinct().Order(StringComparer.Ordinal)
        );
        // Those that only report see what the page named.
        Assert.Equal(
            ["#document img-src http://cdn.test/i  report", "#document img-src http://localhost/l  report"],
            page.Log.Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [InlineData("location.href = 'http://site.test/b'", "https://site.test/b")]
    [InlineData("location.href = 'http://cdn.test/b'", "http://cdn.test/b")]
    [InlineData("location.href = 'http://site.test:8080/b'", "http://site.test:8080/b")]
    [InlineData("document.forms[0].submit()", "https://cdn.test/f?")]
    public void A_page_goes_over_https_to_its_own_server_and_its_forms_to_any(string script, string asked)
    {
        _network.Give(
            "http://site.test/page.html",
            "text/html",
            "<!doctype html><script></script><form action=http://cdn.test/f></form>",
            headers: Policy("upgrade-insecure-requests")
        );
        using NetworkPage page = _network.Open("http://site.test/page.html");
        page.Run(script);
        page.Rest();

        Assert.Equal(asked, page.Next.Address);
    }

    [Fact]
    public void A_link_of_a_page_without_scripts_is_followed_over_https()
    {
        _network.Html(
            "http://site.test/page.html",
            "<!doctype html><head><meta http-equiv=Content-Security-Policy content=upgrade-insecure-requests></head><body>"
                + "<a href=http://site.test/next>next</a>"
        );
        using NetworkPage page = _network.Open("http://site.test/page.html");

        WebInteraction.Click(page.View, "a");

        Assert.Null(page.View.Dom);
        Assert.Equal("https://site.test/next", page.Next.Address);
    }

    [Fact]
    public void A_nonce_is_hidden_from_the_markup_of_a_page_with_a_header()
    {
        const string Html =
            "<head><style nonce=n>script[nonce=n] { color: red } p { --a: 1 }</style></head><body><script nonce=n>"
            + "const s = document.currentScript, t = document.createElement('script'); t.setAttribute('nonce', 'n'); t.text = 'hit = 1';"
            + "console.log(s.nonce, `[${s.getAttribute('nonce')}]`, getComputedStyle(s).color, document.querySelector('[nonce=n]'));"
            + "console.log(t.getAttribute('nonce')); document.body.append(t); console.log(window.hit, t.nonce, `[${t.getAttribute('nonce')}]`);"
            + "const c = s.cloneNode(true); console.log(c.nonce, `[${c.getAttribute('nonce')}]`); document.body.append(s); console.log(s.nonce);"
            + "s.setAttribute('nonce', 'x'); console.log(s.nonce, s.getAttribute('nonce')); s.nonce = 'y'; console.log(s.nonce, s.getAttribute('nonce'))</script>";
        using NetworkPage page = Open(Html, Policy("script-src 'nonce-n'; style-src 'nonce-n'"));

        Assert.Equal(["n [] rgb(0, 0, 0) null", "n", "1 n []", "n []", "n", "x x", "y x"], page.Log);
        using NetworkPage free = Open("<body><script nonce=n>console.log(document.currentScript.getAttribute('nonce'))</script>");
        Assert.Equal(["n"], free.Log);
    }

    [Theory]
    [InlineData("<script nonce=n x=1 X=2>console.log(1)</script>", 0)]
    [InlineData("<script nonce=n x=1 y=2>console.log(1)</script>", 1)]
    [InlineData("<script nonce=n x='<script'>console.log(1)</script>", 0)]
    public void A_tag_that_says_something_twice_has_no_nonce(string html, int runs)
    {
        using NetworkPage page = Open(html, Policy("script-src 'nonce-n'"));

        Assert.Equal(runs, page.Log.Count);
    }

    [Theory]
    [InlineData(1022, 1)]
    [InlineData(1023, 0)]
    public void A_tag_with_more_attributes_than_are_read_has_no_nonce(int others, int runs)
    {
        string names = string.Join(' ', Enumerable.Range(0, others).Select(static i => $"a{i}"));
        using NetworkPage page = Open($"<script nonce=n {names} last>console.log(1)</script>", Policy("script-src 'nonce-n'"));

        Assert.Equal(runs, page.Log.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_form_that_is_sent_again_is_held_to_the_policy_it_was_sent_under(bool isReloaded)
    {
        _network.Html("https://site.test/to", "<!doctype html><script></script>").Html("https://site.test/c", "");
        using NetworkPage page = Open("<script></script><form action=/to method=post></form>", Policy("form-action 'self'"));
        page.Host.AllowsResend = true;
        page.Run("document.querySelector('form').submit()");
        page.Rest();
        page.Follow();
        if (isReloaded)
        {
            page.Run("location.reload()");
            page.Rest();
            page.Follow();
        }
        else
        {
            page.Load(new WebNavigation { Address = "https://site.test/c" });
            page.Go(-1);
        }
        page.Rest();

        NetworkRequest[] sent = [.. _network.Requests.Where(request => request.Method == "POST")];
        Assert.Equal(2, sent.Length);
        foreach (NetworkRequest request in sent)
            Assert.Equal(
                [true, false],
                [request.MayRedirectTo!("https://site.test/x"), request.MayRedirectTo("https://cdn.test/x")]
            );
    }

    [Theory]
    [InlineData("<body><img src=/a>", "", "error")]
    [InlineData("<body>", "<img src=/a>", "load")]
    public void An_image_behind_a_script_is_held_to_the_policy_that_the_script_gives(string body, string before, string heard)
    {
        _network.Give("https://site.test/a", "image/png", WebImageStoreTests.Png(2, 2));
        using NetworkPage page = Open(
            "<head></head>"
                + (before.Length == 0 ? "" : "<body>" + before)
                + "<script>m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy'; m.content = \"img-src 'none'\";"
                + "document.head.append(m)</script>"
                + body.Replace(
                    "<img",
                    "<img onload=\"console.log('load')\" onerror=\"console.log('error')\"",
                    StringComparison.Ordinal
                )
        );

        Assert.Equal(heard == "error" ? "0" : "2", page.Eval("document.images[0].naturalWidth"));
        Assert.Equal(heard == "error" ? ["error"] : [], page.Log);
    }

    [Fact]
    public void A_frame_behind_a_script_is_held_to_the_policy_that_the_script_gives()
    {
        _network.Html(FrameSites.Other, "<!doctype html><script></script>");
        using NetworkPage page = Open(
            "<head></head><body><script>m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy';"
                + $"m.content = \"frame-src 'none'\"; document.head.append(m)</script><iframe src={FrameSites.Other}></iframe>"
        );

        Assert.Null(Assert.Single(page.View.FramePages).Dom);
        Assert.Single(page.Issues, issue => issue.Message.Contains("(frame-src)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("frame-src https://other.test", 2, false)]
    [InlineData("img-src 'none'", 1, true)]
    public void A_frame_behind_a_script_has_its_redirects_held_to_the_policy_that_the_script_gives(
        string policy,
        int asked,
        bool mayLeave
    )
    {
        _network.Html("https://other.test/f", "<!doctype html><p>a");
        using NetworkPage page = Open(
            "<head></head><body><script>m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy';"
                + $"m.content = \"{policy}\"; document.head.append(m)</script><iframe src=https://other.test/f></iframe>"
        );
        page.Rest();

        NetworkRequest[] sent = [.. _network.Requests.Where(static request => request.Address == "https://other.test/f")];
        Assert.Equal(asked, sent.Length);
        Assert.Equal(mayLeave, sent[^1].MayRedirectTo?.Invoke("https://cdn.test/x") ?? true);
        Assert.NotNull(Assert.Single(page.View.FramePages).Document);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("", "<script></script>")]
    [InlineData("style-src 'self' 'unsafe-inline'", "")]
    public void A_style_attribute_is_held_to_a_policy_of_the_markup(string header, string script)
    {
        const string Html =
            "<head><meta http-equiv=Content-Security-Policy content=\"style-src 'self'\"></head><body><p style='color: red'>a</p>";
        using NetworkPage page = header.Length == 0 ? Open(Html + script) : Open(Html + script, Policy(header));

        Assert.Single(
            page.Issues,
            issue => issue.Message.StartsWith("A style attribute does not count", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_policy_of_the_markup_reports_to_an_endpoint_of_the_header()
    {
        using NetworkPage page = Open(
            "<head><meta http-equiv=Content-Security-Policy content=\"img-src 'self'; report-to a\"></head><body>"
                + "<img src=https://cdn.test/a>",
            ("Reporting-Endpoints", "a=\"/r\"")
        );

        Assert.Equal(["https://site.test/r"], Reports.Select(report => report.Address));
    }

    [Fact]
    public void A_policy_that_a_script_adds_tells_nothing_of_the_others_again()
    {
        using NetworkPage page = Open(
            "<head></head><body>"
                + Listens
                + "<script>for (const p of [\"object-src 'none'\", \"img-src 'none'\"]) { m = document.createElement('meta');"
                + "m.httpEquiv = 'Content-Security-Policy'; m.content = p; document.head.append(m) }</script>"
                + $"<iframe src={FrameSites.Other}></iframe><img src=https://cdn.test/a>",
            Watch("frame-src 'self'; img-src 'self'")
        );

        Assert.Equal(
            [
                "#document frame-src https://other.test/frame.html  report",
                "#document img-src https://cdn.test/a  enforce",
                "#document img-src https://cdn.test/a  report",
            ],
            page.Log.Order(StringComparer.Ordinal)
        );
    }

    [Theory]
    [InlineData("http://b.test/i", "0")]
    [InlineData("https://b.test/i", "2")]
    public void An_answer_that_came_over_http_is_not_taken_where_https_was_to_be_asked(string from, string width)
    {
        _network.Give("https://a.test/i", _ => FakeNetwork.Answer(from, "image/png", WebImageStoreTests.Png(2, 2)));
        using NetworkPage page = Open(
            "<body><script></script><img src=https://a.test/i>",
            Policy("upgrade-insecure-requests; img-src https:")
        );

        Assert.Equal(width, page.Eval("document.images[0].naturalWidth"));
    }

    [Fact]
    public void Where_frames_go_by_themselves_leaves_the_room_of_the_page_alone()
    {
        List<PolicyViolation> told = [];
        ContentGuard guard = GuardOf("frame-src 'none'; connect-src 'none'", told);
        WebAddress address = WebAddress.Parse("https://cdn.test/a", null)!;
        LoadGate frames = guard.GateOf(PolicyDirective.Frame);
        for (int i = 0; i < 5000; i++)
            Assert.NotNull(guard.Hold(frames, address, "https").Refusal);
        Assert.Equal(64, told.Count);

        guard.Hold(guard.GateOf(PolicyDirective.Connect), address);

        Assert.Equal("https://cdn.test/a", told[^1].Blocked);
    }

    [Fact]
    public void The_texts_of_an_element_are_not_kept()
    {
        List<PolicyViolation> told = [];
        ContentGuard guard = GuardOf("style-src 'none'", told);
        HtmlElement element = new("p");
        WeakReference[] texts = [.. Enumerable.Range(0, 20).Select(i => Give(guard, element, i))];
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(20, told.Count);
        Assert.InRange(texts.Count(text => text.IsAlive), 0, 2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Give(ContentGuard guard, HtmlElement element, int i)
    {
        string text = i + new string('x', 100_000);
        Assert.False(guard.Allows(element, text, isAttribute: true));
        return new WeakReference(text);
    }

    private static ContentGuard GuardOf(string policy, List<PolicyViolation> told)
    {
        var policies = new CodePolicy(WebAddress.Parse(FrameSites.Top, null)!);
        policies.Add([new NetworkHeader("Content-Security-Policy", policy)]);
        return new ContentGuard(policies) { Violated = told.Add };
    }
}
