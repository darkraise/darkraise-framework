namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class StreamTests
{
    private static List<string> LogOf(string script)
    {
        using Scripted.Page page = Scripted.Open("", $"(async () => {{ {script} }})().catch((e) => console.log(String(e)));");
        page.Settle();
        return page.Log;
    }

    [Theory]
    [InlineData(
        "const s = new ReadableStream({ start(c) { c.enqueue('a'); c.enqueue('b'); c.close(); } }); const r = s.getReader(); console.log(s.locked, JSON.stringify([await r.read(), await r.read(), await r.read()])); await r.closed; console.log('closed');",
        "true [{\"value\":\"a\",\"done\":false},{\"value\":\"b\",\"done\":false},{\"done\":true}]|closed"
    )]
    [InlineData(
        "let n = 0; const s = new ReadableStream({ async pull(c) { c.enqueue(n++); if (n === 3) c.close(); } }); const all = []; for await (const x of s) all.push(x); console.log(all.join(), s.locked);",
        "0,1,2 false"
    )]
    [InlineData(
        "const s = new ReadableStream({ cancel(why) { console.log('canceled', why); } }); await s.cancel('enough'); console.log((await s.getReader().read()).done);",
        "canceled enough|true"
    )]
    [InlineData(
        "const s = new ReadableStream({ start(c) { c.enqueue(1); }, cancel(why) { console.log('canceled', why); } }); for await (const x of s) break; console.log(s.locked);",
        "canceled undefined|false"
    )]
    [InlineData(
        "const s = new ReadableStream({ pull(c) { c.error(new RangeError('no')); } }); const r = s.getReader(); try { await r.read(); } catch (e) { console.log(e.name); } try { await r.closed; } catch (e) { console.log(e.message); }",
        "RangeError|no"
    )]
    [InlineData("const s = new ReadableStream({ start() { throw new RangeError('at once'); } });", "RangeError: at once")]
    [InlineData(
        "const [a, b] = new ReadableStream({ start(c) { c.enqueue(1); c.enqueue(2); c.close(); } }).tee(); const all = async (s) => { const l = []; for await (const x of s) l.push(x); return l.join(); }; console.log(await all(a), await all(b));",
        "1,2 1,2"
    )]
    [InlineData(
        "const [a, b] = new ReadableStream({ cancel(why) { console.log(why.join()); } }).tee(); const first = a.cancel('x'); await b.cancel('y'); await first; console.log('both');",
        "x,y|both"
    )]
    [InlineData(
        "const s = new ReadableStream({ start(c) { console.log(c.desiredSize); c.enqueue('abc'); console.log(c.desiredSize); } }, { highWaterMark: 5, size: (x) => x.length });",
        "5|2"
    )]
    [InlineData(
        "const s = new ReadableStream({}, new CountQueuingStrategy({ highWaterMark: 0 })); const r = s.getReader(); const p = r.read(); r.releaseLock(); try { await p; } catch (e) { console.log(e.name); } console.log(s.locked, r === s.getReader());",
        "TypeError|false false"
    )]
    [InlineData(
        "const s = new Blob(['héllo']).stream(); const d = new TextDecoder(); let t = ''; for await (const x of s) t += d.decode(x, { stream: true }); console.log(t);",
        "héllo"
    )]
    [InlineData(
        "const s = new Blob([new Uint8Array(70000)]).stream(); const sizes = []; for await (const x of s) sizes.push(x.length); console.log(sizes.join());",
        "65536,4464"
    )]
    [InlineData(
        "const r = new ReadableStream({ async pull(c) { await null; c.enqueue(1); await null; console.log('pulled'); } }).getReader(); await r.read(); await r.read(); console.log('two');",
        "pulled|two|pulled|pulled"
    )]
    public void A_stream_is_read_as_in_Chrome(string script, string expected) =>
        Assert.Equal(expected, string.Join('|', LogOf(script)));

    [Theory]
    [InlineData(
        "s.getReader(); s.getReader()",
        "TypeError: Failed to execute 'getReader' on 'ReadableStream': ReadableStreamDefaultReader constructor can only accept readable streams that are not yet locked to a reader"
    )]
    [InlineData(
        "s.getReader({ mode: 'byob' })",
        "TypeError: Failed to execute 'getReader' on 'ReadableStream': Cannot use a BYOB reader with a non-byte stream"
    )]
    [InlineData("s.getReader(); s.tee()", "TypeError: Failed to execute 'tee' on 'ReadableStream': Cannot tee a locked stream")]
    [InlineData("new ReadableStream({ pull: 1 })", "TypeError: Failed to construct 'ReadableStream': pull is not a function")]
    [InlineData(
        "new ReadableStream({}, { highWaterMark: -1 })",
        "RangeError: Failed to construct 'ReadableStream': A queuing strategy's highWaterMark property must be a nonnegative, non-NaN number"
    )]
    [InlineData(
        "new ReadableStream({ start(c) { c.close(); c.enqueue(1); } })",
        "TypeError: Failed to execute 'enqueue' on 'ReadableStreamDefaultController': Cannot enqueue a chunk into a readable stream that is closed or has been requested to be closed"
    )]
    public void What_a_stream_does_not_do_is_refused(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("", "const s = new ReadableStream();");

        Assert.Equal(expected, page.Throws(source));
    }

    [Fact]
    public void A_stream_made_of_a_hundred_thousand_others_is_no_end_of_the_process()
    {
        using Scripted.Page page = Scripted.Open("", "");

        Assert.Equal(
            "true",
            page.Eval(
                "(() => { let s = new ReadableStream(); const all = []; for (let i = 0; i < 100000; i++) { const [a, b] = s.tee(); all.push(a); s = b; } for (const a of all) a.cancel().catch(() => {}); s.cancel().catch(() => {}); return true; })()"
            )
        );
    }

    [Theory]
    [InlineData("for (;;) await null, c.enqueue(new Uint8Array(1e6));")]
    [InlineData("c.enqueue(1); const [a] = s.tee(); let b = a; for (;;) [b] = b.tee();")]
    [InlineData(
        "const w = new WritableStream({ write: () => new Promise(() => {}) }).getWriter(); for (;;) { w.write(new Uint8Array(1e6)); await null; }"
    )]
    [InlineData("let t = s; for (;;) { t = t.pipeThrough(new TransformStream()); await null; }")]
    [InlineData(
        "const d = new DecompressionStream('gzip'); const p = new Blob([new Uint8Array(4e7)]).stream().pipeThrough(new CompressionStream('gzip')); const l = []; for await (const x of p.pipeThrough(d)) l.push(x); for (;;) l.push(new Uint8Array(1e6));"
    )]
    public void A_stream_without_end_ends_the_script_that_fills_it(string script)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $"let c; const s = new ReadableStream({{ start(x) {{ c = x; }} }}); (async () => {{ {script} }})();"
        );
        page.Settle();

        Assert.NotNull(
            page.View.Dom!.Engine.StoppedBy
                ?? (object?)page.View.Report.Items.FirstOrDefault(static i => i.Kind == Darkraise.Web.PageIssueKind.Limit)
        );
    }
}
