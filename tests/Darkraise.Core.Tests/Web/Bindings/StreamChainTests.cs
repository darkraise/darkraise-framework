using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// A script can lead one stream, body or signal into the next without end. What goes along such a chain neither ends the
// process nor stops halfway, on the smallest stack that a host's thread has.
[Trait("Category", "Webview")]
public sealed class StreamChainTests
{
    private const int StackSize = 1536 * 1024;
    private const int Depth = 100_000;

    private static readonly WebLimits Limits = new()
    {
        Scripts = new ScriptLimits
        {
            TaskTimeout = TimeSpan.FromMinutes(2),
            MaxTaskAllocation = long.MaxValue,
            MaxLiveBytes = long.MaxValue,
        },
    };

    private const string Tees =
        "let c, why; let s = new ReadableStream({ start(x) { c = x; }, cancel(w) { why = w; } }); const others = [];"
        + " for (let i = 0; i < N; i++) { const [a, b] = s.tee(); others.push(a); s = b; }";

    private const string ByteTees =
        "let c, pulls = 0; let s = new ReadableStream({ type: 'bytes', start(x) { c = x; }, pull() { pulls++; } });"
        + " for (let i = 0; i < N; i++) s = s.tee()[1];";

    [Theory]
    [InlineData(
        Tees + "c.enqueue('x'); c.close(); const r = s.getReader(); log((await r.read()).value, (await r.read()).done);",
        "x true"
    )]
    [InlineData(
        Tees + "const r = s.getReader(); const p = r.read(); c.close(); log((await p).done); await r.closed; log('closed');",
        "true|closed"
    )]
    [InlineData(
        Tees + "const r = s.getReader(); c.error(new RangeError('no')); await r.closed.catch(e => log(e.message));",
        "no"
    )]
    [InlineData(
        Tees
            + "const all = others.map((o, i) => o.cancel(i)); const last = s.cancel('leaf'); log(typeof why); await last; await Promise.all(all); log('both');"
            + " let at = why, n = 0; while (Array.isArray(at)) { at = at[1]; n++; } log(n === N, at);",
        "object|both|true leaf"
    )]
    [InlineData(
        ByteTees
            + "const r = s.getReader(); const p = r.read(); await null; log(pulls); c.enqueue(new Uint8Array([7])); log((await p).value[0]); const q = r.read(); c.close(); log((await q).done);",
        "1|7|true"
    )]
    [InlineData(
        ByteTees
            + "const r = s.getReader({ mode: 'byob' }); const p = r.read(new Uint8Array(1)); await null; c.enqueue(new Uint8Array([7])); log((await p).value[0]);",
        "7"
    )]
    [InlineData(
        "let r = new Response(new Blob(['body']).stream()); for (let i = 0; i < N; i++) r = r.clone(); log(await r.text());",
        "body"
    )]
    [InlineData(
        "let c; let s = new ReadableStream({ start(x) { c = x; }, cancel(w) { log('up', w); } }); for (let i = 0; i < N; i++) s = ReadableStream.from(s);"
            + " const r = s.getReader(); c.enqueue('x'); log((await r.read()).value); await r.cancel('leaf'); log('end');",
        "x|up leaf|end"
    )]
    [InlineData(
        "let c; let s = new ReadableStream({ start(x) { c = x; } }); for (let i = 0; i < N; i++) s = s.pipeThrough(new TransformStream());"
            + " const r = s.getReader(); c.enqueue('x'); log((await r.read()).value); c.close(); log((await r.read()).done);",
        "x|true"
    )]
    [InlineData(
        "let up; let s = new ReadableStream({ cancel(w) { up = w; } }); for (let i = 0; i < N; i++) s = s.pipeThrough(new TransformStream());"
            + " await s.cancel('leaf'); while (!up) await new Promise(r => setTimeout(r)); log(up);",
        "leaf"
    )]
    [InlineData(
        "const first = new AbortController(); let signal = first.signal, told = 0; const all = [];"
            + " for (let i = 0; i < N; i++) { let next; const to = new WritableStream({ start(c) { next = c.signal; }, abort() { told++; } }); all.push(new ReadableStream().pipeTo(to, { signal }).catch(e => e)); signal = next; }"
            + " await null; first.abort('enough'); log(signal.aborted, signal.reason); log(new Set(await Promise.all(all)).size, told === N);",
        "true enough|1 true"
    )]
    [InlineData(
        "const first = new AbortController(); let signal = first.signal; for (let i = 0; i < N; i++) signal = AbortSignal.any([signal]); first.abort('enough'); log(signal.reason);",
        "enough"
    )]
    [InlineData(
        "const first = new AbortController(); let r = new Request('https://a.test/', { signal: first.signal }); for (let i = 0; i < N; i++) { r = i % 2 ? r.clone() : new Request(r); r.signal; } first.abort('enough'); log(r.signal.reason);",
        "enough"
    )]
    public void A_chain_a_script_builds_is_gone_through_to_its_end(string script, string expected) =>
        Assert.Equal(expected, LogOf(script));

    // A chain whose links are the script's own functions is as deep as calls may be.
    [Theory]
    [InlineData(
        "let s = new ReadableStream(); for (let i = 0; i < N; i++) { const before = s; s = new ReadableStream({ cancel(w) { return before.cancel(w); } }); } await s.cancel('leaf').catch(e => log(e.name)); log('alive');"
    )]
    [InlineData(
        "let s = new ReadableStream(); for (let i = 0; i < N; i++) { const r = s.getReader(); s = new ReadableStream({ pull() { return r.read(); } }, { highWaterMark: 0 }); }"
            + " s.getReader().read().catch(e => log(e.name)); await null; await new Promise(r => setTimeout(r)); log('alive');"
    )]
    [InlineData(
        "let s = new WritableStream(); for (let i = 0; i < N; i++) { const before = s; s = new WritableStream({ abort(w) { return before.abort(w); } }); } await null; await s.abort('leaf').catch(e => log(e.name)); log('alive');"
    )]
    [InlineData(
        "let c = new AbortController(); for (let i = 0; i < N; i++) { const before = c; c = new AbortController(); c.signal.onabort = () => before.abort(); } c.abort(); log('alive');"
    )]
    [InlineData(
        "let s = new WritableStream(), first = s; for (let i = 0; i < N; i++) { const w = s.getWriter(); s = new WritableStream({ write(x) { return w.write(x); } }); }"
            + " await null; s.getWriter().write('x').catch(e => log(e.name)); await new Promise(r => setTimeout(r)); log('alive');"
    )]
    public void A_chain_of_a_scripts_own_functions_ends_in_an_error_at_most(string script) =>
        Assert.Contains("alive", LogOf(script).Split('|'));

    private static string LogOf(string script)
    {
        string result = "";
        var thread = new Thread(
            () =>
            {
                const string Address = "https://site.test/";
                using NetworkPage page = new FakeNetwork()
                    .Html(
                        Address,
                        $"<!doctype html><body><script>const N = {Depth}; const log = (...a) => console.log(...a); (async () => {{ {script} }})().catch(e => log(String(e)));</script>"
                    )
                    .Page(limits: Limits);
                page.Load(new WebNavigation { Address = Address });
                page.Settle();
                result = string.Join('|', page.Log.Concat(page.View.Report.Items.Select(static item => item.Message)));
            },
            StackSize
        );
        thread.Start();
        thread.Join();
        return result;
    }
}
