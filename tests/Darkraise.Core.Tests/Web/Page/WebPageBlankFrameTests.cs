using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

/// <summary>What a page does in the blank frames that it made itself, and that it reaches into no others.</summary>
[Trait("Category", "Webview")]
public sealed class WebPageBlankFrameTests
{
    private const string Make =
        "f = document.createElement('iframe'); document.body.append(f); w = f.contentWindow; d = f.contentDocument;";

    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string body = "", WebLimits? limits = null, string headers = "")
    {
        _network.Html(FrameSites.Top, "<!doctype html>" + headers + "<body><script></script>" + body);
        NetworkPage page = _network.Page(limits: limits);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        return page;
    }

    [Theory]
    [InlineData("w.document === d && d.defaultView === w && w === window[0] && w === f.contentWindow", "true")]
    [InlineData("w.window === w && w.self === w && w.parent === window && w.top === window && w.frameElement === f", "true")]
    [InlineData("w.eval('globalThis') === w && w.eval('this') === w && w.eval('parent') === window", "true")]
    [InlineData(
        "[d.readyState, d.URL, d.compatMode, d.documentElement.outerHTML]",
        "complete,about:blank,BackCompat,<html><head></head><body></body></html>"
    )]
    [InlineData("[w.location.href, w.origin, d.cookie, d.baseURI]", "about:blank,https://site.test,,https://site.test/page.html")]
    [InlineData("w.Array !== Array && !(w.eval('[]') instanceof Array) && w.eval('[]') instanceof w.Array", "true")]
    [InlineData("d.body instanceof HTMLElement", "false")]
    [InlineData("d.body instanceof w.HTMLElement && w instanceof w.Window && w instanceof w.EventTarget", "true")]
    [InlineData("w.given = 4; [w.eval('given'), 'given' in w, delete w.given, w.eval('typeof given')]", "4,true,true,undefined")]
    [InlineData(
        "w.eval('var own = 5; function two() { return 2 }'); [w.own, w.two(), Object.keys(w).includes('own')]",
        "5,2,true"
    )]
    [InlineData("w.Object.prototype.toString.call(w)", "[object Window]")]
    [InlineData("(0, w.Array.from)('abc') + Array.from.call(Array, w.eval('[1, 2]'))", "a,b,c1,2")]
    [InlineData("w.Symbol.iterator === Symbol.iterator && w.Symbol.for('a') === Symbol.for('a')", "true")]
    public void A_page_has_the_window_and_the_document_of_a_frame_it_made(string code, string expected)
    {
        using NetworkPage page = Open();

        Assert.Equal(expected, Value(page, $"{Make} String({Last(code)})"));
    }

    // A task, and the jobs that it leaves.
    private static void Run(NetworkPage page, string code)
    {
        page.Run(code);
        page.View.Dom!.Checkpoint();
    }

    private static string Value(NetworkPage page, string code)
    {
        ScriptResult result = page.View.Dom!.Engine.Evaluate(code);
        Assert.Null(result.Error);
        return result.Value.ToString();
    }

    // All statements but the last one run first.
    private static string Last(string code)
    {
        int at = code.LastIndexOf("; ", StringComparison.Ordinal);
        return at < 0 ? code : $"(() => {{ {code[..at]}; return {code[(at + 2)..]} }})()";
    }

    [Theory]
    [InlineData("<iframe id=f></iframe>")]
    [InlineData("<iframe id=f src=''></iframe>")]
    [InlineData("<iframe id=f src='about:blank'></iframe>")]
    [InlineData("<iframe id=f src='about:blank' sandbox='allow-same-origin allow-scripts'></iframe>")]
    public void The_blank_frames_of_the_markup_are_the_page_s_too(string markup)
    {
        using NetworkPage page = Open(markup);

        Assert.Equal("BODY", Value(page, "f.contentDocument.body.tagName"));
    }

    [Theory]
    [InlineData("<iframe id=f srcdoc='<p>x'></iframe>")]
    [InlineData("<iframe id=f src='data:text/html,x'></iframe>")]
    [InlineData("<iframe id=f src='frame.html'></iframe>")]
    [InlineData("<iframe id=f src='https://other.test/any'></iframe>")]
    [InlineData("<iframe id=f sandbox></iframe>")]
    [InlineData("<iframe id=f sandbox='allow-scripts'></iframe>")]
    [InlineData("<iframe id=f sandbox='allow-same-origin'></iframe>")]
    public void No_other_frame_is_reached(string markup)
    {
        _network.Html(FrameSites.Own, "x").Html(FrameSites.Other, "x");
        using NetworkPage page = Open(markup);

        Assert.Equal("null", page.Eval("f.contentDocument"));
        Assert.Equal("SecurityError", page.View.Throws("f.contentWindow.document"));
        Assert.Equal("SecurityError", page.View.Throws("f.contentWindow.x = 1"));
    }

    [Fact]
    public void A_sandbox_that_is_taken_off_later_holds()
    {
        using NetworkPage page = Open("<iframe id=f sandbox></iframe>");

        Assert.Equal("null", Value(page, "f.removeAttribute('sandbox'); f.contentDocument"));
        Assert.Equal("BODY", Value(page, "f.src = 'about:blank'; f.contentDocument.body.tagName"));
    }

    [Fact]
    public void A_frame_in_a_sandbox_does_not_reach_into_its_own()
    {
        _network.Html(FrameSites.Own, "<body><script></script><iframe id=f></iframe>");
        using NetworkPage page = Open("<iframe sandbox='allow-scripts' src=frame.html></iframe>");

        Assert.Equal("null", page.Frame().Eval("f.contentDocument"));
    }

    [Fact]
    public void A_script_that_is_put_in_runs_there()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "s = document.createElement('script'); s.text = 'here = [window === parent[0], this === window, document.body.tagName, document.currentScript.id, [] instanceof parent.Array]'; s.id = 'it'; d.body.appendChild(s)"
        );

        Assert.Equal("true,true,BODY,it,false", Value(page, "String(w.here)"));
        Assert.Equal("undefined", page.Eval("typeof here"));
    }

    [Fact]
    public void A_script_file_that_is_put_in_runs_there()
    {
        _network.Give(
            "https://site.test/a.js",
            "text/javascript",
            "mine = parent !== window; parent.console.log('ran', document.scripts.length)"
        );
        using NetworkPage page = Open();

        Run(
            page,
            Make + "s = d.createElement('script'); s.src = 'a.js'; s.onload = () => console.log('load', w.mine); d.head.append(s)"
        );
        page.Rest();

        Assert.Equal(["ran 1", "load true"], page.Log);
    }

    [Fact]
    public void Nodes_go_from_one_document_to_the_other()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "p = document.createElement('p'); p.innerHTML = '<b class=x>t</b>'; b = p.firstChild; b.onclick = () => console.log('click', b.ownerDocument === d); b.style.color = 'red'; d.body.append(p)"
        );
        Assert.Equal(
            "true,true,true,x,1,red",
            Value(
                page,
                "String([p.ownerDocument === d, b.ownerDocument === d, d.querySelector('b') === b, b.classList, d.body.children.length, b.style.color])"
            )
        );
        Run(page, "b.click(); document.body.append(b); b.click()");
        Assert.Equal(["click true", "click false"], page.Log);
        Assert.Equal(
            "true,0,true",
            Value(page, "String([b.ownerDocument === document, p.children.length, document.querySelector('.x') === b])")
        );
    }

    [Fact]
    public void An_observer_of_the_page_hears_what_changes_there()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "o = new MutationObserver(r => console.log(r.length, r[0].target === d.body, r[0].addedNodes[0].id)); o.observe(d, { childList: true, subtree: true }); d.body.innerHTML = '<i id=i></i>'"
        );
        page.Rest();
        Run(page, "o.disconnect(); d.body.innerHTML = ''");
        page.Rest();

        Assert.Equal(["1 true i"], page.Log);
    }

    [Fact]
    public void Its_timers_and_events_are_its_own()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "w.setTimeout(() => console.log('timer')); w.addEventListener('ping', e => console.log(e.target === w, e.type)); w.dispatchEvent(new w.Event('ping')); w.Promise.resolve().then(() => console.log('job'))"
        );
        page.Advance(1);

        Assert.Equal(["true ping", "job", "timer"], page.Log);
    }

    [Fact]
    public void A_rejection_is_told_to_the_window_whose_promise_it_is()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "heard = []; onunhandledrejection = () => heard.push('page'); w.onunhandledrejection = e => { heard.push('frame'); e.preventDefault() };"
                + "w.eval('Promise.reject(3)'); w.eval('(async () => { throw 4 })()')"
        );
        page.Rest();

        Assert.Equal("frame,frame", Value(page, "String(heard)"));
        Assert.Empty(page.Issues);
    }

    [Theory]
    [InlineData("f.contentWindow.document")]
    [InlineData("0")]
    public void Its_element_hears_one_load(string first)
    {
        using NetworkPage page = Open();

        Run(
            page,
            $"n = 0; f = document.createElement('iframe'); f.onload = () => n++; document.body.append(f); {first}; f.contentWindow.x = 1"
        );
        page.Rest();
        page.Advance(100);

        Assert.Equal("1", page.Eval("n"));
    }

    [Fact]
    public void A_timer_gives_a_function_the_window_it_was_set_in()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "was = []; w.setTimeout(function () { was.push(this === w) }); setTimeout(function () { 'use strict'; was.push(this === window) })"
        );
        page.Advance(1);

        Assert.Equal("true,true", Value(page, "String(was)"));
    }

    [Fact]
    public void Custom_elements_are_told_of_the_document_they_go_to()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "told = ''; customElements.define('x-b', class extends HTMLElement { connectedCallback() { told += 'c' } disconnectedCallback() { told += 'd' }"
                + " adoptedCallback(from, to) { told += 'a' + (from === document && to === d) } });"
                + "e = document.createElement('x-b'); document.body.append(e); d.body.append(e); document.body.append(e)"
        );

        Assert.Equal("cdatruecdafalsec", Value(page, "told"));
    }

    [Fact]
    public void A_message_is_of_the_window_whose_script_sends_it()
    {
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + "onmessage = e => console.log('page', e.source === w, e.data); w.onmessage = e => console.log('frame', e.source === window, e.data)"
        );
        Run(page, "w.eval(\"parent.postMessage('up', '*')\"); w.postMessage('down', '*')");
        page.Rest();

        Assert.Equal(["frame true down", "page true up"], page.Log.Order());
    }

    [Fact]
    public void Markup_is_written_into_it_with_its_scripts_in_order()
    {
        _network.Give("https://site.test/a.js", "text/javascript", "one = typeof two; document.write('<i>wrote</i>')");
        using NetworkPage page = Open();

        Run(
            page,
            Make
                + """
                f.onload = () => console.log('frame', d.readyState);
                d.open();
                d.write('<!doctype html><title>T</title><body class=c><p>a</p><scr' + 'ipt src=a.js></scr' + 'ipt>');
                d.write('<scr' + 'ipt>two = one; parent.console.log(two, document.querySelector("i").textContent)</scr' + 'ipt><p>b</p></body>');
                w.onload = () => console.log('window');
                d.close();
                """
        );
        page.Rest();

        Assert.Equal(["undefined wrote", "window", "frame complete"], page.Log);
        Assert.Equal(
            "CSS1Compat,T,c,awroteb",
            Value(
                page,
                "String([d.compatMode, d.title, d.body.className, d.body.innerText.replace(/\\s/g, '').replace(/two.*?ent\\)/, '')])"
            )
        );
        Assert.Equal("true", page.Eval("f.contentDocument === d && f.contentWindow === w"));
    }

    [Fact]
    public void What_is_written_without_an_end_is_there_once_the_script_ended()
    {
        using NetworkPage page = Open();

        Run(page, Make + "d.write('<div><b id=b>x')");

        Assert.Equal("x", page.Eval("d.getElementById('b').textContent"));
    }

    [Fact]
    public void It_is_shown_with_what_was_put_in()
    {
        using NetworkPage page = Open("<iframe id=f style='width: 300px; height: 100px; border: 0'></iframe>");

        Run(
            page,
            "d = f.contentDocument; d.body.style.margin = 0; e = d.createElement('div'); e.style = 'width: 40%; height: 7px'; d.body.append(e)"
        );
        page.Rest();

        Assert.Equal(
            "120,7,300,120px",
            Value(page, "String([e.offsetWidth, e.offsetHeight, f.contentWindow.innerWidth, getComputedStyle(e).width])")
        );
    }

    // The right ends.

    [Theory]
    [InlineData("f.srcdoc = '<title>New</title><script></script>'")]
    [InlineData("f.src = 'frame.html'")]
    [InlineData("f.src = 'data:text/html,<title>New</title><script></script>'")]
    [InlineData("w.location = 'frame.html'")]
    [InlineData("w.location.href = 'frame.html'")]
    [InlineData("w.eval(\"location.replace('/frame.html')\")")]
    [InlineData("f.src = URL.createObjectURL(new Blob(['<title>New</title><script></script>'], { type: 'text/html' }))")]
    public void It_ends_when_the_frame_goes_elsewhere(string way)
    {
        _network.Html(FrameSites.Own, "<title>New</title><body><script>document.cookie = 'n=1'; localStorage.n = 1</script>");
        using NetworkPage page = Open();
        Run(page, Make + "w.kept = () => w.document.title; kept = w.kept; old = w.eval('() => document.title'); d.title = 'Old'");

        Run(page, way);
        page.Rest();

        Assert.Empty(page.Issues);
        Assert.Equal("null", page.Eval("f.contentDocument"));
        Assert.Equal("true", page.Eval("f.contentWindow === w"));
        Assert.Equal("SecurityError", page.View.Throws("w.document"));
        Assert.Equal("SecurityError", page.View.Throws("w.eval"));
        Assert.Equal("SecurityError", page.View.Throws("kept()"));
        Assert.Equal("Old", Value(page, "old()"));
        Assert.Equal("Old", Value(page, "d.title"));
        Assert.Equal("null", page.Frame().Eval("frameElement"));
    }

    [Fact]
    public void A_frame_that_was_elsewhere_is_not_reached_when_it_goes_back_to_blank_by_itself()
    {
        _network.Html(FrameSites.Other, "<body><script>onmessage = () => location = 'about:blank'</script>");
        using NetworkPage page = Open($"<iframe id=f src='{FrameSites.Other}'></iframe>");

        Run(page, "f.contentWindow.postMessage(1, '*')");
        page.Rest();
        Assert.Equal("null", page.Eval("f.contentDocument"));

        Run(page, "f.src = 'about:blank'");
        page.Rest();
        Assert.Equal("BODY", Value(page, "f.contentDocument.body.tagName"));
    }

    // Everything that a window and a document have is asked for and called once the page no longer shows them.
    [Theory]
    [InlineData("f.remove()")]
    [InlineData("f.src = 'frame.html'")]
    public void What_is_kept_of_it_does_nothing_afterwards(string way)
    {
        _network.Html(
            FrameSites.Own,
            "<title>New</title><body style='height: 9000px'><script>document.cookie = 'n=1'; scrollTo(0, 50)</script>"
        );
        using NetworkPage page = Open();
        Run(
            page,
            Make
                + """
                d.body.innerHTML = '<form><input id=i value=v><select><option>1</select></form><dialog></dialog><a href=x>y</a><div popover></div>';
                g = w.eval('globalThis.eval("(function () { return [document, navigator, history, location, performance, localStorage, customElements, getSelection()] })()")');
                nodes = [d, d.body, ...d.querySelectorAll('*')];
                own = w.eval("(f => f.call(undefined))");
                names = Object.getOwnPropertyNames(w).filter(n => typeof w[n] === 'function' && !/^[A-Z]|^console$/.test(n));
                fns = names.map(n => w[n]);
                """
        );
        Run(page, way);
        page.Rest();

        Run(
            page,
            """
            count = 0; titles = new Set();
            function walk(object) {
                for (let at = object; at; at = Object.getPrototypeOf(at))
                    for (const name of Object.getOwnPropertyNames(at)) {
                        count++;
                        try {
                            const value = object[name];
                            if (typeof value === 'string') titles.add(value);
                            if (typeof value === 'function' && !/constructor|^reload|^alert|^confirm|^prompt/.test(name)) { value.call(object); value.call(object, d.body, 'x'); }
                        } catch { }
                    }
            }
            for (const one of [...g, ...nodes]) walk(one);
            for (const one of fns) { try { one() } catch { } try { one('x', 'y') } catch { } try { one(d.body) } catch { } }
            """
        );
        page.Advance(1);

        Assert.True(double.Parse(Value(page, "String(count)"), System.Globalization.CultureInfo.InvariantCulture) > 3000);
        Assert.Equal("false", Value(page, "String(titles.has('New') || titles.has('n=1'))"));
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.DoesNotContain(page.Issues, issue => issue.Message.Contains("InternalError", StringComparison.Ordinal));
    }

    [Fact]
    public void The_name_that_a_later_page_gives_the_window_is_not_told()
    {
        _network.Html(FrameSites.Other, "<body><script>name = 'secret'</script>");
        using NetworkPage page = Open();
        Run(page, Make + "w.name = 'mine'; old = w.eval('() => name')");
        Assert.Equal("mine", Value(page, "old()"));

        Run(page, $"f.src = '{FrameSites.Other}'");
        page.Rest();
        Assert.Equal("", Value(page, "old()"));

        Run(page, "f.remove()");
        Assert.Equal("", Value(page, "old()"));
    }

    [Fact]
    public void Of_a_frame_taken_out_functions_work_on_and_timers_do_not()
    {
        using NetworkPage page = Open();

        Run(page, Make + "from = w.Array.from; w.setTimeout(() => console.log('timer')); f.remove()");
        page.Advance(1);

        Assert.Equal("1,2", Value(page, "String(from([1, 2]))"));
        Assert.Equal("true", Value(page, "String(w.closed)"));
        Assert.Empty(page.Log);
    }

    // Rights.

    [Fact]
    public void It_has_the_storage_and_the_policy_of_the_page()
    {
        using NetworkPage page = Open(
            headers: "<meta http-equiv=Content-Security-Policy content=\"script-src 'unsafe-inline'\">"
        );

        Run(page, "localStorage.a = 1; f = document.createElement('iframe'); document.body.append(f); w = f.contentWindow");

        Assert.Equal("1", Value(page, "w.localStorage.a"));
        Assert.Equal("EvalError", page.View.Throws("w.eval('1')"));
        Assert.Equal("EvalError", page.View.Throws("w.Function('1')"));
    }

    // Limits.

    [Fact]
    public void One_task_has_one_deadline_in_all_of_them()
    {
        using NetworkPage page = Open();
        Run(page, Make + "w.eval('function turn(f) { for (;;) f() }')");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(5);

        Assert.Equal(ScriptErrorKind.Timeout, page.View.Dom!.Engine.Evaluate("w.turn(() => 1)").Error?.Kind);

        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal("3", page.Eval("w.eval('1 + 2')"));
    }

    [Fact]
    public void Calls_back_and_forth_end()
    {
        using NetworkPage page = Open();

        Assert.Equal(
            "RangeError",
            Value(
                page,
                $"{Make} w.eval('function back(f) {{ return f(back) }}'); try {{ (function go(b) {{ return b(go) }})(w.back) }} catch (e) {{ e.name }}"
            )
        );
    }

    [Fact]
    public void They_hold_no_more_together_than_the_page_may()
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 24_000_000 } };
        using NetworkPage page = Open(limits: limits);
        Run(page, Make);

        for (int i = 0; i < 30 && page.View.Dom!.Engine.StoppedBy is null; i++)
        {
            page.View.Dom.Engine.Evaluate(
                "w.held = (w.held || []).concat(new w.Uint8Array(1000000)); w.held.forEach(a => a.fill(1))"
            );
            page.Rest();
        }

        Assert.Equal(ScriptErrorKind.Limit, page.View.Dom!.Engine.StoppedBy?.Kind);
    }

    [Fact]
    public void A_loop_that_makes_frames_ends()
    {
        using NetworkPage page = Open();

        Run(
            page,
            "for (i = 0; i < 1000; i++) { f = document.createElement('iframe'); document.body.append(f); if (!f.contentWindow) break; f.contentWindow.x = 1; f.remove() }"
        );

        Assert.Equal("30", page.Eval("i"));
        Assert.Contains(page.Issues, issue => issue.Message.StartsWith("A frame was left empty", StringComparison.Ordinal));
        page.Rest();
        Assert.Equal("BODY", Value(page, $"{Make} d.body.tagName"));
    }

    // A cycle through both realms does not keep a frame that is gone.
    [Fact]
    public void Frames_that_are_gone_are_let_go()
    {
        using NetworkPage page = Open();
        WeakReference first = Round(page);
        for (int i = 0; i < 3; i++)
            Round(page);

        Run(page, "f = w = d = null");
        page.Rest();
        for (int i = 0; i < 5 && first.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.False(first.IsAlive);

        static WeakReference Round(NetworkPage page)
        {
            Run(page, Make + "d.body.mine = w; w.up = { window, d, f }; w.addEventListener('x', () => f)");
            var held = new WeakReference(page.Frame().Dom);
            Run(page, "f.remove()");
            page.Rest();
            return held;
        }
    }
}
