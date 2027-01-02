using Darkraise.Scripting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Whether the scripts of a page may make code from text. The texts of the refusals are Chrome's.
[Trait("Category", "Webview")]
public sealed class WebPageTextCodeTests
{
    private const string Report =
        "try { console.log(eval('1+1'), new Function('return 3')()) } catch (e) { console.log(String(e).trim()) }";

    private const string ByPolicy =
        "EvalError: Evaluating a string as JavaScript violates the following Content Security Policy directive because 'unsafe-eval' is not an allowed source of script: ";

    private const string ByTrustedTypes =
        "EvalError: Evaluating a string as JavaScript violates this document's Trusted Type assignment requirements.";

    private readonly FakeNetwork _network = new();

    // What lets the scripts of these pages run, which stand in their markup.
    private const string Runs = "; script-src-elem 'unsafe-inline'";

    private NetworkPage Open(string html, params (string Name, string Value)[] headers) =>
        _network
            .Give(
                FrameSites.Top,
                "text/html",
                "<!doctype html>" + html,
                headers: [.. headers.Select(header => (header.Name, header.Value.Replace(",", Runs + ",") + Runs))]
            )
            .Open(FrameSites.Top);

    [Theory]
    [InlineData("img-src 'self'", null)]
    [InlineData("script-src-attr 'self'", null)]
    [InlineData("script-src 'unsafe-eval'", null)]
    [InlineData("SCRIPT-SRC 'Unsafe-Eval'", null)]
    [InlineData("default-src 'none'; script-src 'self' 'unsafe-eval'", null)]
    [InlineData("default-src 'unsafe-eval'", null)]
    [InlineData("script-src 'unsafe-eval'; script-src 'self'", null)]
    [InlineData("script-src 'self'; script-src 'unsafe-eval'", "script-src 'self'")]
    [InlineData("script-src 'self'  https://cdn.test ; img-src *", "script-src 'self'  https://cdn.test")]
    [InlineData("script-src 'wasm-unsafe-eval'", "script-src 'wasm-unsafe-eval'")]
    [InlineData("default-src *; script-src 'self'", "script-src 'self'")]
    [InlineData("default-src 'self' 'unsafe-inline'", "default-src 'self' 'unsafe-inline'")]
    [InlineData("script-src", "script-src")]
    [InlineData("script-src 'unsafe-eval', script-src 'none'", "script-src 'none'")]
    public void The_policies_of_the_server_say_it(string policy, string? directive)
    {
        using NetworkPage page = Open($"<script>{Report}</script>", ("Content-Security-Policy", policy));

        Assert.Equal([directive is null ? "2 3" : ByPolicy + directive + "\"."], page.Log);
        Assert.Equal(directive is null ? [] : [ByPolicy + directive + "\"."], page.Issues.Select(issue => issue.Message));
    }

    [Theory]
    [InlineData("require-trusted-types-for 'script'")]
    [InlineData("require-trusted-types-for 'script'; script-src 'unsafe-eval'")]
    [InlineData("script-src 'self'; require-trusted-types-for 'script'")]
    public void Text_that_has_to_be_checked_becomes_no_code(string policy)
    {
        using NetworkPage page = Open($"<script>{Report}</script>", ("Content-Security-Policy", policy));

        Assert.Equal([ByTrustedTypes], page.Log);
    }

    private const string Made =
        "const ok = { createHTML: s => s + '!', createScript: (s, ...a) => s + a.join(''), createScriptURL: s => s }, q = trustedTypes.createPolicy('a', ok);"
        + "const T = f => { try { return String(f()) } catch (e) { return String(e).trim() } };";

    [Theory]
    [InlineData("eval(q.createScript('1+1'))", "2")]
    [InlineData("(0, eval)(q.createScript('1+', 2))", "3")]
    [InlineData("(() => { let here = 7; return eval(q.createScript('here')) })()", "7")]
    [InlineData("eval('1')", ByTrustedTypes)]
    [InlineData("new Function(q.createScript('return 4'))", ByTrustedTypes)]
    [InlineData("typeof eval(q.createHTML('1'))", "object")]
    [InlineData("(setTimeout(q.createScript('1')), 1)", "1")]
    [InlineData(
        "setTimeout('1')",
        "TypeError: Failed to execute 'setTimeout' on 'Window': This document requires 'TrustedScript' assignment."
    )]
    [InlineData(
        "trustedTypes.createPolicy('a', ok)",
        "TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Policy with name \"a\" already exists."
    )]
    [InlineData(
        "trustedTypes.createPolicy('zz', ok)",
        "TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Policy \"zz\" disallowed."
    )]
    public void A_text_that_a_policy_of_the_page_made_becomes_code(string script, string expected)
    {
        using NetworkPage page = Open(
            $"<script>{Made} console.log(T(() => {script}))</script>",
            ("Content-Security-Policy", "require-trusted-types-for 'script'; trusted-types a a2")
        );

        Assert.Equal([expected], page.Log);
    }

    [Fact]
    public void A_checked_text_becomes_no_code_where_no_text_may()
    {
        using NetworkPage page = Open(
            $"<script>{Made} console.log(T(() => eval(q.createScript('1'))), setTimeout(q.createScript('1')))</script>",
            ("Content-Security-Policy", "require-trusted-types-for 'script'; script-src 'unsafe-inline'")
        );

        Assert.Equal([ByPolicy + "script-src 'unsafe-inline'\". 0"], page.Log);
    }

    private static string Requires(string what, string kind) =>
        $"TypeError: Failed to {what}: This document requires 'Trusted{kind}' assignment";

    // The places in which Chrome takes no plain text, and the name it gives the page's default policy for each.
    public static TheoryData<string, string, string, string> Places =>
        new()
        {
            { "E('div').innerHTML = 'x'", "set the 'innerHTML' property on 'Element'", "HTML", "Element innerHTML" },
            { "E('div').innerHTML = null", "set the 'innerHTML' property on 'Element'", "HTML", "Element innerHTML" },
            {
                "E('div').innerHTML = q.createScript('x')",
                "set the 'innerHTML' property on 'Element'",
                "HTML",
                "Element innerHTML"
            },
            { "E('div').outerHTML = 'x'", "set the 'outerHTML' property on 'Element'", "HTML", "Element outerHTML" },
            {
                "E('div').attachShadow({ mode: 'open' }).innerHTML = 'x'",
                "set the 'innerHTML' property on 'ShadowRoot'",
                "HTML",
                "ShadowRoot innerHTML"
            },
            {
                "E('div').insertAdjacentHTML('beforeend', 'x')",
                "execute 'insertAdjacentHTML' on 'Element'",
                "HTML",
                "Element insertAdjacentHTML"
            },
            { "E('div').setHTMLUnsafe('x')", "execute 'setHTMLUnsafe' on 'Element'", "HTML", "Element setHTMLUnsafe" },
            {
                "new DOMParser().parseFromString('x', 'text/html')",
                "execute 'parseFromString' on 'DOMParser'",
                "HTML",
                "DOMParser parseFromString"
            },
            {
                "document.createRange().createContextualFragment('x')",
                "execute 'createContextualFragment' on 'Range'",
                "HTML",
                "Range createContextualFragment"
            },
            { "document.write('x')", "execute 'write' on 'Document'", "HTML", "Document write" },
            { "document.writeln(q.createHTML('x'), 'y')", "execute 'writeln' on 'Document'", "HTML", "Document writeln" },
            {
                "E('iframe').srcdoc = 'x'",
                "set the 'srcdoc' property on 'HTMLIFrameElement'",
                "HTML",
                "HTMLIFrameElement srcdoc"
            },
            {
                "E('iframe').setAttribute('srcdoc', 'x')",
                "execute 'setAttribute' on 'Element'",
                "HTML",
                "HTMLIFrameElement srcdoc"
            },
            { "E('script').src = 'x'", "set the 'src' property on 'HTMLScriptElement'", "ScriptURL", "HTMLScriptElement src" },
            {
                "E('script').setAttribute('SRC', 'x')",
                "execute 'setAttribute' on 'Element'",
                "ScriptURL",
                "HTMLScriptElement src"
            },
            {
                "E('script').setAttributeNS(null, 'src', 'x')",
                "execute 'setAttributeNS' on 'Element'",
                "ScriptURL",
                "HTMLScriptElement src"
            },
            {
                "a = document.createAttribute('src'), a.value = 'x', E('script').setAttributeNode(a)",
                "execute 'setAttributeNode' on 'Element'",
                "ScriptURL",
                "HTMLScriptElement src"
            },
            {
                "a = E('script'), a.setAttribute('src', q.createScriptURL('y')), a.getAttributeNode('src').value = 'x'",
                "set the 'value' property on 'Attr'",
                "ScriptURL",
                "HTMLScriptElement src"
            },
            {
                "document.createElementNS('http://www.w3.org/2000/svg', 'script').setAttribute('href', 'x')",
                "execute 'setAttribute' on 'Element'",
                "ScriptURL",
                "SVGScriptElement href"
            },
            { "E('script').text = 'x'", "set the 'text' property on 'HTMLScriptElement'", "Script", "HTMLScriptElement text" },
            {
                "E('script').textContent = 'x'",
                "set the 'textContent' property on 'HTMLScriptElement'",
                "Script",
                "HTMLScriptElement textContent"
            },
            {
                "E('script').innerText = 'x'",
                "set the 'innerText' property on 'HTMLScriptElement'",
                "Script",
                "HTMLScriptElement innerText"
            },
            { "E('div').setAttribute('onclick', 'x')", "execute 'setAttribute' on 'Element'", "Script", "Element onclick" },
            { "setTimeout('x')", "execute 'setTimeout' on 'Window'", "Script", "Window setTimeout" },
        };

    [Theory]
    [MemberData(nameof(Places))]
    public void A_place_for_checked_text_takes_no_other(string script, string what, string kind, string sink)
    {
        const string Make =
            "const E = n => document.createElement(n), p = E('p'); let a, asked = []; Object.getPrototypeOf(q.createHTML('')).toString = () => 'y';";
        (string, string) header = ("Content-Security-Policy", "require-trusted-types-for 'script'");

        using NetworkPage refused = Open($"<body><script>{Made}{Make} console.log(T(() => ({script})))</script>", header);
        using NetworkPage failed = Open(
            $"<body><script>{Made}{Make} trustedTypes.createPolicy('default', {{}}); console.log(T(() => ({script})))</script>",
            header
        );
        using NetworkPage asked = Open(
            $"<body><script>{Made}{Make} f = (x, t, s) => (asked.push(t + ' ' + s), x);"
                + $"trustedTypes.createPolicy('default', {{ createHTML: f, createScript: f, createScriptURL: f }}); T(() => ({script})); console.log(asked)</script>",
            header
        );
        using NetworkPage free = Open($"<body><script>{Made}{Make} T(() => ({script})); console.log(1)</script>");

        Assert.Equal([Requires(what, kind) + "."], refused.Log);
        Assert.Equal([Requires(what, kind) + " and the 'default' policy failed to execute."], failed.Log);
        Assert.Equal([$"Trusted{kind} {sink}"], asked.Log);
        Assert.Equal(["1"], free.Log);
    }

    [Theory]
    [InlineData("E('div').setAttribute('title', 'x')")]
    [InlineData("E('div').setAttribute('onfoo', 'x')")]
    [InlineData("E('img').src = 'x'")]
    [InlineData("E('div').textContent = 'x'")]
    [InlineData("E('div').toggleAttribute('onclick')")]
    [InlineData("E('div').innerHTML = q.createHTML('x')")]
    [InlineData("E('script').src = q.createScriptURL('x')")]
    [InlineData("E('script').text = q.createScript('x')")]
    public void Any_other_place_takes_plain_text(string script)
    {
        using NetworkPage page = Open(
            $"<script>{Made} const E = n => document.createElement(n); console.log(T(() => ({script}, 'ok')))</script>",
            ("Content-Security-Policy", "require-trusted-types-for 'script'")
        );

        Assert.Equal(["ok"], page.Log);
    }

    [Theory]
    [InlineData("s.append('hit += 1')", "", "hit += 1")]
    [InlineData("s.text = q.createScript('hit += 1')", "1", null)]
    [InlineData("s.text = q.createScript('hit += 1'); s.firstChild.data += ';hit += 2'", "", "hit += 1;hit += 2")]
    [InlineData("s.text = q.createScript('hit += 1'); s.append(';hit += 2')", "", "hit += 1;hit += 2")]
    [InlineData("s.text = q.createScript('hit += 1'); s.firstChild.data = 'hit += 1'", "1", null)]
    [InlineData("s.append('hit += 1'); s.type = 'module'", "", "hit += 1")]
    [InlineData("s.textContent = q.createScript('hit += 1'); s = s.cloneNode(true)", "", "hit += 1")]
    [InlineData("s.text = q.createScript('hit += 1'); s.append('')", "1", null)]
    [InlineData("s = document.createRange().createContextualFragment(q.createHTML('<p><script>hit += 1<\\/script>'))", "1", null)]
    public void The_code_of_a_script_is_checked_again_as_it_goes_in(string script, string run, string? checkedCode)
    {
        (string, string) header = ("Content-Security-Policy", "require-trusted-types-for 'script'");
        string markup(string more) =>
            $"<body><script>{Made} let hit = '', asked = []; {more} let s = document.createElement('script'); {script}; document.body.append(s);"
            + "setTimeout(() => { console.log(hit); console.log(asked) }, 5)</script>";
        using NetworkPage refused = Open(markup(""), header);
        using NetworkPage asked = Open(
            markup(
                "trustedTypes.createPolicy('default', { createScript: (x, t, k) => (asked.push(x, t, k), x.includes('1') ? 'hit += 3' : null) });"
            ),
            header
        );
        refused.Advance(10);
        asked.Advance(10);

        Assert.Equal([run, ""], refused.Log);
        Assert.Equal(checkedCode is null ? [run, ""] : ["3", $"{checkedCode},TrustedScript,HTMLScriptElement text"], asked.Log);
    }

    [Fact]
    public void A_script_of_a_contextual_fragment_runs_once_it_is_in_the_page()
    {
        using NetworkPage page = Open(
            "<body><script>f = document.createRange().createContextualFragment('<p><script>console.log(1, document.currentScript.parentNode.localName)<\\/script>');"
                + "console.log(0); document.body.append(f); console.log(2); p = document.querySelector('p'); p.remove(); document.body.append(p)</script>"
        );

        Assert.Equal(["0", "1 p", "2"], page.Log);
    }

    [Fact]
    public void What_a_trusted_text_is_for_does_not_follow_its_prototype()
    {
        using NetworkPage page = Open(
            $"<script>{Made} const u = q.createScriptURL('<b>'); Object.setPrototypeOf(u, TrustedHTML.prototype);"
                + "console.log(trustedTypes.isHTML(u), trustedTypes.isScriptURL(u), T(() => document.createElement('p').innerHTML = u))</script>",
            ("Content-Security-Policy", "require-trusted-types-for 'script'")
        );

        Assert.Equal(["false true TypeError: Illegal invocation"], page.Log);
    }

    [Fact]
    public void Policies_without_end_let_no_name_through()
    {
        using NetworkPage page = Open(
            $"<head><script>{Made} for (let i = 0; i < 40; i++) {{ const m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy';"
                + " m.content = 'trusted-types b ' + String(i).repeat(4000); document.head.append(m) }"
                + "console.log(T(() => trustedTypes.createPolicy('b', ok)))</script>"
        );

        Assert.Equal(
            ["TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Policy \"b\" disallowed."],
            page.Log
        );
    }

    [Theory]
    [InlineData(
        "[q.name, q, q instanceof TrustedTypePolicy, trustedTypes]",
        "a,[object TrustedTypePolicy],true,[object TrustedTypePolicyFactory]"
    )]
    [InlineData(
        "(h => [h, h.toJSON(), h instanceof TrustedHTML, Object.prototype.toString.call(h), JSON.stringify(h)])(q.createHTML('<b>'))",
        "<b>!,<b>!,true,[object TrustedHTML],\"<b>!\""
    )]
    [InlineData("(d => (d.innerHTML = q.createHTML('<i>'), d.innerHTML))(document.createElement('div'))", "<i>!</i>")]
    [InlineData(
        "[trustedTypes.isHTML(q.createHTML('x')), trustedTypes.isHTML('x'), trustedTypes.isScript(q.createScript('x')), trustedTypes.isScriptURL(q.createScript('x'))]",
        "true,false,true,false"
    )]
    [InlineData(
        "[trustedTypes.emptyHTML === trustedTypes.emptyHTML, trustedTypes.emptyScript instanceof TrustedScript, trustedTypes.defaultPolicy]",
        "true,true,"
    )]
    [InlineData(
        "[['script', 'src'], ['div', 'onclick'], ['iframe', 'srcdoc'], ['div', 'id']].map(a => trustedTypes.getAttributeType(...a))",
        "TrustedScriptURL,TrustedScript,TrustedHTML,"
    )]
    [InlineData(
        "[['div', 'innerHTML'], ['script', 'text'], ['script', 'src'], ['div', 'x']].map(a => trustedTypes.getPropertyType(...a))",
        "TrustedHTML,TrustedScript,TrustedScriptURL,"
    )]
    [InlineData("trustedTypes.createPolicy('a', ok).name", "a")]
    [InlineData("(trustedTypes.createPolicy('default', ok), trustedTypes.defaultPolicy.name)", "default")]
    [InlineData(
        "trustedTypes.createPolicy('default', ok), trustedTypes.createPolicy('default', ok)",
        "TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Policy with name \"default\" already exists."
    )]
    [InlineData(
        "trustedTypes.createPolicy('b', {}).createHTML('x')",
        "TypeError: Failed to execute 'createHTML' on 'TrustedTypePolicy': Policy b's TrustedTypePolicyOptions did not specify a 'createHTML' member."
    )]
    [InlineData(
        "trustedTypes.createPolicy('b', { createHTML: 5 })",
        "TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Failed to read the 'createHTML' property from 'TrustedTypePolicyOptions': The given value is not a function."
    )]
    [InlineData("trustedTypes.createPolicy('b', { createHTML: () => null }).createHTML('x')", "")]
    [InlineData("new TrustedHTML('x')", "TypeError: Failed to construct 'TrustedHTML': Illegal constructor")]
    [InlineData("new Function('a', q.createScript('return a'))(5)", "5")]
    public void A_page_makes_policies_for_its_texts(string script, string expected)
    {
        using NetworkPage page = Open($"<script>{Made} console.log(T(() => {script}))</script>");

        Assert.Equal([expected], page.Log);
    }

    [Fact]
    public void Every_header_counts_but_one_that_only_reports()
    {
        using NetworkPage page = Open(
            $"<script>{Report}</script>",
            ("Content-Security-Policy", "script-src 'unsafe-eval'"),
            ("content-security-policy", "default-src 'self'"),
            ("Content-Security-Policy-Report-Only", "require-trusted-types-for 'script'")
        );
        Assert.Equal([ByPolicy + "default-src 'self'\"."], page.Log);

        using NetworkPage free = Open($"<script>{Report}</script>", ("Content-Security-Policy-Report-Only", "script-src 'none'"));
        Assert.Equal(["2 3"], free.Log);
    }

    [Theory]
    [InlineData(
        "<head><meta http-equiv=content-security-policy content=\"script-src 'self'; script-src-elem 'unsafe-inline'\">",
        false
    )]
    [InlineData(
        "<head><meta http-equiv=Content-Security-Policy-Report-Only content=\"script-src 'self'; script-src-elem 'unsafe-inline'\">",
        true
    )]
    [InlineData("<head><meta name=Content-Security-Policy content=\"script-src 'self'; script-src-elem 'unsafe-inline'\">", true)]
    [InlineData(
        "<head></head><body><div><meta http-equiv=Content-Security-Policy content=\"script-src 'self'; script-src-elem 'unsafe-inline'\"></div>",
        true
    )]
    public void A_meta_element_of_the_head_says_it_too(string html, bool isAllowed)
    {
        using NetworkPage page = Open($"{html}<script>{Report}</script>");

        Assert.Equal([isAllowed ? "2 3" : ByPolicy + "script-src 'self'\"."], page.Log);
    }

    [Fact]
    public void A_meta_element_counts_for_what_comes_after_it()
    {
        using NetworkPage page = Open(
            $"<head><script>{Report}</script><meta http-equiv=Content-Security-Policy content=\"script-src 'none'; script-src-elem 'unsafe-inline'\"><script>{Report}</script>"
        );

        Assert.Equal(["2 3", ByPolicy + "script-src 'none'\"."], page.Log);
    }

    [Fact]
    public void A_meta_element_that_a_script_puts_into_the_head_counts_and_stays()
    {
        using NetworkPage page = Open($"<head><script></script>");
        page.Run(Report);
        page.Run(
            "var m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy'; m.content = \"script-src 'self'; script-src-elem 'unsafe-inline'\"; document.body.append(m)"
        );
        page.Run(Report);
        page.Run("document.head.append(m); m.remove()");
        page.Run(Report);

        Assert.Equal(["2 3", "2 3", ByPolicy + "script-src 'self'\"."], page.Log);
    }

    [Fact]
    public void The_report_names_a_refusal_once()
    {
        using NetworkPage page = Open(
            "<script>\ntry { eval('1') } catch {}</script><script>eval('1')</script><script>new Function('')</script><script>setTimeout('1')</script>",
            ("Content-Security-Policy", "script-src 'self'")
        );
        page.Rest();

        PageReportItem item = Assert.Single(page.View.Report.Items);
        Assert.Equal((PageIssueKind.Script, ByPolicy + "script-src 'self'\"."), (item.Kind, item.Message));
        Assert.Equal("page.html:2:7", item.Location);
    }

    [Theory]
    [InlineData("srcdoc=\"<script>REPORT</script>\"")]
    [InlineData("src=\"data:text/html,<script>REPORT</script>\"")]
    public void A_frame_whose_markup_the_page_gives_has_its_policies(string attribute)
    {
        string frame =
            $"<iframe {attribute.Replace("REPORT", Report, StringComparison.Ordinal).Replace("+", "%2B", StringComparison.Ordinal)}></iframe>";
        frame = attribute.StartsWith("srcdoc", StringComparison.Ordinal)
            ? frame.Replace("%2B", "+", StringComparison.Ordinal)
            : frame;

        using NetworkPage free = Open($"<body>{frame}");
        free.Rest();
        Assert.Equal(["2 3"], free.Log);

        using NetworkPage page = Open($"<body>{frame}", ("Content-Security-Policy", "script-src 'none'"));
        page.Rest();
        Assert.Equal([ByPolicy + "script-src 'none'\"."], page.Log);

        using NetworkPage marked = Open(
            $"<head><meta http-equiv=Content-Security-Policy content=\"script-src 'none'; script-src-elem 'unsafe-inline'\"></head><body>{frame}"
        );
        marked.Rest();
        Assert.Equal([ByPolicy + "script-src 'none'\"."], marked.Log);
    }

    [Fact]
    public void A_frame_of_a_server_has_its_own_policies()
    {
        _network.Html(FrameSites.Other, $"<!doctype html><script>{Report}</script>");
        using NetworkPage page = Open(
            $"<body><iframe src='{FrameSites.Other}'></iframe>",
            ("Content-Security-Policy", "script-src 'none'")
        );
        page.Rest();

        Assert.Equal(["2 3"], page.Log);
    }

    [Fact]
    public void A_page_shown_again_has_its_policies()
    {
        using NetworkPage page = Open($"<script>{Report}</script>", ("Content-Security-Policy", "script-src 'self'"));
        _network.Html("https://site.test/next.html", "<!doctype html><script>console.log('next')</script>");
        page.Load(new WebNavigation { Address = "https://site.test/next.html" });

        page.Go(-1);

        string refused = ByPolicy + "script-src 'self'\".";
        Assert.Equal([refused, "next", refused], page.Log);
    }

    [Fact]
    public void Pages_that_are_not_of_the_web_make_no_code_of_text()
    {
        using NetworkPage page = _network.Page();
        Task<WebLoadResult> load = page.View.LoadHtml(
            "<!doctype html><iframe srcdoc=\"<script>console.log(typeof eval)</script>\"></iframe><iframe src='data:text/html,<script>console.log(typeof eval)</script>'></iframe><script>console.log(typeof eval); try { Function('') } catch (e) { console.log(String(e)) }</script>",
            Path.GetTempPath()
        );
        page.Rest();
        Assert.True(load.IsCompletedSuccessfully);

        Assert.Equal(
            ["undefined", "TypeError: Code generation from strings disallowed for this context", "undefined", "undefined"],
            page.Log
        );
    }

    [Fact]
    public void Timers_run_text_as_scripts()
    {
        using NetworkPage page = Open(
            """
            <script>
            var turns = 0;
            (() => { let local = 1; setTimeout('console.log(typeof local, this === window); let kept = 5', 1) })();
            setTimeout('console.log(kept)', 2);
            var id = setInterval('console.log(++turns); if (turns == 3) clearInterval(id)', 10);
            setTimeout({ toString: () => "console.log('object')" }, 40);
            </script>
            """
        );
        for (int i = 0; i < 10; i++)
            page.Advance(10);

        Assert.Equal(["undefined true", "5", "1", "2", "3", "object"], page.Log);
    }

    [Theory]
    [InlineData("script-src 'self'", "0 0")]
    [InlineData(
        "require-trusted-types-for 'script'",
        "TypeError: Failed to execute 'setTimeout' on 'Window': This document requires 'TrustedScript' assignment."
    )]
    public void A_policy_keeps_timers_from_text(string policy, string expected)
    {
        using NetworkPage page = Open(
            "<script>try { console.log(setTimeout('console.log(1)'), setInterval('console.log(2)', 5)) } catch (e) { console.log(String(e)) }</script>",
            ("Content-Security-Policy", policy)
        );
        page.Advance(50);

        Assert.Equal([expected], page.Log);
    }

    [Theory]
    [InlineData("eval('\\n  undefinedName1')", 2, 3)]
    [InlineData("new Function('\\n\\n    undefinedName2')()", 5, 5)]
    [InlineData("eval('a b')", 1, 3)]
    [InlineData("setTimeout('\\n nope3')", 2, 2)]
    [InlineData("setTimeout('a b')", 1, 3)]
    public void The_window_hears_of_an_error_by_its_place_in_the_text(string script, int line, int column)
    {
        using NetworkPage page = Open(
            $"<script>onerror = (message, file, line, column) => {{ console.log(file, line, column); return true }}</script>\n\n<script>  {script}</script>"
        );
        page.Rest();

        Assert.Equal([$"page.html {line} {column}"], page.Log);
    }

    [Theory]
    [InlineData("eval('missing')")]
    [InlineData("eval('a b')")]
    [InlineData("new Function('missing')()")]
    [InlineData("new Function('a b')()")]
    [InlineData("setTimeout('missing')")]
    [InlineData("setTimeout('a b')")]
    [InlineData("setTimeout(new Function('missing'))")]
    [InlineData("eval('setTimeout(\"missing\")')")]
    public void Code_that_a_script_of_another_site_makes_tells_nothing_of_its_errors(string script)
    {
        _network.Give("https://other.test/a.js", "text/javascript", script);
        using NetworkPage page = Open(
            "<script>onerror = (...all) => { console.log(JSON.stringify(all)); return true }</script><script src='https://other.test/a.js'></script>"
        );
        page.Rest();

        Assert.Equal(["""["Script error.","",0,0,null]"""], page.Log);
    }

    [Fact]
    public void Handler_attributes_evaluate_among_their_names()
    {
        using NetworkPage page = Open(
            "<body><button id=b value=v onclick=\"var mine = 1; console.log(eval('value + mine + typeof event'))\">B</button><script></script>"
        );
        page.Run("b.click()");

        Assert.Equal(["v1object"], page.Log);
    }

    [Fact]
    public void Text_without_end_is_held_to_the_limits_of_scripts()
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxTaskAllocation = 5_000_000 } };
        _network.Html(
            FrameSites.Top,
            "<!doctype html><script>onerror = m => console.log(m); setInterval('new Function(\"x\".repeat(1e5))', 10)</script><script>for (let s = '1;'; ; s += s) eval(s)</script>"
        );
        using NetworkPage page = _network.Page(limits: limits);
        page.Load(new WebNavigation { Address = FrameSites.Top });

        Assert.Contains(page.Issues, issue => issue.Kind == PageIssueKind.Limit);
        for (int i = 0; i < 50; i++)
            page.Advance(10);
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
    }

    [Fact]
    public void A_meta_element_holds_for_all_code_while_a_script_after_it_loads()
    {
        const string slow = "https://site.test/slow.js";
        const string async = "https://site.test/async.js";
        const string mine = "https://site.test/mine.js";
        _network
            .Give(async, "text/javascript", Told("async"))
            .Give(slow, "text/javascript", Told("slow"))
            .Give(mine, "text/javascript", Told("mine"))
            .Hold(async)
            .Hold(slow)
            .Hold(mine);
        _network.Html(
            FrameSites.Top,
            $"""
            <!doctype html><head><script>function told(name) {Braced(Told(null))}
            {Told("first")}
            setTimeout(() => told('early timer'), 5); setTimeout(() => told('timer'), 200);
            setTimeout('console.log("text timer")', 200);
            addEventListener('resize', () => told('event'))</script>
            <script async src={async}></script>
            <script src={mine}></script>
            <meta http-equiv=Content-Security-Policy content="script-src 'self' 'unsafe-inline'">
            <script src={slow}></script>
            """
        );
        using NetworkPage page = _network.Page();
        _ = page.View.LoadAsync(new WebNavigation { Address = FrameSites.Top });
        page.Settle();
        for (int i = 0; i < 10; i++)
            page.Advance(10);
        Assert.Equal(["first made", "early timer made"], page.Log);
        _network.LetGo(mine);
        page.Settle();
        for (int i = 0; i < 12; i++)
            page.Advance(10);
        _network.LetGo(async);
        page.Settle();
        page.Advance(10);
        page.View.SetViewport(500, 500);
        page.Advance(20);
        _network.LetGo(slow);
        page.Settle();
        page.Advance(10);

        Assert.Equal(
            [
                "first made",
                "early timer made",
                "mine made",
                "timer refused",
                "text timer",
                "async refused",
                "event refused",
                "slow refused",
            ],
            page.Log
        );

        static string Told(string? name) =>
            $"try {{ eval('1'); console.log({(name is null ? "name" : $"'{name}'")} + ' made') }} catch {{ console.log({(name is null ? "name" : $"'{name}'")} + ' refused') }}";
        static string Braced(string code) => $"{{ {code} }}";
    }

    // As in Chrome, also for a script of the page's own site.
    [Theory]
    [InlineData("setTimeout(eval, 0, 'missing')")]
    [InlineData("setTimeout(Function, 0, 'a b')")]
    [InlineData("requestAnimationFrame(eval.bind(null, 'missing'))")]
    [InlineData("queueMicrotask(eval.bind(null, 'missing'))")]
    [InlineData("addEventListener('load', eval.bind(null, 'missing'))")]
    public void Code_that_no_script_asked_for_tells_nothing_of_its_errors(string script)
    {
        _network.Give("https://other.test/a.js", "text/javascript", script);
        foreach (string made in (string[])["<script src='https://other.test/a.js'></script>", $"<script>{script}</script>"])
        {
            using NetworkPage page = Open(
                $"<script>onerror = (...all) => {{ console.log(JSON.stringify(all)); return true }}</script>{made}"
            );
            page.Rest();

            Assert.Equal(["""["Script error.","",0,0,null]"""], page.Log);
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("trustedTypes.createPolicy('default', { createHTML: s => s });", false)]
    [InlineData("trustedTypes.createPolicy('default', { createScript: () => { throw 1 } });", false)]
    [InlineData("trustedTypes.createPolicy('default', { createScript: () => null });", false)]
    [InlineData(
        "trustedTypes.createPolicy('default', { createScript: (s, kind, sink) => s + `;console.log('${kind}, ${sink}')` });",
        true
    )]
    public void A_javascript_address_asks_the_default_policy(string policy, bool runs)
    {
        using NetworkPage page = Open(
            $"<a id=a href=\"javascript:void console.log('ran')\">x</a><script>{policy}</script>",
            ("Content-Security-Policy", "require-trusted-types-for 'script'")
        );

        page.Run("document.getElementById('a').click()");
        page.Rest();
        string[] once = runs ? ["ran", "TrustedScript, Location href"] : [];
        Assert.Equal(once, page.Log);

        page.Run("location.href = \"javascript:void console.log('ran')\"");
        page.Rest();
        Assert.Equal([.. once, .. once], page.Log);
    }

    [Theory]
    [InlineData("'allow-duplicates'")]
    [InlineData("'none'")]
    public void A_keyword_of_the_directive_is_no_name(string name)
    {
        using NetworkPage page = Open(
            $"<script>try {{ trustedTypes.createPolicy(\"{name}\", {{}}); console.log('made') }} catch (e) {{ console.log(String(e)) }}</script>",
            ("Content-Security-Policy", $"trusted-types a {name}")
        );

        Assert.Equal(
            [$"TypeError: Failed to execute 'createPolicy' on 'TrustedTypePolicyFactory': Policy \"{name}\" disallowed."],
            page.Log
        );
    }

    [Theory]
    [InlineData("held.push(policy.createHTML('x'.repeat(1000000) + held.length))")]
    [InlineData("held.push(policy.createScriptURL('x'.repeat(1000000) + held.length))")]
    [InlineData("held.push(policy.createScript('x'.repeat(1000000) + held.length))")]
    [InlineData("held.push(0); trustedTypes.createPolicy('x'.repeat(1000000) + held.length, {})")]
    public void Trusted_texts_and_names_that_are_held_count(string step)
    {
        _network.Html(
            FrameSites.Top,
            "<!doctype html><script>held = []; policy = trustedTypes.createPolicy('a', { createHTML: s => s, createScript: s => s, createScriptURL: s => s });"
                + $"function fill() {{ for (let i = 0; i < 5; i++) {{ {step} }} }}</script>"
        );
        using NetworkPage page = _network.Page(
            limits: new WebLimits
            {
                Scripts = new ScriptLimits
                {
                    MaxTaskAllocation = long.MaxValue,
                    MaxLiveBytes = 24 * 1024 * 1024,
                    TaskTimeout = TimeSpan.FromHours(1),
                },
            }
        );
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        ScriptError? error = null;
        for (int i = 0; i < 20 && error is null; i++)
            error = page.View.Dom!.Engine.Evaluate("fill()").Error;
        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
    }
}
