using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// What a page's scripts hear and when, in the order that Chrome 150 has.
[Trait("Category", "Webview")]
public sealed class WebPageOrderTests
{
    private const string Site = "https://site.test/";

    private static NetworkPage Open(FakeNetwork network, string html)
    {
        network.Html(Site + "a", "<!doctype html>" + html);
        NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Site + "a" });
        return page;
    }

    [Fact]
    public void An_element_hears_of_its_file_once_the_scripts_before_it_have_run()
    {
        FakeNetwork network = new FakeNetwork()
            .Hold(Site + "slow.js")
            .Give(Site + "slow.js", "text/javascript", "console.log('slow')")
            .Give(Site + "a.css", "text/css", "p { color: red }")
            .Give(Site + "p.svg", "image/svg+xml", "<svg xmlns='http://www.w3.org/2000/svg' width='1' height='1'/>")
            .Html(Site + "f.html", "<p>f");
        using NetworkPage page = Open(
            network,
            """
            <script>const early = (what) => console.log('early ' + what)</script>
            <img src=none.png onerror="early('image')">
            <script src=slow.js></script><script>window.fix = (e) => console.log(e.localName)</script>
            <img src=missing.png onerror="fix(this)"><img src=p.svg onload="fix(this)">
            <link rel=stylesheet href=a.css onload="fix(this)"><iframe src=f.html onload="fix(this)"></iframe>
            <script>console.log('last')</script>
            """
        );
        page.Rest();
        Assert.Equal(["early image"], page.Log);

        network.LetGo(Site + "slow.js");
        page.Rest();
        Assert.Equal(["early image", "slow", "last"], page.Log.Take(3));
        Assert.Equal(["iframe", "img", "img", "link"], page.Log.Skip(3).Order(StringComparer.Ordinal));
        Assert.Empty(page.Issues.Where(issue => issue.Kind == PageIssueKind.Script));
    }

    [Fact]
    public void An_async_script_waits_for_the_scripts_before_it()
    {
        FakeNetwork network = new FakeNetwork()
            .Hold(Site + "slow.js")
            .Give(Site + "slow.js", "text/javascript", "console.log('slow')")
            .Give(Site + "last.js", "text/javascript", "console.log('last')")
            .Give(Site + "first.js", "text/javascript", "console.log('first')")
            .Give(Site + "async.js", "text/javascript", "console.log('async ' + typeof cfg)");
        using NetworkPage page = Open(
            network,
            """
            <script async src=first.js></script>
            <script src=slow.js></script>
            <script>var cfg = {}</script>
            <script async src=async.js></script><p>
            <script defer src=last.js></script>
            """
        );
        page.Rest();
        Assert.Equal(["first"], page.Log);

        network.LetGo(Site + "slow.js");
        page.Rest();
        Assert.Equal(["first", "slow", "async object", "last"], page.Log);
    }

    [Fact]
    public void The_promise_jobs_of_a_script_know_it_as_the_one_that_runs()
    {
        using NetworkPage page = Open(
            new FakeNetwork(),
            """
            <script id=one>Promise.resolve().then(() => console.log(document.currentScript?.id)); (async () => { await 0; console.log(document.currentScript?.id) })()</script>
            <script>setTimeout(() => console.log(document.currentScript))</script>
            """
        );
        page.Settle();
        Assert.Equal(["one", "one", "null"], page.Log);
    }

    [Fact]
    public void A_rejection_that_nobody_takes_is_an_event_of_the_window()
    {
        using NetworkPage page = Open(
            new FakeNetwork(),
            """
            <script>
            addEventListener('unhandledrejection', e => { console.log(`${e.constructor.name} ${e.reason.message} ${e.promise instanceof Promise} ${e.cancelable}`); if (e.reason.message === 'quiet') e.preventDefault(); });
            onrejectionhandled = e => console.log('handled ' + e.reason.message);
            const late = Promise.reject(new Error('rej'));
            (async () => { throw new Error('quiet') })();
            Promise.reject(new Error('taken')).catch(() => {});
            </script>
            """
        );
        page.Settle();
        Assert.Equal(["PromiseRejectionEvent rej true true", "PromiseRejectionEvent quiet true true"], page.Log);
        Assert.Equal("rej", Assert.Single(page.Issues).Message.Split(' ')[^1].Trim('.', ')'));

        page.Log.Clear();
        page.Run("late.catch(() => {})");
        page.Settle();
        Assert.Equal(["handled rej"], page.Log);
    }

    private const string Asking =
        "<p>Text</p><script>onbeforeunload = e => { console.log('asked'); if (window.dirty) return 'x' }; onpagehide = () => console.log('left')</script>";

    [Theory]
    [InlineData(false, true, true, 0, "asked,left")]
    [InlineData(true, false, false, 0, "asked,left")]
    [InlineData(true, true, true, 1, "asked,left")]
    [InlineData(true, true, false, 1, "asked")]
    public void A_page_is_asked_before_it_goes(bool isDirty, bool isActivated, bool mayLeave, int questions, string log)
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "b", "<p>b");
        using NetworkPage page = Open(network, Asking);
        page.Host.AllowsLeaving = mayLeave;
        page.Run("dirty = " + (isDirty ? "true" : "false"));
        if (isActivated)
            WebInteraction.Click(page.View, (5, 5));
        page.Settle();

        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Site + "b" });
        page.Settle();

        Assert.Equal(questions, page.Host.LeavingQuestions);
        Assert.Equal(log, string.Join(',', page.Log));
        Assert.Equal(log == "asked", load.IsCanceled);
        Assert.Equal(log == "asked" ? Site + "a" : Site + "b", page.View.Address);
    }

    // The box runs the window's messages, and with them the page and the browser around it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_is_asked_while_the_question_is_open(bool mayLeave)
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "b", "<p>b").Html(Site + "c", "<p>c");
        using NetworkPage page = Open(network, Asking);
        page.Host.AllowsLeaving = mayLeave;
        int printed = 0;
        page.View.PrintRequested += (_, _) => printed++;
        page.Run("dirty = true");
        WebInteraction.Click(page.View, (5, 5));
        var inner = new List<Task<WebLoadResult>>();
        page.Host.QuestionShown = () =>
        {
            page.Host.QuestionShown = null;
            for (int i = 0; i < 3; i++)
                inner.Add(page.View.LoadAsync(new WebNavigation { Address = Site + "c" }));
            page.Run("alert('a'); confirm('c'); prompt('p'); print(); location.href = '/c'");
            page.Settle();
            inner.Add(page.View.LoadAsync(page.Next));
        };

        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Site + "b" });
        page.Settle();

        Assert.Equal(1, page.Host.LeavingQuestions);
        Assert.Equal((0, 0, 0), (page.Host.Alerts.Count, page.Host.Confirms.Count, page.Host.Prompts.Count));
        Assert.Equal(0, printed);
        Assert.Equal([true, true, true, true], inner.Select(one => one.IsCanceled));
        Assert.Equal((!mayLeave, mayLeave ? Site + "b" : Site + "a"), (load.IsCanceled, page.View.Address));

        // It is over: whoever goes now is asked again.
        page.Host.AllowsLeaving = true;
        page.Load(new WebNavigation { Address = Site + "a" });
    }

    [Fact]
    public void A_page_has_its_user_asked_once_for_each_act()
    {
        using NetworkPage page = Open(new FakeNetwork().Html(Site + "b", "<p>b"), Asking);
        page.Host.AllowsLeaving = false;
        WebInteraction.Click(page.View, (5, 5));
        for (int i = 0; i < 3; i++)
        {
            page.Run("dirty = true; location.href = '/b'");
            page.Settle();
            page.View.LoadAsync(page.Next.Address is { } ? page.Next : throw new InvalidOperationException());
            page.Asked.Clear();
            page.Settle();
        }
        Assert.Equal(1, page.Host.LeavingQuestions);
        Assert.Equal(Site + "a", page.View.Address);
    }

    [Theory]
    [InlineData("https://site.test/a", "true function true")]
    [InlineData("http://site.test/a", "false undefined false")]
    [InlineData("http://localhost/a", "true function true")]
    public void A_page_is_secure_as_it_came(string address, string expected)
    {
        FakeNetwork network = new FakeNetwork().Html(address, "<script></script><iframe srcdoc='<script></script>'></iframe>");
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = address });
        page.Rest();
        const string Seen = "isSecureContext + ' ' + typeof crypto.randomUUID + ' ' + ('clipboard' in navigator)";
        Assert.Equal(expected, page.Eval(Seen));
        Assert.Equal(expected, page.Frame().Eval(Seen));
    }

    [Fact]
    public void A_page_knows_its_screen_and_the_times_of_its_load()
    {
        FakeNetwork network = new FakeNetwork().Html(
            Site + "a",
            "<script>performance.mark('a', { detail: { x: 1 } }); addEventListener('load', () => { const end = performance.now() + 20; while (performance.now() < end); })</script>"
        );
        using NetworkPage page = network.Page();
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        page.Load(new WebNavigation { Address = Site + "a" });
        page.Advance(1);
        page.Advance(1);
        Assert.Equal(
            "800x600 800x600 24 24 true",
            page.Eval(
                "`${screen.width}x${screen.height} ${screen.availWidth}x${screen.availHeight} ${screen.colorDepth} ${screen.pixelDepth} ${navigator.cookieEnabled}`"
            )
        );
        Assert.Equal(
            "1 navigation https://site.test/a navigate true true true",
            page.Eval(
                "((l, n) => [l.length, n.entryType, n.name, n.type, n.duration >= 20, n.loadEventEnd === n.duration, performance.timing.loadEventEnd >= performance.timing.navigationStart].join(' '))"
                    + "(performance.getEntriesByType('navigation'), performance.getEntriesByType('navigation')[0])"
            )
        );
        Assert.Equal(
            "mark 1|m 5 10|navigation,mark,mark,measure|b|SyntaxError",
            page.Eval(
                """
                (() => {
                    const a = performance.getEntriesByName('a')[0];
                    performance.mark('b', { startTime: 1e6 });
                    const m = performance.measure('m', { start: 5, duration: 10 });
                    const all = performance.getEntries().map(e => e.entryType).sort((x, y) => x === 'navigation' ? -1 : y === 'navigation' ? 1 : x < y ? -1 : 1).join();
                    performance.clearMarks('a'); performance.clearMeasures();
                    let error; try { performance.measure('x', 'nothing') } catch (e) { error = e.name }
                    return [`${a.entryType} ${a.detail.x}`, `${m.name} ${m.startTime} ${m.duration}`, all, performance.getEntries().filter(e => e.entryType !== 'navigation').map(e => e.name).join(), error].join('|');
                })()
                """
            )
        );
    }

    [Fact]
    public void Scripts_and_answers_come_in_the_order_in_which_they_were_read()
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Site + "a.js", "text/javascript", "console.log('a')")
            .Give(Site + "b.js", "text/javascript", "console.log('b')")
            .Give(Site + "1", "text/plain", "1")
            .Give(Site + "2", "text/plain", "2");
        using NetworkPage page = Open(network, "<script></script>");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(5);
        page.Run(
            "const script = (src) => document.head.append(Object.assign(document.createElement('script'), { src }));"
                + "const file = (name) => fetch(name).then(() => console.log(name));"
                + "script('a.js'); file('1'); script('b.js'); file('2')"
        );
        page.Settle();
        Assert.Equal(["a", "1", "b", "2"], page.Log);
    }

    [Theory]
    [InlineData("again = () => setTimeout(busy); again()")]
    [InlineData("onmessage = busy; again = () => postMessage(1); again()")]
    [InlineData("again = () => fetch('x').then(busy); again()")]
    public void A_script_that_was_read_runs_beside_tasks_that_never_end(string tasks)
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/dir/s.js", "text/javascript", "console.log(n <= 5 ? 'soon' : 'after ' + n)")
            .Give("https://site.test/dir/x", "text/plain", "x");
        using NetworkPage page = network.OpenHtml("<body><script></script>");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        page.Run(
            "var n = 0, again; function busy() { const end = performance.now() + 20; while (performance.now() < end); if (n++ < 40) again() }"
                + $"document.body.append(Object.assign(document.createElement('script'), {{ src: 's.js' }})); {tasks}"
        );
        page.Settle();
        Assert.Equal(["soon"], page.Log);
    }
}
