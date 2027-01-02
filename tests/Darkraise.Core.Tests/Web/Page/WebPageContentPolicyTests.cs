using System.Security.Cryptography;
using System.Text;
using Darkraise.Tests.Web.Images;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// What a page's Content-Security-Policy lets it load, run, style and send.
[Trait("Category", "Webview")]
public sealed class WebPageContentPolicyTests
{
    private const string Cdn = "https://cdn.test/";

    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string policy, string html)
    {
        _network.Give(FrameSites.Top, "text/html", "<!doctype html>" + html, headers: ("Content-Security-Policy", policy));
        NetworkPage page = _network.Open(FrameSites.Top);
        page.Rest();
        return page;
    }

    private IEnumerable<string> Loaded => _network.Asked.Where(address => address != FrameSites.Top);

    private static string Refused(string directive) => $"The page's Content-Security-Policy does not allow it ({directive}).";

    [Theory]
    [InlineData("script-src 'self'", "<script src=https://cdn.test/a></script>", "script-src-elem")]
    [InlineData("script-src *; script-src-elem 'self'", "<script src=https://cdn.test/a></script>", "script-src-elem")]
    [InlineData("script-src 'self'", "<script type=module src=https://cdn.test/a></script>", "script-src-elem")]
    [InlineData("script-src 'self'", "<link rel=modulepreload href=https://cdn.test/a>", "script-src-elem")]
    [InlineData("script-src 'self'", "<link rel=preload as=script href=https://cdn.test/a>", "script-src-elem")]
    [InlineData("style-src 'self'", "<link rel=stylesheet href=https://cdn.test/a>", "style-src-elem")]
    [InlineData("style-src 'self'", "<link rel=preload as=style href=https://cdn.test/a>", "style-src-elem")]
    [InlineData("style-src 'self' 'unsafe-inline'", "<style>@import 'https://cdn.test/a'</style>", "style-src-elem")]
    [InlineData("default-src 'self'", "<img src=https://cdn.test/a>", "img-src")]
    [InlineData("img-src 'self'", "<img srcset='https://cdn.test/a 1x'>", "img-src")]
    [InlineData("img-src 'self'", "<picture><source srcset=https://cdn.test/a><img></picture>", "img-src")]
    [InlineData("img-src 'self'", "<p style='background:url(https://cdn.test/a)'>a", "img-src")]
    [InlineData("img-src 'self'", "<link rel=preload as=image href=https://cdn.test/a>", "img-src")]
    [InlineData("img-src *", "<img src='data:image/gif;base64,R0lGODlhAQABAAAAACw='>", "img-src")]
    [InlineData("object-src 'none'", "<object type=image/png data=https://cdn.test/a></object>", "object-src")]
    [InlineData("frame-src 'self'", "<iframe src=https://cdn.test/a></iframe>", "frame-src")]
    [InlineData("child-src 'self'", "<iframe src=https://cdn.test/a></iframe>", "frame-src")]
    [InlineData("default-src *", "<iframe src='data:text/html,a'></iframe>", "frame-src")]
    [InlineData(
        "font-src 'self'",
        "<style>@font-face { font-family: f; src: url(https://cdn.test/a) }</style><p style='font-family:f'>a",
        "font-src"
    )]
    public void What_a_policy_does_not_name_is_not_asked_for(string policy, string html, string directive)
    {
        using NetworkPage page = Open(policy, html);

        Assert.Empty(Loaded);
        Assert.Single(page.Issues, issue => issue.Message.Contains(Refused(directive), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("script-src cdn.test", "<script src=https://cdn.test/a></script>")]
    [InlineData("script-src 'nonce-n1'", "<script nonce=n1 src=https://cdn.test/a></script>")]
    [InlineData("script-src 'sha256-AAAA'", "<script integrity=sha256-AAAA src=https://cdn.test/a></script>")]
    [InlineData("style-src 'nonce-n1'", "<link nonce=n1 rel=stylesheet href=https://cdn.test/a>")]
    [InlineData("default-src 'none'; img-src cdn.test", "<img src=https://cdn.test/a>")]
    [InlineData("img-src 'none'", "<object type=image/png data=https://cdn.test/a></object>")]
    [InlineData("frame-src cdn.test; child-src 'none'", "<iframe src=https://cdn.test/a></iframe>")]
    public void What_a_policy_names_is_asked_for(string policy, string html)
    {
        using NetworkPage page = Open(policy, html);

        Assert.Equal(["https://cdn.test/a"], Loaded.Distinct());
    }

    [Fact]
    public void An_SVG_file_is_held_to_the_policy_of_images()
    {
        _network.Give(
            FrameSites.Top,
            "text/html",
            "<!doctype html><svg width=20 height=20><use href=/a.svg#a /></svg>",
            headers: ("Content-Security-Policy", "img-src 'none'")
        );
        using NetworkPage page = _network.Page(rasterizer: new InlineSvgTests.RecordingRasterizer());
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();

        Assert.Empty(Loaded);
        Assert.Single(page.Issues, issue => issue.Message.Contains(Refused("img-src"), StringComparison.Ordinal));
    }

    // Its network asks for it over https.
    [Fact]
    public void An_insecure_image_of_a_secure_page_counts_as_a_secure_one()
    {
        using NetworkPage page = Open("img-src https://cdn.test", "<img src=http://cdn.test/a><img src=http://else.test/a>");

        Assert.Equal(["http://cdn.test/a"], Loaded.Distinct());
    }

    [Fact]
    public void A_file_that_many_name_is_told_once()
    {
        using NetworkPage page = Open(
            "img-src 'self'",
            "<link rel=preload as=image href=https://cdn.test/a>"
                + string.Concat(Enumerable.Repeat("<img src=https://cdn.test/a>", 3))
                + "<link rel=icon href=https://cdn.test/i>"
        );
        Assert.Null(page.View.ReadIconAsync().Result);
        Assert.Null(page.View.ReadIconAsync().Result);

        Assert.Equal(
            [
                "Image https://cdn.test/a not loaded: " + Refused("img-src"),
                "Icon https://cdn.test/i not loaded: " + Refused("img-src"),
            ],
            page.Issues.Select(issue => issue.Message)
        );
        Assert.Empty(Loaded);
    }

    [Fact]
    public void Each_policy_counts_and_those_that_only_report_do_not()
    {
        _network.Give(
            FrameSites.Top,
            "text/html",
            "<!doctype html><img src=https://a.test/><img src=https://b.test/><img src=https://c.test/>",
            headers:
            [
                ("Content-Security-Policy", "img-src a.test b.test, img-src b.test c.test"),
                ("Content-Security-Policy", "img-src *"),
                ("Content-Security-Policy-Report-Only", "img-src 'none'"),
            ]
        );
        using NetworkPage page = _network.Open(FrameSites.Top);

        Assert.Equal(["https://b.test/"], Loaded.Distinct());
    }

    [Fact]
    public void A_meta_element_counts_from_its_place_on()
    {
        using NetworkPage page = _network.OpenHtml(
            "<!doctype html><head><link rel=stylesheet href=https://cdn.test/a>"
                + "<script>console.log(1)</script><style>p { color: red }</style>"
                + "<meta http-equiv=Content-Security-Policy content=\"default-src 'none'; frame-ancestors 'none'; sandbox\">"
                + "<link rel=stylesheet href=https://cdn.test/b><script>console.log(2)</script><style>p { margin: 7px }</style></head>"
                + "<body><p>a<img src=https://cdn.test/c>",
            FrameSites.Top
        );

        Assert.Equal(["https://cdn.test/a"], Loaded);
        Assert.Equal(["1"], page.Log);
        Assert.Equal("rgb(255, 0, 0) 16px", Style(page, "p", "color", "marginTop"));
    }

    // Reads computed values where the page's own scripts may not run.
    private static string Style(NetworkPage page, string selector, params string[] names) =>
        string.Join(
            ' ',
            names.Select(name => page.Eval($"String(getComputedStyle(document.querySelector('{selector}')).{name})"))
        );

    [Fact]
    public void A_meta_element_of_a_script_counts_for_what_comes_later()
    {
        _network.Give("https://cdn.test/a.js", "text/javascript", "console.log('file')");
        using NetworkPage page = _network.OpenHtml(
            """
            <!doctype html><head><style>p { color: red }</style></head><body style="margin: 3px"><p>a
            <script>
              const m = document.createElement('meta');
              m.httpEquiv = 'Content-Security-Policy';
              m.content = "default-src 'none'; script-src 'unsafe-inline'";
              document.head.append(m);
              const i = new Image(); i.onerror = () => console.log('image'); i.src = 'https://cdn.test/i';
              const s = document.createElement('style'); s.textContent = 'p { color: blue }'; document.head.append(s);
              document.querySelector('p').setAttribute('style', 'color: green');
              m.remove();
            </script>
            <script src=https://cdn.test/a.js></script>
            <style>p { color: blue }</style><link rel=stylesheet href=https://cdn.test/s><i style="margin-left: 5px">b</i>
            """,
            FrameSites.Top
        );
        page.Rest();

        Assert.Equal(["image"], page.Log);
        Assert.Equal("rgb(255, 0, 0)", Style(page, "p", "color"));
        Assert.Equal("3px", Style(page, "body", "marginTop"));
        Assert.Equal("0px", Style(page, "i", "marginLeft"));
    }

    [Theory]
    [InlineData("script-src 'unsafe-inline'", "element nonce handler link")]
    [InlineData("script-src 'self'", "")]
    [InlineData("script-src 'nonce-n1' 'unsafe-inline'", "nonce")]
    [InlineData("script-src 'unsafe-inline'; script-src-attr 'none'", "element nonce link")]
    [InlineData("script-src 'none'; script-src-attr 'unsafe-inline'", "handler")]
    [InlineData("script-src 'sha256-HASH'", "element")]
    public void Scripts_of_the_markup_need_to_be_allowed(string policy, string ran)
    {
        policy = policy.Replace("HASH", Hash("console.log('element')"), StringComparison.Ordinal);
        using NetworkPage page = Open(
            policy,
            "<script>console.log('element')</script><script nonce=n1>console.log('nonce')</script>"
                + "<a href=\"javascript:console.log('link')\">a</a><p onclick=\"console.log('handler')\">b"
        );
        page.Run("document.querySelector('p').click(); document.querySelector('a').click()");
        page.Rest();

        Assert.Equal(ran, string.Join(' ', page.Log));
    }

    [Fact]
    public void A_handler_is_held_to_the_policies_before_it_whenever_it_runs()
    {
        using NetworkPage page = _network.OpenHtml(
            """
            <!doctype html><head><link rel=stylesheet href=/s onerror="console.log('link')">
            <meta http-equiv=Content-Security-Policy content="script-src 'nonce-n1'">
            <script nonce=n1 src=/none></script></head><body><p onclick="console.log('p')">a
            """,
            FrameSites.Top
        );
        page.Run("document.querySelector('p').click()");
        page.Rest();

        Assert.Equal(["link"], page.Log);
    }

    [Fact]
    public void A_policy_of_a_script_leaves_the_handlers_that_are_there()
    {
        using NetworkPage page = _network.OpenHtml(
            """
            <!doctype html><head></head><body><p onclick="console.log('old')">a</p><i onclick="console.log('markup')">b</i>
            <script>
              const m = document.createElement('meta');
              m.httpEquiv = 'Content-Security-Policy';
              m.content = "script-src 'none'";
              document.head.append(m);
              document.querySelector('i').setAttribute('onclick', "console.log('new')");
            </script>
            <b onclick="console.log('later')">c</b>
            """,
            FrameSites.Top
        );
        page.Run("for (const name of ['p', 'i', 'b']) document.querySelector(name).click()");
        page.Rest();

        Assert.Equal(["old"], page.Log);
    }

    private static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void The_hash_of_an_address_is_of_all_of_it()
    {
        // Of "javascript:console.log(1)".
        string hash = Hash("javascript:console.log(1)");
        using NetworkPage page = Open(
            $"script-src 'unsafe-hashes' 'sha256-{hash}'",
            "<a href='javascript:console.log(1)'>a</a><a href='javascript:console.log(2)'>b</a>"
        );
        page.Run("document.querySelectorAll('a').forEach(a => a.click())");
        page.Rest();

        Assert.Equal(["1"], page.Log);
    }

    [Theory]
    [InlineData("javascript:console.log(%22a%22)", true)]
    [InlineData("javascript:console.log(\"a\")", false)]
    public void The_hash_of_an_address_is_of_its_text_before_it_is_decoded(string hashed, bool runs)
    {
        using NetworkPage page = Open(
            $"script-src 'unsafe-hashes' 'sha256-{Hash(hashed)}'",
            "<a href='javascript:console.log(%22a%22)'>a</a>"
        );
        page.Run("document.querySelector('a').click()");
        page.Rest();

        Assert.Equal(runs ? ["a"] : [], page.Log);
    }

    [Theory]
    [InlineData("script-src 'unsafe-hashes' 'sha256-HASH'")]
    [InlineData("")]
    public void The_code_of_an_address_is_that_of_what_is_hashed(string policy)
    {
        using NetworkPage page = Open(
            policy.Replace("HASH", Hash("javascript://a/b%0aconsole.log(2)"), StringComparison.Ordinal),
            "<a href='javascript://a/%0aconsole.log(1)//../../b%0aconsole.log(2)'>a</a>"
        );
        page.Run("document.querySelector('a').click()");
        page.Rest();

        Assert.Equal(["2"], page.Log);
    }

    [Fact]
    public void A_trusted_script_may_bring_others_of_its_own()
    {
        _network.Give(Cdn + "a", "text/javascript", "console.log('brought')");
        _network.Give(Cdn + "b", "text/javascript", "console.log('written')");
        _network.Give(Cdn + "m", "text/javascript", "console.log('module')");
        using NetworkPage page = Open(
            "script-src 'nonce-n1' 'strict-dynamic' https:",
            """
            <script src=https://cdn.test/b></script>
            <script nonce=n1>
              const s = document.createElement('script'); s.src = 'https://cdn.test/a'; document.head.append(s);
              document.write('<script src="https://cdn.test/b"><\/script>');
              import('https://cdn.test/m');
            </script>
            """
        );

        Assert.Equal(["brought", "module"], page.Log.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void What_a_module_imports_is_held_to_the_policy()
    {
        _network.Give("https://site.test/m", "text/javascript", "import 'https://cdn.test/a'; console.log('ran')");
        using NetworkPage page = Open(
            "script-src 'self' 'unsafe-inline'",
            "<script type=module src=/m onerror=\"console.log('error')\"></script>"
                + "<script>import('https://cdn.test/b').catch(e => console.log(e.name))</script>"
        );

        Assert.Equal(["error", "TypeError"], page.Log.OrderBy(line => line == "TypeError"));
        Assert.Equal(["https://site.test/m"], Loaded);
    }

    [Theory]
    [InlineData("<link rel=modulepreload href=/dep>")]
    [InlineData("<script type=module src=/dep></script>")]
    public void A_module_refused_to_one_element_is_there_for_another(string refused)
    {
        _network.Give("https://site.test/main", "text/javascript", "import '/dep'; console.log('main')");
        _network.Give("https://site.test/dep", "text/javascript", "console.log('dep')");
        using NetworkPage page = Open("script-src 'nonce-n1'", refused + "<script type=module nonce=n1 src=/main></script>");

        Assert.Equal(["dep", "main"], page.Log);
    }

    [Fact]
    public void A_module_that_is_there_runs_only_for_an_element_that_may_have_it()
    {
        _network.Give(Cdn + "a", "text/javascript", "console.log('ran')");
        using NetworkPage page = Open(
            "script-src 'nonce-n1' 'strict-dynamic'",
            "<link rel=modulepreload href=https://cdn.test/a><script type=module src=https://cdn.test/a></script>"
        );

        Assert.Empty(page.Log);
        Assert.Single(page.Issues, issue => issue.Message.Contains(Refused("script-src-elem"), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("style-src 'unsafe-inline'", "rgb(255, 0, 0) 7px 9px")]
    [InlineData("style-src 'self'", "rgb(0, 0, 0) 0px 9px")]
    [InlineData("style-src 'self'; style-src-attr 'unsafe-inline'", "rgb(0, 0, 0) 7px 9px")]
    [InlineData("style-src 'none'; style-src-elem 'nonce-n1'", "rgb(255, 0, 0) 0px 9px")]
    public void Styles_of_the_markup_need_to_be_allowed(string policy, string seen)
    {
        using NetworkPage page = Open(
            policy,
            "<script></script><style nonce=n1>div { color: red }</style><div style='padding:7px'>a</div>"
        );
        page.Run("document.querySelector('div').style.marginTop = '9px'");
        page.Rest();

        Assert.Equal(seen, Style(page, "div", "color", "paddingTop", "marginTop"));
    }

    [Fact]
    public void A_script_styles_through_the_object_model_and_not_by_text()
    {
        using NetworkPage page = Open("style-src 'self'", "<script></script><div>a</div><p>b</p><i>c</i>");
        page.Run(
            """
            document.querySelector('div').style.cssText = 'color: red';
            document.querySelector('p').setAttribute('style', 'color: red');
            document.querySelector('i').style.color = 'red';
            document.body.append(document.querySelector('i').cloneNode(true));
            const sheet = new CSSStyleSheet(); sheet.replaceSync('p { padding-top: 5px }'); document.adoptedStyleSheets = [sheet];
            """
        );
        page.Rest();

        Assert.Equal("rgb(255, 0, 0)", Style(page, "div", "color"));
        Assert.Equal("rgb(0, 0, 0) 5px", Style(page, "p", "color", "paddingTop"));
        Assert.Equal("rgb(255, 0, 0)", Style(page, "i:last-child", "color"));
        Assert.Equal("", page.Eval("document.querySelector('p').style.color"));
    }

    [Fact]
    public void A_refused_request_of_a_script_fails()
    {
        using NetworkPage page = Open(
            "connect-src 'self'",
            """
            <script>
              fetch('https://cdn.test/a').catch(e => console.log(e.name));
              fetch('data:,a').catch(e => console.log(e.name));
              fetch('https://cdn.test/a').catch(e => console.log(e.name));
              const x = new XMLHttpRequest(); x.onerror = () => console.log('xhr', x.status); x.open('GET', 'https://cdn.test/x'); x.send();
              console.log(navigator.sendBeacon('https://cdn.test/b', 'a'));
              fetch('/own').then(r => console.log(r.status));
            </script>
            """
        );

        Assert.Equal(["404", "TypeError", "TypeError", "TypeError", "true", "xhr 0"], page.Log.Order(StringComparer.Ordinal));
        Assert.Equal(["https://site.test/own"], Loaded);
        Assert.Equal(4, page.Issues.Count(issue => issue.Message.Contains(Refused("connect-src"), StringComparison.Ordinal)));
    }

    [Fact]
    public void A_font_of_a_script_is_held_to_the_policy()
    {
        using NetworkPage page = Open(
            "font-src 'self'",
            "<script>new FontFace('f', 'url(https://cdn.test/f)').load().catch(e => console.log(e.name))</script>"
        );

        Assert.Equal(["NetworkError"], page.Log);
        Assert.Empty(Loaded);
    }

    [Theory]
    [InlineData("base-uri 'self'", "https://site.test/a")]
    [InlineData("base-uri cdn.test", "https://cdn.test/a")]
    [InlineData("default-src 'none'; img-src *", "https://cdn.test/a")]
    public void The_base_needs_to_be_allowed(string policy, string asked)
    {
        using NetworkPage page = Open(policy, "<base href=https://cdn.test/><img src=a>");

        Assert.Equal([asked], Loaded.Distinct());
    }

    [Theory]
    [InlineData("form-action 'self'", 0)]
    [InlineData("form-action cdn.test", 1)]
    [InlineData("default-src 'none'", 1)]
    public void A_form_goes_where_the_policy_says(string policy, int asked)
    {
        using NetworkPage page = Open(policy, "<script></script><form action=https://cdn.test/a method=post></form>");
        page.Run("document.querySelector('form').submit()");
        page.Rest();

        Assert.Equal(asked, page.Asked.Count);
        if (asked == 0)
            Assert.Single(page.Issues, issue => issue.Message.Contains("(form-action)", StringComparison.Ordinal));
    }

    [Fact]
    public void A_redirect_is_held_to_the_policy_too()
    {
        foreach (string name in (string[])["good", "bad"])
            _network.Give(
                "https://site.test/" + name,
                _ =>
                    FakeNetwork.Answer(
                        name == "good" ? "https://cdn.test/other" : "https://else.test/x",
                        "text/javascript",
                        Encoding.UTF8.GetBytes($"console.log('{name}')")
                    )
            );
        using NetworkPage page = Open(
            "script-src 'self' https://cdn.test/only",
            "<script src=/good></script><script src=/bad></script>"
        );

        Assert.Equal(["good"], page.Log);
        Func<string, bool> mayGo = _network.Requests.Single(asked => asked.Address == "https://site.test/good").MayRedirectTo!;
        Assert.Equal([true, false], [mayGo("https://cdn.test/b"), mayGo("https://else.test/")]);
    }

    [Theory]
    [InlineData("<link rel=preload as=script href=/a><script nonce=n1 src=/a></script>")]
    [InlineData("<script nonce=n1 src=/a></script><script src=/a></script>")]
    [InlineData("<script src=/a></script><script nonce=n1 src=/a></script>")]
    public void Those_held_to_different_sources_share_a_request(string html)
    {
        _network.Give(
            "https://site.test/a",
            _ => FakeNetwork.Answer(Cdn + "b", "text/javascript", Encoding.UTF8.GetBytes("console.log('ran')"))
        );
        using NetworkPage page = Open("script-src 'self' 'nonce-n1'", html);

        Assert.Equal(["ran"], page.Log);
        Assert.Equal(["https://site.test/a"], Loaded);
    }

    [Theory]
    [InlineData("srcdoc=\"MARKUP\"")]
    [InlineData("src=\"data:text/html,MARKUP\"")]
    public void A_frame_whose_markup_the_page_gives_is_held_to_its_policies(string attribute)
    {
        using NetworkPage page = Open(
            "img-src 'self'; script-src 'none'",
            "<body><iframe "
                + attribute.Replace(
                    "MARKUP",
                    "<script>console.log(1)</script><img src=https://cdn.test/a><img src=https://site.test/b>",
                    StringComparison.Ordinal
                )
                + "></iframe>"
        );

        Assert.Empty(page.Log);
        Assert.Equal(["https://site.test/b"], Loaded.Distinct());
    }

    [Fact]
    public void The_page_around_a_text_keeps_its_own_style()
    {
        using NetworkPage page = Open("default-src 'self'; frame-src data:", "<iframe src='data:text/plain,a'></iframe>");

        WebPage frame = Assert.Single(page.View.FramePages);
        Assert.Empty(frame.Report.Items);
    }

    [Fact]
    public void A_page_without_a_script_keeps_the_policy_of_its_markup_once_it_is_loaded()
    {
        using NetworkPage page = _network.OpenHtml(
            "<!doctype html><head><meta http-equiv=Content-Security-Policy content=\"form-action 'none'\"></head>"
                + "<body style='margin:0'><form action=https://cdn.test/><button style='width:100px;height:50px'>a</button></form>",
            FrameSites.Top
        );
        page.Rest();
        WebInteraction.Click(page.View, (10, 10));
        page.Rest();

        Assert.Empty(page.Asked);
    }

    [Fact]
    public void A_policy_that_has_no_room_lets_nothing_through()
    {
        using NetworkPage page = Open(string.Join(',', Enumerable.Repeat("img-src *", 100)), "<img src=https://cdn.test/a>");

        Assert.Empty(Loaded);
    }

    [Fact]
    public void A_page_without_a_policy_is_held_to_nothing()
    {
        using NetworkPage page = _network.OpenHtml(
            "<!doctype html><script></script><img src=https://cdn.test/a><p style='color:red'>a"
        );

        NetworkRequest asked = Assert.Single(_network.Requests, request => request.Address == Cdn + "a");
        Assert.Null(asked.MayRedirectTo);
        Assert.Equal("rgb(255, 0, 0)", Style(page, "p", "color"));
    }
}
