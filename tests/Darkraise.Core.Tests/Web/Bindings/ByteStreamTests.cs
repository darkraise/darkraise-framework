namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class ByteStreamTests
{
    private static string LogOf(string script)
    {
        using Scripted.Page page = Scripted.Open("", $"(async () => {{ {script} }})().catch((e) => console.log(String(e)));");
        page.Settle();
        return string.Join('|', page.Log);
    }

    [Theory]
    [InlineData(
        "const s = new ReadableStream({ type: 'bytes', start(c) { console.log(c.desiredSize, c.byobRequest); c.enqueue(new Uint8Array([1, 2])); c.enqueue(new Uint16Array([3])); c.close(); } }); for await (const x of s) console.log(x.constructor.name, x.join());",
        "0 null|Uint8Array 1,2|Uint8Array 3,0"
    )]
    [InlineData(
        "const r = new Blob(['abcdef']).stream().getReader({ mode: 'byob' }); const d = new TextDecoder(); for (;;) { const { value, done } = await r.read(new Uint8Array(4)); console.log(done, value.byteLength, d.decode(value)); if (done) break; }",
        "false 4 abcd|false 2 ef|true 0 "
    )]
    [InlineData(
        "const s = new ReadableStream({ type: 'bytes', pull(c) { const v = c.byobRequest.view; v[0] = 7; v[1] = 8; console.log(v.byteOffset, v.byteLength); c.byobRequest.respond(2); } }); const r = s.getReader({ mode: 'byob' }); const { value } = await r.read(new Uint8Array(new ArrayBuffer(8), 2, 5)); console.log(value.join(), value.byteOffset, value.buffer.byteLength);",
        "2 5|7,8 2 8"
    )]
    [InlineData(
        "const s = new ReadableStream({ type: 'bytes', autoAllocateChunkSize: 3, pull(c) { c.byobRequest.view[0] = 9; c.byobRequest.respond(1); } }); console.log((await s.getReader().read()).value.join());",
        "9"
    )]
    // An element of two bytes comes whole, and what is over waits for the next one.
    [InlineData(
        "let n = 0; const s = new ReadableStream({ type: 'bytes', pull(c) { c.enqueue(new Uint8Array([++n, 0, 5].slice(0, n === 1 ? 3 : 1))); } }); const r = s.getReader({ mode: 'byob' }); console.log((await r.read(new Uint16Array(4))).value.join(), (await r.read(new Uint16Array(4))).value.join());",
        "1 517"
    )]
    [InlineData(
        "let n = 0; const s = new ReadableStream({ type: 'bytes', pull(c) { c.enqueue(new Uint8Array([++n])); } }); const r = s.getReader({ mode: 'byob' }); console.log((await r.read(new Uint8Array(5), { min: 3 })).value.join());",
        "1,2,3"
    )]
    [InlineData(
        "let c; const s = new ReadableStream({ type: 'bytes', start(x) { c = x; } }); const r = s.getReader({ mode: 'byob' }); const p = r.read(new Uint8Array(2)); await null; c.close(); c.byobRequest.respond(0); const { value, done } = await p; await r.closed; console.log(done, value.byteLength);",
        "true 0"
    )]
    [InlineData(
        "let c; const s = new ReadableStream({ type: 'bytes', start(x) { c = x; }, cancel(why) { console.log(why); } }); const r = s.getReader({ mode: 'byob' }); const p = r.read(new Uint8Array(2)); await r.cancel('enough'); const { value, done } = await p; console.log(done, value);",
        "enough|true undefined"
    )]
    // What a reader that left had asked for goes to the next one.
    [InlineData(
        "let c; const s = new ReadableStream({ type: 'bytes', start(x) { c = x; } }); const r = s.getReader({ mode: 'byob' }); const p = r.read(new Uint8Array(2)); await null; const q = c.byobRequest; r.releaseLock(); await p.catch((e) => console.log(e.name)); q.view[0] = 4; q.respond(1); console.log((await s.getReader().read()).value.join());",
        "TypeError|4"
    )]
    [InlineData(
        "const [a, b] = new Blob(['ab']).stream().tee(); const x = await a.getReader({ mode: 'byob' }).read(new Uint8Array(9)); const y = await b.getReader().read(); console.log(x.value.join(), y.value.join(), x.value.buffer === y.value.buffer);",
        "97,98 97,98 false"
    )]
    [InlineData(
        "let c; const s = new ReadableStream({ type: 'bytes', start(x) { c = x; } }); const r = s.getReader({ mode: 'byob' }); const p = r.read(new Uint8Array(2)); await null; c.byobRequest.respondWithNewView(new Uint8Array([5, 6])); console.log((await p).value.join(), c.byobRequest);",
        "5,6 null"
    )]
    public void Bytes_are_read_into_the_buffers_of_a_reader(string script, string expected) =>
        Assert.Equal(expected, LogOf(script));

    [Theory]
    [InlineData(
        "new ReadableStream({ type: 'bytes' }, { size() {} })",
        "RangeError: Failed to construct 'ReadableStream': Cannot create byte stream with size() defined on the strategy"
    )]
    [InlineData(
        "new ReadableStream({ type: 'words' })",
        "TypeError: Failed to construct 'ReadableStream': The provided value 'words' is not a valid enum value of type ReadableStreamType."
    )]
    [InlineData(
        "new ReadableStream({ type: 'bytes', start(c) { c.enqueue('text'); } })",
        "TypeError: Failed to execute 'enqueue' on 'ReadableByteStreamController': parameter 1 is not of type 'ArrayBufferView'."
    )]
    [InlineData(
        "await new Blob(['a']).stream().getReader({ mode: 'byob' }).read(new Uint8Array(2), { min: 3 })",
        "RangeError: Failed to execute 'read' on 'ReadableStreamBYOBReader': options.min must be at most the length of the view"
    )]
    [InlineData(
        "ReadableStreamDefaultReader.prototype.read.call(new Blob(['a']).stream().getReader({ mode: 'byob' })).catch((e) => console.log(e.message))",
        "Illegal invocation"
    )]
    [InlineData(
        "let c; const r = new ReadableStream({ type: 'bytes', start(x) { c = x; } }).getReader({ mode: 'byob' }); r.read(new Uint8Array(2)); await null; c.byobRequest.respond(3)",
        "RangeError: bytesWritten out of range"
    )]
    [InlineData(
        "let c; const r = new ReadableStream({ type: 'bytes', start(x) { c = x; } }).getReader({ mode: 'byob' }); r.read(new Uint8Array(2)); await null; const q = c.byobRequest; q.respond(1); q.respond(1)",
        "TypeError: Failed to execute 'respond' on 'ReadableStreamBYOBRequest': This BYOB request has been invalidated"
    )]
    public void What_a_stream_of_bytes_does_not_do_is_refused(string script, string expected) =>
        Assert.Equal(expected, LogOf(script));
}
