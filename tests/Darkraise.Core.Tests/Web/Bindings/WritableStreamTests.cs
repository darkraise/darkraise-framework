using Darkraise.Tests.Web.Page;

namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class WritableStreamTests
{
    // A stream of the texts a, b and c; one that tells what is written into it.
    private const string Helpers = """
        const abc = () => new ReadableStream({ start(c) { for (const x of 'abc') c.enqueue(x); c.close(); }, cancel(why) { console.log('canceled ' + why); } });
        const sink = (more) => new WritableStream({ write(x) { console.log('+' + x); }, close() { console.log('close'); }, abort(why) { console.log('abort ' + why); }, ...more });
        const textOf = async (s) => { let t = ''; for await (const x of s) t += x; return t; };
        const blobOf = async (s) => { const parts = []; for await (const x of s) parts.push(x); return new Blob(parts); };
        const hex = (s) => Uint8Array.from(s.match(/../g) ?? [], (x) => parseInt(x, 16));
        """;

    private static List<string> LogOf(string script)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $"{Helpers} (async () => {{ {script} }})().catch((e) => console.log(String(e)));"
        );
        page.Settle();
        return page.Log;
    }

    [Theory]
    [InlineData(
        "const s = sink(); const w = s.getWriter(); console.log(s.locked, w.desiredSize); w.write('a'); console.log(w.desiredSize); w.write('b'); await w.close(); await w.closed; console.log('closed', w.desiredSize);",
        "true 1|0|+a|+b|close|closed 0"
    )]
    [InlineData(
        "let done; const w = sink({ write: () => new Promise((r) => (done = r)) }).getWriter(); await w.ready; const p = w.write(1); let is = false; w.ready.then(() => (is = true)); await null; console.log(is); done(); await p; await null; console.log(is);",
        "false|true"
    )]
    [InlineData(
        "const w = sink({ write() { throw new RangeError('no'); } }).getWriter(); await w.write(1).catch((e) => console.log(e.message)); await w.closed.catch((e) => console.log(e.name)); await w.write(2).catch((e) => console.log('again ' + e.name)); console.log(w.desiredSize);",
        "no|RangeError|again RangeError|null"
    )]
    [InlineData(
        "let signal; const w = sink({ start(c) { signal = c.signal; } }).getWriter(); await w.ready; w.write('x').catch(() => {}); await w.abort('why'); console.log(signal.aborted, signal.reason); await w.closed.catch((e) => console.log('closed ' + e));",
        "+x|abort why|true why|closed why"
    )]
    [InlineData(
        "const s = sink(); const w = s.getWriter(); w.releaseLock(); console.log(s.locked); await w.write(1).catch((e) => console.log(e.name)); await w.ready.catch((e) => console.log(e.name)); await s.close(); await s.close();",
        "false|TypeError|TypeError|close|TypeError: Failed to execute 'close' on 'WritableStream': Cannot close a closed writable stream"
    )]
    [InlineData(
        "new WritableStream({ type: 'bytes' })",
        "RangeError: Failed to construct 'WritableStream': Invalid type is specified"
    )]
    [InlineData(
        "let c; const s = sink({ start(x) { c = x; } }); await null; c.error('gone'); await s.getWriter().closed.catch(console.log);",
        "gone"
    )]
    public void A_stream_is_written_to_as_in_Chrome(string script, string expected) =>
        Assert.Equal(expected, string.Join('|', LogOf(script)));

    [Theory]
    [InlineData("const to = sink(); await abc().pipeTo(to); console.log(to.locked);", "+a|+b|+c|close|false")]
    [InlineData(
        "const to = sink(); await abc().pipeTo(to, { preventClose: true }); await to.close(); console.log('own')",
        "+a|+b|+c|close|own"
    )]
    [InlineData(
        "const from = new ReadableStream({ pull(c) { c.error('bad'); } }); await from.pipeTo(sink()).catch((e) => console.log('failed ' + e));",
        "abort bad|failed bad"
    )]
    [InlineData(
        "const from = new ReadableStream({ pull(c) { c.enqueue(1); }, cancel(why) { console.log('canceled ' + why); } }); await from.pipeTo(sink({ write() { throw 'full'; } })).catch((e) => console.log('failed ' + e)); console.log(from.locked);",
        "canceled full|failed full|false"
    )]
    [InlineData(
        "const c = new AbortController(); const from = new ReadableStream({ async pull(x) { await null; x.enqueue(1); }, cancel(why) { console.log('canceled ' + why); } }); const p = from.pipeTo(sink({ write() { c.abort('stop'); } }), { signal: c.signal }); await p.catch((e) => console.log('failed ' + e));",
        "canceled stop|abort stop|failed stop"
    )]
    [InlineData(
        "const up = new TransformStream({ transform(x, c) { c.enqueue(x.toUpperCase()); c.enqueue('.'); }, flush(c) { c.enqueue('!'); } }); console.log(await textOf(abc().pipeThrough(up)));",
        "A.B.C.!"
    )]
    [InlineData("console.log(await textOf(abc().pipeThrough(new TransformStream())));", "abc")]
    [InlineData(
        "const s = abc().pipeThrough(new TransformStream({ transform() { throw new RangeError('no'); } })); await textOf(s);",
        "canceled RangeError: no|RangeError: no"
    )]
    [InlineData(
        "const s = abc().pipeThrough(new TransformStream({ transform(x, c) { c.enqueue(x); c.terminate(); } })); console.log(await textOf(s));",
        "canceled TypeError: The transform stream has been terminated|a"
    )]
    [InlineData(
        "const s = abc(); s.getReader(); await s.pipeTo(sink())",
        "TypeError: Failed to execute 'pipeTo' on 'ReadableStream': Cannot pipe a locked stream"
    )]
    [InlineData("console.log(await textOf(ReadableStream.from(['x', Promise.resolve('y')])));", "xy")]
    [InlineData(
        "const s = ReadableStream.from((async function* () { try { yield 1; yield 2; } finally { console.log('left'); } })()); for await (const x of s) { console.log(x); break; }",
        "1|left"
    )]
    public void One_stream_leads_into_another(string script, string expected) =>
        Assert.Equal(expected, string.Join('|', LogOf(script)));

    [Theory]
    [InlineData(
        "const s = new ReadableStream({ start(c) { c.enqueue(hex('48c3')); c.enqueue(hex('a9')); c.close(); } }).pipeThrough(new TextDecoderStream()); const l = []; for await (const x of s) l.push(x); console.log(l.join());",
        "H,é"
    )]
    [InlineData(
        "await textOf(new Blob([hex('ff')]).stream().pipeThrough(new TextDecoderStream('utf-8', { fatal: true })))",
        "TypeError: The encoded data was not valid."
    )]
    [InlineData(
        "const s = ReadableStream.from(['a\\ud83d', '\\ude00', '\\ud83d']).pipeThrough(new TextEncoderStream()); const l = []; for await (const x of s) l.push(x.join()); console.log(l.join('/'));",
        "97/240,159,152,128/239,191,189"
    )]
    [InlineData(
        "const d = new TextDecoderStream('latin1', { ignoreBOM: true }); console.log(d.encoding, d.fatal, d.ignoreBOM, new TextEncoderStream().encoding);",
        "windows-1252 false true utf-8"
    )]
    public void Text_and_bytes_are_streams_of_each_other(string script, string expected) =>
        Assert.Equal(expected, string.Join('|', LogOf(script)));

    // "hello hello hello hello" as Python's gzip and zlib pack it.
    private const string Gzip = "1f8b08000000000002ffcb48cdc9c957c8402701e3513d8d17000000";
    private const string Zlib = "789ccb48cdc9c957c8402701680308b1";
    private const string Raw = "cb48cdc9c957c8402701";

    [Theory]
    [InlineData("gzip", Gzip, "hello hello hello hello")]
    [InlineData("gzip", Gzip + Gzip, "hello hello hello hellohello hello hello hello")]
    [InlineData("deflate", Zlib, "hello hello hello hello")]
    [InlineData("deflate-raw", Raw, "hello hello hello hello")]
    [InlineData("gzip", "1f8b08000000000002ffcb48cdc9c957", "TypeError: The compressed data was not valid.")]
    [InlineData("gzip", "1f8b08000000000002ffcb48cdc9c957c8402701e3513d8d", "TypeError: The compressed data was not valid.")]
    [InlineData("gzip", "1f8b", "TypeError: The compressed data was not valid.")]
    [InlineData("gzip", "", "TypeError: The compressed data was not valid.")]
    [InlineData(
        "gzip",
        "1f8b08000000000002ffcb48cdc9c957c8402701e4513d8d17000000",
        "TypeError: The compressed data was not valid."
    )]
    [InlineData("gzip", Zlib, "TypeError: The compressed data was not valid.")]
    [InlineData("deflate", "789ccb48cdc9c957", "TypeError: The compressed data was not valid.")]
    [InlineData("deflate-raw", "cb48cdc9c957", "TypeError: The compressed data was not valid.")]
    public void Packed_bytes_are_unpacked_or_refused(string format, string bytes, string expected) =>
        Assert.Equal(
            [expected],
            LogOf(
                $"const s = new Blob([hex('{bytes}')]).stream(); console.log(await (await blobOf(s.pipeThrough(new DecompressionStream('{format}')))).text());"
            )
        );

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("deflate-raw")]
    public void What_was_packed_is_unpacked_in_pieces(string format) =>
        Assert.Equal(
            ["100000 true", "0"],
            LogOf(
                $$"""
                const packed = async (parts) => (await blobOf(new Blob(parts).stream().pipeThrough(new CompressionStream('{{format}}')))).bytes();
                const unpacked = async (bytes, size) => { const parts = []; for (let i = 0; i < bytes.length; i += size) parts.push(bytes.slice(i, i + size)); return (await blobOf(ReadableStream.from(parts).pipeThrough(new DecompressionStream('{{format}}')))).text(); };
                const bytes = await packed(['0123456789'.repeat(10000)]);
                console.log((await unpacked(bytes, 7)).length, (await unpacked(bytes, 1)) === '0123456789'.repeat(10000));
                console.log((await unpacked(await packed([]), 100)).length);
                """
            )
        );

    [Theory]
    [InlineData(
        "const o = []; await one(1).pipeTo(new WritableStream({ write(c) { o.push(c) }, close() { o.push('closed') } })); console.log(o.join())",
        "1,closed"
    )]
    [InlineData(
        "const o = []; await one(1).pipeTo(new WritableStream({ write(c) { o.push(c) }, close() { o.push('closed') } }), { preventClose: true }); console.log(o.join())",
        "1"
    )]
    [InlineData(
        "console.log(await new Response(one(new TextEncoder().encode('hello')).pipeThrough(new TextDecoderStream()).pipeThrough(new TextEncoderStream())).text())",
        "hello"
    )]
    [InlineData(
        "console.log(await new Response(one(new TextEncoder().encode('hello')).pipeThrough(new CompressionStream('gzip')).pipeThrough(new DecompressionStream('gzip'))).text())",
        "hello"
    )]
    public void The_last_chunk_of_a_stream_is_written_before_the_end(string script, string expected)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<script>const one = value => new ReadableStream({{ start(c) {{ c.enqueue(value); c.close(); }} }}); (async () => {{ {script} }})()</script>"
        );
        page.Settle();
        Assert.Equal([expected], page.Log);
    }
}
