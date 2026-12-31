using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// What only a step or a task that waits holds counts for the scripts' memory as all else does.
[Trait("Category", "Webview")]
public sealed class HeldMemoryTests
{
    private const string Site = "https://site.test/dir/";

    // A callback that holds 1 MiB.
    private const string Big = "const big = () => { const b = new Uint8Array(1 << 20); return () => b; };";

    private static NetworkPage Open(ScriptLimits limits)
    {
        NetworkPage page = new FakeNetwork()
            .Html(Site, "<body><script>" + Big + "</script>")
            .Hold(Site + "slow")
            .Page(limits: new WebLimits { Scripts = limits });
        page.Load(new WebNavigation { Address = Site });
        return page;
    }

    [Theory]
    [InlineData("globalThis.it ??= new ReadableStream().values(); it.n ??= it.next();", "it.return(new Uint8Array(1 << 20));")]
    [InlineData(
        "globalThis.c ??= new AbortController();",
        "new ReadableStream().pipeTo(new WritableStream(), { signal: c.signal }).catch(big());"
    )]
    [InlineData(
        "globalThis.kept ??= [];",
        "new Response(new ReadableStream({ type: 'bytes', start(c) { kept.push(c); } })).text().then(big());"
    )]
    [InlineData("", "fetch('slow').then(big());")]
    [InlineData("", "{ const x = new XMLHttpRequest(); x.onload = big(); x.open('GET', 'slow'); x.send(); }")]
    [InlineData(
        "globalThis.t ??= 'a'.repeat(1 << 20); globalThis.i ??= 0;",
        "{ const x = new XMLHttpRequest(); x.open('GET', 'data:,' + t + i++); x.send(); }"
    )]
    [InlineData("", "{ const x = new XMLHttpRequest(); x.onload = big(); x.open('GET', 'data:,a'); x.send(); }")]
    [InlineData(
        "globalThis.kept ??= []; globalThis.t ??= 'a'.repeat(1 << 20);",
        "kept.push(new Request('data:,' + t + kept.length));"
    )]
    [InlineData(
        "globalThis.kept ??= []; globalThis.t ??= '<i></i><p>' + 'a'.repeat(1 << 20);",
        "{ const n = new DOMParser().parseFromString(t + kept.length, 'text/html').querySelector('i'); n.remove(); kept.push(n); }"
    )]
    public void What_a_waiting_step_holds_counts_for_the_memory_of_the_scripts(string setup, string one)
    {
        using NetworkPage page = Open(
            new ScriptLimits
            {
                MaxTaskAllocation = long.MaxValue,
                MaxLiveBytes = 16 * 1024 * 1024,
                TaskTimeout = TimeSpan.FromHours(1),
            }
        );
        ScriptEngine engine = page.View.Dom!.Engine;
        int rounds = 0;
        ScriptError? error = null;
        while (rounds < 40 && error is null)
        {
            error = engine.Evaluate($"{setup} for (let i = 0; i < 4; i++) {one}").Error;
            rounds++;
        }
        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
        Assert.Equal("The scripts hold more than 16 MiB", error?.Message);
        Assert.InRange(rounds, 2, 5);
    }

    // An object that a getter hands out each time takes what a script hangs on it; if only the getter knows it, nobody counts that.
    [Fact]
    public void What_hangs_on_an_object_that_the_page_shares_out_is_counted()
    {
        using NetworkPage page = Open(new ScriptLimits { TaskTimeout = TimeSpan.FromMinutes(1) });
        page.Run(
            """
            customElements.define('x-own', class extends HTMLElement { static formAssociated = true; inside = this.attachInternals(); });
            document.head.innerHTML = '<style>@media all { p { left: 0 } }</style>';
            var roots = { video: document.createElement('video'), form: document.createElement('form'),
                input: document.createElement('input'), canvas: document.createElement('canvas'),
                own: document.createElement('x-own'), host: document.body.appendChild(document.createElement('div')),
                made: new CSSStyleSheet(), window };
            roots.host.attachShadow({ mode: 'open' }).innerHTML = '<style>p { top: 0 }</style><slot part=a></slot>';
            roots.made.insertRule('p { color: red }');
            roots.host.shadowRoot.adoptedStyleSheets = [roots.made];
            var found = [], known = new Set([window, roots]);
            (function walk(from, path, depth) {
                for (let owner = from; owner; owner = Object.getPrototypeOf(owner))
                    for (const name of Object.getOwnPropertyNames(owner)) {
                        if (name === 'found' || name === 'known' || name === 'roots' && depth > 0) continue;
                        let value;
                        try { value = from[name]; if (from[name] !== value) continue; } catch { continue; }
                        if (typeof value !== 'object' && typeof value !== 'function' || value === null) continue;
                        if (name === 'window' ? depth > 0 : known.has(value)) continue;
                        known.add(value);
                        const own = path + '[' + JSON.stringify(name) + ']';
                        if (typeof value === 'object') found.push(own);
                        if (depth < 3 && typeof value === 'object') walk(value, own, depth + 1);
                    }
            })(roots, 'roots', 0);
            known = null;
            """
        );
        ScriptEngine engine = page.View.Dom!.Engine;
        string[] paths = page.Eval("found.join('|')").Split('|');
        Assert.Contains(paths, path => path.Contains("navigator", StringComparison.Ordinal));

        var lost = new List<string>();
        foreach (string path in paths)
        {
            long before = engine.Realm.Heap.LiveBytes();
            string hangs = page.Eval(
                $"(() => {{ try {{ {path}.hung = new Uint8Array(1 << 20); return {path}.hung.length === 1 << 20; }} catch {{ return false; }} }})()"
            );
            if (hangs == "true" && engine.Realm.Heap.LiveBytes() - before < 1 << 20)
                lost.Add(path);
            engine.Evaluate($"delete {path}.hung");
        }
        Assert.Empty(lost);
    }

    [Fact]
    public void Requests_for_data_addresses_wait_in_the_number_that_others_may()
    {
        using NetworkPage page = Open(
            new ScriptLimits { MaxTaskAllocation = long.MaxValue, TaskTimeout = TimeSpan.FromHours(1) }
        );
        page.Run(
            "n = { load: 0, error: 0 }; for (let i = 0; i < 4100; i++) { const x = new XMLHttpRequest(); x.onload = x.onerror = e => n[e.type]++; x.open('GET', 'data:,a'); x.send(); }"
        );
        page.Settle();
        Assert.Equal("{\"load\":4096,\"error\":4}", page.Eval("JSON.stringify(n)"));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("too many requests wait", StringComparison.Ordinal));
    }

    // Each round sends 1 MiB with a port whose other end a script keeps.
    [Theory]
    [InlineData("const closed = new MessageChannel(); closed.port2.close();", "closed.port1.postMessage(data(), [c.port2]);", 40)]
    [InlineData("", "postMessage(data(), '*', [c.port2]);", 0)]
    [InlineData("", "postMessage(data(), 'https://other.test', [c.port2]);", 0)]
    [InlineData("", "{ const own = new MessageChannel(); own.port1.postMessage(data(), [c.port2, own.port2]); }", 0)]
    public void A_message_that_is_dropped_leaves_nothing_with_the_ports_it_had(string setup, string post, int closed)
    {
        using NetworkPage page = Open(new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = 16 * 1024 * 1024 });
        page.Run(
            setup
                + " const kept = []; const data = () => new Uint8Array(1 << 20); let closed_ = 0;"
                + " function round() { const c = new MessageChannel(); c.port1.onclose = () => closed_++; kept.push(c.port1); "
                + post
                + " }"
        );
        for (int i = 0; i < 40; i++)
        {
            page.Run("round()");
            page.Settle();
        }
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.Equal($"40,{closed}", page.Eval("[kept.length, closed_].join()"));
        for (int i = 0; i < 40; i++)
            Assert.Null(((DomMessagePort)page.View.Dom!.Engine.Evaluate($"kept[{i}]").Value.AsObject).End!.Peer);
    }
}
