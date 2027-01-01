using System.Text;
using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class FetchTests
{
    private const string Api = "https://site.test/dir/api";

    // Runs a script over a network with one answer, and gives what it logged.
    private static string LogOf(string script, FakeNetwork? network = null)
    {
        network ??= new FakeNetwork().Give(
            Api,
            "application/json",
            "{\"a\":[1,\"é\"]}",
            headers: [("X-One", "1"), ("Content-Type", "application/json")]
        );
        using NetworkPage page = network.OpenHtml("<script></script>");
        Run(page, $"(async () => {{ {script} }})().catch((e) => console.log(String(e)));");
        page.Settle();
        return string.Join('|', page.Log);
    }

    // As a script of the page runs: with the microtasks after it.
    private static void Run(NetworkPage page, string script)
    {
        page.Run(script);
        page.View.Dom!.Checkpoint();
    }

    [Theory]
    [InlineData(
        "const r = await fetch('api'); console.log(r.status, r.ok, r.type, r.url, r.redirected, r.headers.get('x-one'))",
        "200 true basic https://site.test/dir/api false 1"
    )]
    [InlineData("const r = await fetch('api'); console.log((await r.json()).a.join(), r.bodyUsed)", "1,é true")]
    [InlineData(
        "const r = await fetch('api'); console.log(await r.clone().text(), await r.text())",
        "{\"a\":[1,\"é\"]} {\"a\":[1,\"é\"]}"
    )]
    [InlineData(
        "const r = await fetch('api'); const c = r.clone(); for await (const x of c.body) console.log(x.length); for await (const x of r.body) console.log(x.length);",
        "14|14"
    )]
    [InlineData(
        "const u = URL.createObjectURL(new Blob(['abcdef'], { type: 'text/plain' })); for (const range of ['bytes=1-3', 'bytes = 4-', 'bytes=-2', 'bytes=2-99']) { const r = await fetch(u, { headers: { range } }); console.log(r.status, r.statusText, r.headers.get('content-range'), await r.text()); }",
        "206 Partial Content bytes 1-3/6 bcd|206 Partial Content bytes 4-5/6 ef|206 Partial Content bytes 4-5/6 ef|206 Partial Content bytes 2-5/6 cdef"
    )]
    [InlineData(
        "const u = URL.createObjectURL(new Blob(['abcdef'])); for (const range of ['bytes=6-7', 'bytes=3-1', 'bytes=0-1,3-4', 'bytes=-', 'bytes=-0', 'items=0-1']) await fetch(u, { headers: { range } }).then((r) => console.log(range, r.status), (e) => console.log(e.name));",
        "TypeError|TypeError|TypeError|TypeError|TypeError|TypeError"
    )]
    [InlineData("const c = new Response('abc').clone(); console.log(await c.text())", "abc")]
    [InlineData(
        "const r = new Response('abc'); r.body; const c = r.clone(); console.log(await c.text(), await r.text())",
        "abc abc"
    )]
    [InlineData("const r = await fetch('api'); console.log((await r.arrayBuffer()).byteLength)", "14")]
    [InlineData("const r = await fetch('api'); const b = await r.blob(); console.log(b.size, b.type)", "14 application/json")]
    [InlineData(
        "const r = await fetch('api'); await r.text(); await r.text()",
        "TypeError: Failed to execute 'text' on 'Response': body stream already read"
    )]
    [InlineData(
        "const r = await fetch('api'); r.body.getReader(); await r.text()",
        "TypeError: Failed to execute 'text' on 'Response': body stream is locked"
    )]
    [InlineData(
        "const r = await fetch('api'); const d = new TextDecoder(); let t = ''; for await (const x of r.body) t += d.decode(x, { stream: true }); console.log(t, r.bodyUsed)",
        "{\"a\":[1,\"é\"]} true"
    )]
    [InlineData("const r = await fetch('none'); console.log(r.status, r.ok, (await r.text()).length)", "404 false 0")]
    [InlineData("const r = await fetch('api', { method: 'head' }); console.log(r.body)", "null")]
    [InlineData(
        "const r = await fetch('api'); r.headers.set('a', 'b')",
        "TypeError: Failed to execute 'set' on 'Headers': Headers are immutable"
    )]
    [InlineData(
        "const r = await fetch('data:text/x;charset=utf-8,a%20b#c'); console.log(r.status, r.type, r.headers.get('content-type'), await r.text())",
        "200 basic text/x;charset=utf-8 a b"
    )]
    [InlineData(
        "const u = URL.createObjectURL(new Blob(['abc'], { type: 'x/y' })); const r = await fetch(u); console.log(await r.text(), r.headers.get('content-type'), r.url === u); URL.revokeObjectURL(u); await fetch(u)",
        "abc x/y true|TypeError: Failed to fetch"
    )]
    [InlineData("await fetch('file:///etc/passwd')", "TypeError: Failed to fetch")]
    [InlineData(
        "await fetch('https://a:b@site.test/')",
        "TypeError: Failed to execute 'fetch' on 'Window': Request cannot be constructed from a URL that includes credentials: https://a:b@site.test/"
    )]
    [InlineData("await fetch('api', { integrity: 'sha256-AAAA' })", "TypeError: Failed to fetch")]
    [InlineData("const r = await fetch('api', { integrity: 'md5-x' }); console.log(r.ok)", "true")]
    [InlineData("await fetch()", "TypeError: Failed to execute 'fetch' on 'Window': 1 argument required, but only 0 present.")]
    // The order of what a script sees: the call, its microtasks, and the answer in a task.
    [InlineData(
        "fetch('api').then(() => console.log('answer')); Promise.resolve().then(() => console.log('microtask')); console.log('call')",
        "call|microtask|answer"
    )]
    public void Fetch_answers_as_in_Chrome(string script, string expected) => Assert.Equal(expected, LogOf(script));

    [Fact]
    public void A_request_is_sent_as_the_script_says()
    {
        FakeNetwork network = new FakeNetwork().Give("https://other.test/x", null, "");
        LogOf(
            """
            await fetch('https://other.test/x#part', {
                method: 'post', body: 'é', mode: 'cors', credentials: 'include', redirect: 'manual', cache: 'no-store',
                referrerPolicy: 'unsafe-url', headers: { 'X-A': ' 1 ', 'Cookie': 'no', 'sec-x': 'no' },
            });
            """,
            network
        );

        NetworkRequest request = network.Requests[1];
        Assert.Equal("POST", request.Method);
        Assert.Equal("https://other.test/x#part", request.Address);
        Assert.Equal("é", Encoding.UTF8.GetString(request.Body!.Value.Span));
        Assert.Equal(
            ["X-A: 1", "Content-Type: text/plain;charset=UTF-8"],
            request.Headers.Select(header => $"{header.Name}: {header.Value}")
        );
        Assert.Equal(NetworkDestination.Fetch, request.Destination);
        Assert.Equal(NetworkMode.Cors, request.Mode);
        Assert.Equal(NetworkCredentials.Include, request.Credentials);
        Assert.Equal(NetworkRedirect.Manual, request.Redirect);
        Assert.Equal(NetworkCacheMode.NoStore, request.CacheMode);
        Assert.Equal(NetworkReferrerPolicy.UnsafeUrl, request.ReferrerPolicy);
        Assert.Equal("https://site.test/dir/page.html", request.Referrer);
        Assert.Equal("https://site.test", request.Initiator!.Origin.ToString());
    }

    [Theory]
    [InlineData("await fetch('api', { mode: 'no-cors' })", "NoCors SameOrigin Follow Default")]
    [InlineData(
        "await fetch('api', { mode: 'same-origin', cache: 'only-if-cached', redirect: 'error', credentials: 'omit' })",
        "SameOrigin Omit Error OnlyKept"
    )]
    [InlineData("await fetch(new Request('api', { cache: 'no-cache' }))", "Cors SameOrigin Follow Revalidate")]
    [InlineData("await fetch('api', { headers: { 'If-None-Match': '\"1\"' } })", "Cors SameOrigin Follow NoStore")]
    public void The_modes_reach_the_network(string script, string expected)
    {
        var network = new FakeNetwork();
        LogOf(script, network);

        NetworkRequest request = network.Requests[1];
        Assert.Equal(expected, $"{request.Mode} {request.Credentials} {request.Redirect} {request.CacheMode}");
    }

    [Theory]
    [InlineData("new Request('api').url", "https://site.test/dir/api")]
    [InlineData(
        "(r => [r.method, r.mode, r.credentials, r.cache, r.redirect, r.referrer, r.referrerPolicy, r.duplex].join())(new Request('api', { method: 'put' }))",
        "PUT,cors,same-origin,default,follow,about:client,,half"
    )]
    [InlineData("new Request(new Request('api', { method: 'patch', body: 'x' }), { credentials: 'omit' }).method", "patch")]
    [InlineData(
        "(() => { const a = new Request('api', { method: 'POST', body: 'x' }); new Request(a); return a.bodyUsed; })()",
        "true"
    )]
    [InlineData(
        "new Request('api', { referrer: 'https://site.test/x' }).referrer + new Request('api', { referrer: 'https://other.test/x' }).referrer",
        "https://site.test/xabout:client"
    )]
    [InlineData(
        "(() => { const c = new AbortController(); const r = new Request('api', { signal: c.signal }); const s = r.signal; c.abort(); return [s === c.signal, s.aborted, r.clone().signal.aborted]; })()",
        "false,true,true"
    )]
    [InlineData(
        "[...new Request('api', { mode: 'no-cors', headers: { Accept: 'a', 'X-A': 'b', 'Content-Type': 'application/json' } }).headers].join()",
        "accept,a"
    )]
    [InlineData(
        "(r => [r.status, r.ok, r.type, r.statusText, r.url].join())(new Response('x', { status: 299, statusText: 'Fine' }))",
        "299,true,default,Fine,"
    )]
    [InlineData("(r => [r.status, r.type, r.body].join())(Response.error())", "0,error,")]
    [InlineData("(r => [r.status, r.headers.get('location')].join())(Response.redirect('/x', 301))", "301,https://site.test/x")]
    [InlineData("Response.json({ a: 1 }).headers.get('content-type')", "application/json")]
    [InlineData(
        "new Response(new URLSearchParams('a=b')).headers.get('content-type')",
        "application/x-www-form-urlencoded;charset=UTF-8"
    )]
    [InlineData(
        "new Response(new FormData()).headers.get('content-type').startsWith('multipart/form-data; boundary=----WebKitFormBoundary')",
        "true"
    )]
    // Headers.
    [InlineData("[...new Headers([['B', '1'], ['a', ' 2 '], ['b', '3']])].join('|')", "a,2|b,1, 3")]
    [InlineData(
        "(h => { h.append('Set-Cookie', 'a'); h.append('set-cookie', 'b'); return h.getSetCookie().length + [...h.keys()].join(); })(new Headers())",
        "2set-cookie,set-cookie"
    )]
    [InlineData(
        "(h => { h.set('A', '2'); h.delete('b'); return [h.get('a'), h.has('b'), h.get('c')].join(); })(new Headers({ a: 1, b: 2 }))",
        "2,false,"
    )]
    [InlineData("navigator.onLine", "true")]
    public void Requests_and_answers_are_made_as_in_Chrome(string source, string expected)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<script></script>");

        Assert.Equal(expected, page.Eval(source));
    }

    [Theory]
    [InlineData(
        "new Request('api', { method: 'GET', body: 'x' })",
        "TypeError: Failed to construct 'Request': Request with GET/HEAD method cannot have body."
    )]
    [InlineData(
        "new Request('api', { method: 'TRACE' })",
        "TypeError: Failed to construct 'Request': 'TRACE' HTTP method is unsupported."
    )]
    [InlineData(
        "new Request('api', { method: 'a b' })",
        "TypeError: Failed to construct 'Request': 'a b' is not a valid HTTP method."
    )]
    [InlineData(
        "new Request('api', { mode: 'navigate' })",
        "TypeError: Failed to construct 'Request': Cannot construct a Request with a RequestInit whose mode member is set as 'navigate'."
    )]
    [InlineData(
        "new Request('api', { mode: 'x' })",
        "TypeError: Failed to construct 'Request': Failed to read the 'mode' property from 'RequestInit': The provided value 'x' is not a valid enum value of type RequestMode."
    )]
    [InlineData(
        "new Request('api', { mode: 'no-cors', method: 'PUT' })",
        "TypeError: Failed to construct 'Request': 'PUT' is unsupported in no-cors mode."
    )]
    [InlineData(
        "new Request('api', { cache: 'only-if-cached' })",
        "TypeError: Failed to construct 'Request': 'only-if-cached' can be set only with 'same-origin' mode"
    )]
    [InlineData(
        "new Request('api', { method: 'POST', body: new ReadableStream() })",
        "TypeError: Failed to construct 'Request': The `duplex` member must be specified for a request with a streaming body"
    )]
    [InlineData("new Request('http://')", "TypeError: Failed to construct 'Request': Failed to parse URL from http://")]
    [InlineData(
        "new Response('', { status: 199 })",
        "RangeError: Failed to construct 'Response': The status provided (199) is outside the range [200, 599]."
    )]
    [InlineData(
        "new Response('', { status: 204 })",
        "TypeError: Failed to construct 'Response': Response with null body status cannot have body"
    )]
    [InlineData("new Headers({ 'a b': 1 })", "TypeError: Failed to construct 'Headers': Invalid name")]
    [InlineData(
        "new Headers({ a: 'é\\u0100' })",
        "TypeError: Failed to construct 'Headers': String contains non ISO-8859-1 code point."
    )]
    [InlineData("new Headers({ a: 'b\\nc' })", "TypeError: Failed to construct 'Headers': Invalid value")]
    [InlineData("new Headers([['a']])", "TypeError: Failed to construct 'Headers': Invalid value")]
    public void What_is_no_request_is_refused(string source, string expected)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<script></script>");

        Assert.Equal(expected, page.Eval($"(() => {{ try {{ {source} }} catch (e) {{ return String(e); }} }})()"));
    }

    [Fact]
    public void A_form_goes_out_and_comes_back()
    {
        string log = LogOf(
            """
            const f = new FormData();
            f.append('a"b', 'x\ny');
            f.append('file', new File(['h\r\n--z'], 'n.txt', { type: 'text/plain' }));
            const back = await new Response(f).formData();
            const file = back.get('file');
            console.log(JSON.stringify([...back.keys()]), JSON.stringify(back.get('a"b')), file.name, file.type, JSON.stringify(await file.text()));
            const pairs = await new Response(new URLSearchParams([['a', '1 é'], ['a', '2']])).formData();
            console.log(pairs.getAll('a').join());
            await new Response('x', { headers: { 'Content-Type': 'multipart/form-data; boundary=q' } }).formData();
            """
        );

        Assert.Equal("[\"a\\\"b\",\"file\"] \"x\\r\\ny\" n.txt text/plain \"h\\r\\n--z\"|1 é,2|TypeError: Failed to fetch", log);
    }

    [Fact]
    public void Answers_of_others_show_what_CORS_lets_them()
    {
        FakeNetwork network = new FakeNetwork()
            .Give(Api, address => new NetworkResponse(address, 0, Stream.Null) { Type = NetworkResponseType.Opaque })
            .Give(
                "https://site.test/dir/moved",
                address => new NetworkResponse(address, 302, Stream.Null) { Type = NetworkResponseType.OpaqueRedirect }
            )
            .Give(
                "https://site.test/dir/cors",
                address => new NetworkResponse(address + "#x", 200, Stream.Null)
                {
                    Type = NetworkResponseType.Cors,
                    IsRedirected = true,
                }
            );

        Assert.Equal(
            "0 opaque  false null|0 opaqueredirect https://site.test/dir/moved false null|200 cors https://site.test/dir/cors true [object ReadableStream]",
            LogOf(
                "for (const a of ['api', 'moved', 'cors']) { const r = await fetch(a); console.log(r.status, r.type, r.url, r.redirected, String(r.body)); }",
                network
            )
        );
    }

    [Fact]
    public void A_failure_is_told_to_the_user_and_not_to_the_script()
    {
        FakeNetwork network = new FakeNetwork()
            .Fail("https://other.test/a?token=secret", NetworkFailure.RefusedCrossOrigin, "the server does not allow it.")
            .Fail("https://other.test/b", NetworkFailure.RefusedLocalNetwork, "it is in the local network.");
        using NetworkPage page = network.OpenHtml("<script></script>");
        Run(
            page,
            "for (const a of ['a?token=secret', 'b']) fetch('https://other.test/' + a).catch((e) => console.log(e.name, e.message));"
        );
        page.Settle();

        Assert.Equal(["TypeError Failed to fetch", "TypeError Failed to fetch"], page.Log);
        Assert.Equal(
            [
                (PageIssueKind.Network, "A script's request to https://other.test/a?… failed: the server does not allow it."),
                (PageIssueKind.LocalNetwork, "A script's request to https://other.test/b failed: it is in the local network."),
            ],
            page.Issues
        );
    }

    [Fact]
    public void An_abort_ends_the_request_with_the_signals_reason()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api);
        using NetworkPage page = network.OpenHtml("<script></script>");
        Run(
            page,
            """
            const c = new AbortController();
            c.signal.addEventListener('abort', () => console.log('event'));
            fetch('api', { signal: c.signal }).catch((e) => console.log(e.name, e instanceof DOMException));
            fetch('api', { signal: AbortSignal.abort('why') }).catch((e) => console.log(e));
            """
        );
        page.Settle();
        Assert.False(network.Tokens[1].IsCancellationRequested);
        Run(page, "c.abort()");
        page.Settle();

        Assert.Equal(["why", "event", "AbortError true"], page.Log);
        Assert.True(network.Tokens[1].IsCancellationRequested);
        Assert.Equal(2, network.Requests.Count);
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void An_abort_ends_a_body_that_is_being_read()
    {
        var body = new HeldStream("abc");
        FakeNetwork network = new FakeNetwork().Give(Api, address => new NetworkResponse(address, 200, body));
        using NetworkPage page = network.OpenHtml("<script></script>");
        Run(
            page,
            """
            const c = new AbortController();
            (async () => {
                const reader = (await fetch('api', { signal: c.signal })).body.getReader();
                console.log((await reader.read()).value.length);
                reader.read().catch((e) => console.log(e.name));
                reader.closed.catch((e) => console.log('closed', e.name));
            })();
            """
        );
        page.Settle();
        Assert.Equal(["3"], page.Log);
        Run(page, "c.abort()");
        page.Settle();

        Assert.Equal(["3", "closed AbortError", "AbortError"], page.Log);
    }

    [Fact]
    public void A_body_that_breaks_fails_its_reader()
    {
        var body = new HeldStream("abc");
        FakeNetwork network = new FakeNetwork().Give(Api, address => new NetworkResponse(address, 200, body));
        using NetworkPage page = network.OpenHtml("<script></script>");
        Run(page, "fetch('api').then((r) => r.text()).then(console.log, (e) => console.log(e.name, e.message));");
        page.Settle();
        Assert.Empty(page.Log);
        body.Break();
        page.Settle();

        Assert.Equal(["TypeError network error"], page.Log);
        Assert.Equal([(PageIssueKind.Network, $"A script's request to {Api} failed: the connection broke.")], page.Issues);
    }

    [Fact]
    public void A_stream_sends_what_it_gives()
    {
        var network = new FakeNetwork();
        LogOf(
            "await fetch('api', { method: 'POST', duplex: 'half', body: new ReadableStream({ start(c) { c.enqueue(new Uint8Array([65, 66])); c.enqueue(new Uint8Array([67])); c.close(); } }) })",
            network
        );

        Assert.Equal("ABC", Encoding.UTF8.GetString(network.Requests[1].Body!.Value.Span));
    }

    [Fact]
    public void A_beacon_and_a_request_that_is_kept_alive_outlive_the_page()
    {
        FakeNetwork network = new FakeNetwork().Hold(Api).Hold("https://site.test/log").Html("https://site.test/next", "");
        using NetworkPage page = network.OpenHtml("<script></script>");
        Assert.Equal("true", page.Eval("navigator.sendBeacon('/log', new Blob(['{}'], { type: 'application/json' }))"));
        Assert.Equal("true", page.Eval("navigator.sendBeacon('/log', 'text')"));
        Assert.Equal("false", page.Eval("navigator.sendBeacon('/log', 'x'.repeat(65535))"));
        Run(page, "fetch('api', { keepalive: true }); fetch('api');");
        page.Settle();
        page.Load(new WebNavigation { Address = "https://site.test/next" });

        Assert.Equal([false, false, false, true], network.Tokens.Skip(1).Take(4).Select(token => token.IsCancellationRequested));
        Assert.Equal(["Cors", "NoCors"], network.Requests.Skip(1).Take(2).Select(request => request.Mode.ToString()));
        Assert.Equal("POST", network.Requests[1].Method);
        Assert.Equal(NetworkCredentials.Include, network.Requests[1].Credentials);
    }

    [Fact]
    public void A_page_without_a_network_has_no_requests()
    {
        using Scripted.Page page = Scripted.Open("");

        Assert.Equal(
            "undefined,undefined,undefined,undefined,undefined,false",
            page.Eval(
                "[typeof fetch, typeof Request, typeof Response, typeof Headers, typeof navigator.sendBeacon, navigator.onLine].join()"
            )
        );
    }

    [Theory]
    [InlineData(
        "try { for (let i = 0; ; i++) { n = i; h.append('a' + i, ''); } } catch (e) { r = `${e.name}: ${e.message} at ${n}`; }"
    )]
    [InlineData(
        "n = 4096; try { new Headers(Array.from({ length: 4097 }, (_, i) => ['a' + i, ''])); } catch (e) { r = `${e.name}: ${e.message} at ${n}`; }"
    )]
    public void A_list_of_headers_has_a_largest_number(string script)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<script></script>");
        page.Run("let n, r; const h = new Headers(); " + script);
        Assert.Equal("RangeError: More than 4096 headers at 4096", page.Eval("r"));
    }

    // Each names, copies or walks some thousand headers, which takes its part of the task's time or memory.
    [Theory]
    [InlineData("const h = new Headers(); for (let i = 0; i < 4000; i++) h.append('a' + i, '')", ScriptErrorKind.Timeout)]
    [InlineData("for (const [k] of many.headers) k", null)]
    [InlineData("for (let i = 0; i < 100; i++) many.clone()", ScriptErrorKind.Limit)]
    [InlineData("for (let i = 0; i < 100; i++) asked.clone()", ScriptErrorKind.Limit)]
    public void Long_lists_of_headers_take_time_and_memory(string script, ScriptErrorKind? expected)
    {
        var limits = new WebLimits
        {
            Scripts = new ScriptLimits { MaxTaskAllocation = 8_000_000, TaskTimeout = TimeSpan.FromSeconds(1) },
            LoadingTaskTimeout = TimeSpan.FromSeconds(1),
        };
        using NetworkPage page = new FakeNetwork().Html("https://site.test/", "<script></script>").Page(limits: limits);
        page.Load(new WebNavigation { Address = "https://site.test/" });
        page.Run(
            "const list = Array.from({ length: 4000 }, (_, i) => ['a' + i, '']); const many = new Response('', { headers: list }); const asked = new Request('/', { headers: list });"
        );
        // Two steps of the clock for a thousand checks: a list of some thousand is walked in much fewer.
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(2);
        Assert.Equal(expected, page.View.Dom!.Engine.Evaluate(Scripted.Held(script)).Error?.Kind);
    }
}
