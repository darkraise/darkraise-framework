using System.Text;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class XhrTests
{
    private const string Api = "https://site.test/dir/api";

    private const string Logging = """
        const x = new XMLHttpRequest();
        for (const type of ['readystatechange', 'loadstart', 'progress', 'load', 'error', 'abort', 'timeout', 'loadend']) {
            x.addEventListener(type, (e) => console.log(type === 'readystatechange' ? x.readyState : `${type} ${e.loaded}/${e.total}`));
            if (type !== 'readystatechange') x.upload['on' + type] = null;
        }
        """;

    private static FakeNetwork Network() =>
        new FakeNetwork().Give(Api, "application/json", "{\"a\":\"é\"}", headers: [("X-One", "1"), ("Set-Cookie", "a=b")]);

    private static NetworkPage Open(FakeNetwork network) => network.OpenHtml("<script></script>");

    private static void Run(NetworkPage page, string script)
    {
        page.Run(script);
        page.View.Dom!.Checkpoint();
        page.Settle();
        page.Settle();
    }

    private static string LogOf(string script, FakeNetwork? network = null)
    {
        using NetworkPage page = Open(network ?? Network());
        Run(page, script);
        return string.Join('|', page.Log);
    }

    private static FakeNetwork SignedIn(string api = Api)
    {
        FakeNetwork network = Network();
        return network.Give(
            api,
            address =>
                network.Requests[^1].Headers.FirstOrDefault(header => header.Name == "Authorization").Value
                == "Basic YW5uOnDDpA=="
                    ? FakeNetwork.Answer(address, "text/plain", "in"u8.ToArray())
                    : FakeNetwork.Answer(
                        address,
                        "text/plain",
                        "out"u8.ToArray(),
                        401,
                        headers: ("WWW-Authenticate", "Basic realm=\"x\"")
                    )
        );
    }

    [Theory]
    [InlineData("'api', true, 'ann', 'pä'", "200 in", 2)]
    [InlineData("'https://ann:p%C3%A4@site.test/dir/api'", "200 in", 2)]
    [InlineData("'api', true, 'ann', 'other'", "401 out", 2)]
    [InlineData("'api'", "401 out", 1)]
    [InlineData("'https://other.test/api', true, 'ann', 'pä'", "401 out", 1)]
    public void A_server_that_asks_gets_the_name_and_the_password(string open, string expected, int asked)
    {
        FakeNetwork network = open.Contains("other.test") ? SignedIn("https://other.test/api") : SignedIn();
        string log = LogOf(
            $"const x = new XMLHttpRequest(); x.open('POST', {open}); x.onload = () => console.log(x.status, x.responseText); x.send('body');",
            network
        );

        Assert.Equal(expected, log);
        Assert.Equal(asked, network.Requests.Count(request => request.Method == "POST" && request.Body!.Value.Length == 4));
    }

    [Fact]
    public void A_policy_that_came_meanwhile_holds_the_request_with_the_password()
    {
        FakeNetwork network = SignedIn();
        string log = LogOf(
            "const x = new XMLHttpRequest(); x.open('POST', 'api', true, 'ann', 'pä'); x.onload = () => console.log('load');"
                + "x.onerror = () => console.log('error', x.status); x.send('body');"
                + "const m = document.createElement('meta'); m.httpEquiv = 'Content-Security-Policy';"
                + "m.content = \"connect-src 'none'\"; document.head.append(m);",
            network
        );

        Assert.Equal("error 0", log);
        Assert.Single(network.Requests, static request => request.Method == "POST");
    }

    [Fact]
    public void The_events_come_in_the_order_of_the_standard() =>
        Assert.Equal(
            "1|loadstart 0/0|sent|2|3|progress 10/0|4|load 10/0|loadend 10/0",
            LogOf(Logging + "x.open('GET', 'api'); x.send(); console.log('sent');")
        );

    [Theory]
    [InlineData("x.responseText", "{\"a\":\"é\"}")]
    [InlineData("x.response === x.responseText", "true")]
    [InlineData("[x.status, x.statusText, x.responseURL, x.responseXML].join()", "200,,https://site.test/dir/api,")]
    [InlineData("x.getResponseHeader('x-ONE')", "1")]
    [InlineData("x.getResponseHeader('set-cookie')", "null")]
    [InlineData("x.getAllResponseHeaders()", "x-one: 1\r\n")]
    [InlineData("x.HEADERS_RECEIVED + XMLHttpRequest.DONE", "6")]
    [InlineData("x instanceof XMLHttpRequestEventTarget && x.upload instanceof XMLHttpRequestUpload", "true")]
    public void The_answer_is_read_as_in_Chrome(string source, string expected) =>
        Assert.Equal(
            expected,
            LogOf(
                $"const x = new XMLHttpRequest(); x.open('get', 'api'); x.onload = () => console.log(String({source})); x.send();"
            )
        );

    [Theory]
    [InlineData("json", "x.response.a", "é")]
    [InlineData("arraybuffer", "x.response.byteLength + String(x.response === x.response)", "10true")]
    [InlineData("blob", "x.response.size + x.response.type", "10application/json")]
    [InlineData("text", "x.response.length", "9")]
    [InlineData("document", "x.responseType + x.response", "documentnull")]
    public void The_answer_has_the_type_asked_for(string type, string source, string expected) =>
        Assert.Equal(
            expected,
            LogOf(
                $"const x = new XMLHttpRequest(); x.open('GET', 'api'); x.responseType = '{type}'; x.onload = () => console.log({source}); x.send();"
            )
        );

    [Theory]
    [InlineData("application/rss+xml", "", "x.responseXML.querySelector('pubDate').textContent", "now")]
    [InlineData("text/xml", "document", "x.response === x.responseXML && x.response.URL", "https://site.test/dir/api")]
    [InlineData("text/html", "document", "x.response.body.firstChild.nodeName", "RSS")]
    [InlineData("text/html", "", "x.responseXML", "null")]
    public void Markup_is_read_as_a_document(string type, string asked, string source, string expected) =>
        Assert.Equal(
            expected,
            LogOf(
                $"const x = new XMLHttpRequest(); x.open('GET', 'api'); x.responseType = '{asked}'; x.onload = () => console.log(String({source})); x.send();",
                new FakeNetwork().Give(Api, type, "<rss><pubDate>now</pubDate></rss>"u8.ToArray())
            )
        );

    [Theory]
    [InlineData(null, "windows-1251", "Пр")]
    [InlineData("text/plain; charset=latin1", "windows-1251", "Ïð")]
    [InlineData("text/plain; charset=x-user-defined", null, "\uF7CF\uF7F0")]
    [InlineData("nonsense", null, "\uFFFD\uFFFD")]
    public void Text_is_read_in_the_encoding_that_is_said(string? overridden, string? charset, string expected)
    {
        FakeNetwork network = new FakeNetwork().Give(Api, "text/plain", [0xCF, 0xF0], charset: charset);

        Assert.Equal(
            expected,
            LogOf(
                $"const x = new XMLHttpRequest(); x.open('GET', 'api'); {(overridden is null ? "" : $"x.overrideMimeType('{overridden}');")} x.onload = () => console.log(x.responseText); x.send();",
                network
            )
        );
    }

    [Fact]
    public void Text_is_there_as_it_comes()
    {
        var body = new HeldStream("ab");
        FakeNetwork network = new FakeNetwork().Give(Api, address => new NetworkResponse(address, 200, body) { Length = 6 });
        using NetworkPage page = Open(network);
        Run(
            page,
            "const x = new XMLHttpRequest(); x.open('GET', 'api'); x.onprogress = (e) => console.log(x.readyState, x.responseText, e.lengthComputable, e.loaded, e.total); x.onload = () => console.log(x.responseText); x.send();"
        );
        page.Settle();
        Assert.Equal(["3 ab true 2 6"], page.Log);
        page.Advance(60);
        body.Give([.. "c"u8, 0xC3]);
        page.Settle();
        page.Settle();
        Assert.Equal("3 abc true 4 6", page.Log[1]);
        body.Give([0xA9, (byte)'d']);
        body.End();
        page.Settle();
        page.Settle();

        Assert.Equal(
            ["3 abcéd true 6 6", "abcéd"],
            page.Log.Skip(2).Where(static line => !line.StartsWith("3 abc\uFFFD", StringComparison.Ordinal))
        );
    }

    [Fact]
    public void A_request_is_sent_as_the_script_says()
    {
        FakeNetwork network = new FakeNetwork().Give("https://other.test/x", null, "");
        LogOf(
            "const x = new XMLHttpRequest(); x.open('post', 'https://other.test/x'); x.withCredentials = true; x.setRequestHeader('X-A', '1'); x.setRequestHeader('x-a', '2'); x.setRequestHeader('Cookie', 'no'); x.setRequestHeader('Content-Type', 'text/x;charset=latin1'); x.upload.onload = () => {}; x.send('é');",
            network
        );

        NetworkRequest request = network.Requests[1];
        Assert.Equal("POST", request.Method);
        Assert.Equal("é", Encoding.UTF8.GetString(request.Body!.Value.Span));
        Assert.Equal(
            ["X-A: 1", "X-A: 2", "Content-Type: text/x;charset=UTF-8"],
            request.Headers.Select(header => $"{header.Name}: {header.Value}")
        );
        Assert.Equal(
            (NetworkMode.Cors, NetworkCredentials.Include, true),
            (request.Mode, request.Credentials, request.AsksFirst)
        );
    }

    [Theory]
    [InlineData("new URLSearchParams('a=b c')", "a=b+c", "application/x-www-form-urlencoded;charset=UTF-8")]
    [InlineData("new Blob(['x'], { type: 'a/b' })", "x", "a/b")]
    [InlineData("new Uint8Array([65, 66]).subarray(1)", "B", null)]
    [InlineData("document", "<html><head><script></script></head><body></body></html>", "text/html;charset=UTF-8")]
    [InlineData("{ toString: () => 'text' }", "text", "text/plain;charset=UTF-8")]
    public void A_body_is_sent_with_its_type(string body, string expected, string? type)
    {
        FakeNetwork network = Network();
        LogOf($"const x = new XMLHttpRequest(); x.open('PUT', 'api'); x.send({body});", network);

        NetworkRequest request = network.Requests[1];
        Assert.Equal(expected, Encoding.UTF8.GetString(request.Body!.Value.Span));
        Assert.Equal(type, request.Headers.FirstOrDefault(header => header.Name == "Content-Type").Value);
    }

    [Fact]
    public void An_upload_tells_how_far_it_is()
    {
        FakeNetwork network = Network().Hold(Api);
        using NetworkPage page = Open(network);
        Run(
            page,
            "const x = new XMLHttpRequest(); x.open('POST', 'api'); for (const type of ['loadstart', 'progress', 'load', 'loadend']) x.upload.addEventListener(type, (e) => console.log(type, e.loaded, e.total)); x.onloadstart = () => console.log('request'); x.onload = () => console.log('answer'); x.send('abcdef');"
        );
        network.Requests[1].BodySent!(2);
        page.Settle();
        network.Requests[1].BodySent!(3);
        page.Settle();
        page.Advance(60);
        network.Requests[1].BodySent!(4);
        page.Settle();
        network.LetGo(Api);
        page.Settle();
        page.Settle();

        Assert.Equal(
            ["request", "loadstart 0 6", "progress 2 6", "progress 4 6", "progress 6 6", "load 6 6", "loadend 6 6", "answer"],
            page.Log
        );
    }

    [Theory]
    [InlineData("x.abort(); console.log(x.readyState);", "4|abort 0/0|loadend 0/0|0")]
    [InlineData("x.open('GET', 'none');", "")]
    public void A_script_ends_its_request(string script, string expected)
    {
        FakeNetwork network = Network().Hold(Api);
        using NetworkPage page = Open(network);
        Run(page, Logging + "x.open('GET', 'api'); x.send();");
        page.Log.Clear();
        Run(page, script);

        Assert.Equal(expected, string.Join('|', page.Log));
        Assert.True(network.Tokens[1].IsCancellationRequested);
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void A_request_ends_with_its_time()
    {
        FakeNetwork network = Network().Hold(Api);
        using NetworkPage page = Open(network);
        Run(page, Logging + "x.open('GET', 'api'); x.timeout = 500; x.send();");
        page.Log.Clear();
        page.Advance(400);
        Assert.Empty(page.Log);
        page.Advance(150);

        Assert.Equal(["4", "timeout 0/0", "loadend 0/0"], page.Log);
        Assert.True(network.Tokens[1].IsCancellationRequested);
    }

    [Fact]
    public void A_failure_says_nothing_of_its_cause()
    {
        FakeNetwork network = new FakeNetwork().Fail(Api, NetworkFailure.RefusedCrossOrigin, "the server does not allow it.");
        using NetworkPage page = Open(network);
        Run(
            page,
            Logging
                + "x.open('GET', 'api'); x.onerror = () => console.log(x.status, x.responseText === '', x.getAllResponseHeaders() === ''); x.send();"
        );

        Assert.Equal(["1", "loadstart 0/0", "4", "error 0/0", "0 true true", "loadend 0/0"], page.Log);
        Assert.Equal(
            [(PageIssueKind.Network, $"A script's request to {Api} failed: the server does not allow it.")],
            page.Issues
        );
    }

    [Fact]
    public void A_listener_may_open_the_request_again() =>
        Assert.Equal(
            "first|second none",
            LogOf(
                "const x = new XMLHttpRequest(); let n = 0; x.onload = () => { if (n++) { console.log('second', x.responseURL.slice(-4)); return; } console.log('first'); x.open('GET', 'none'); x.send(); }; x.onloadend = () => { if (n < 2 && x.readyState === 4) console.log('loadend'); }; x.open('GET', 'api'); x.send();"
            )
        );

    [Theory]
    [InlineData(
        "x.send()",
        "InvalidStateError: Failed to execute 'send' on 'XMLHttpRequest': The object's state must be OPENED."
    )]
    [InlineData(
        "x.setRequestHeader('a', 'b')",
        "InvalidStateError: Failed to execute 'setRequestHeader' on 'XMLHttpRequest': The object's state must be OPENED."
    )]
    [InlineData(
        "x.open('GET', 'api'); x.setRequestHeader('a b', 'b')",
        "SyntaxError: Failed to execute 'setRequestHeader' on 'XMLHttpRequest': 'a b' is not a valid HTTP header field name."
    )]
    [InlineData(
        "x.open('a b', 'api')",
        "SyntaxError: Failed to execute 'open' on 'XMLHttpRequest': 'a b' is not a valid HTTP method."
    )]
    [InlineData(
        "x.open('TRACE', 'api')",
        "SecurityError: Failed to execute 'open' on 'XMLHttpRequest': 'TRACE' HTTP method is unsupported."
    )]
    [InlineData("x.open('GET', 'http://')", "SyntaxError: Failed to execute 'open' on 'XMLHttpRequest': Invalid URL")]
    [InlineData(
        "x.open('GET', 'api', false); x.send()",
        "NetworkError: Failed to execute 'send' on 'XMLHttpRequest': Failed to load 'https://site.test/dir/api'."
    )]
    [InlineData(
        "x.responseType = 'json'; x.responseText",
        "InvalidStateError: Failed to read the 'responseText' property from 'XMLHttpRequest': The value is only accessible if the object's 'responseType' is '' or 'text' (was 'json')."
    )]
    [InlineData(
        "x.responseType = 'json'; x.open('GET', 'api', false)",
        "InvalidAccessError: Failed to execute 'open' on 'XMLHttpRequest': Synchronous requests from a document must not set a response type."
    )]
    public void What_is_out_of_turn_is_refused(string script, string expected)
    {
        using NetworkPage page = Open(new FakeNetwork());

        Assert.Equal(
            expected,
            page.Eval($"(() => {{ const x = new XMLHttpRequest(); try {{ {script} }} catch (e) {{ return String(e); }} }})()")
        );
    }

    [Fact]
    public void A_pages_own_addresses_are_read_too() =>
        Assert.Equal(
            "200 a b text/x|error",
            LogOf(
                "const x = new XMLHttpRequest(); x.open('GET', 'data:text/x,a%20b'); x.onload = () => { console.log(x.status, x.responseText, x.getResponseHeader('content-type')); const y = new XMLHttpRequest(); y.open('GET', 'file:///etc/passwd'); y.onerror = () => console.log('error'); y.send(); }; x.send();"
            )
        );

    [Fact]
    public void An_answer_that_is_no_well_formed_XML_has_no_document() =>
        Assert.Equal(
            "null",
            LogOf(
                "const x = new XMLHttpRequest(); x.onload = () => console.log(String(x.responseXML)); x.open('GET', 'api'); x.overrideMimeType('text/xml'); x.send()"
            )
        );

    // The text of a body is made first of all: what it does to the request counts as if done before.
    [Theory]
    [InlineData("x.send({ toString() { x.open('POST', 'api?2'); return 'b'; } });", "https://site.test/dir/api?2 b")]
    [InlineData(
        "try { x.send({ toString() { x.send('a'); return 'b'; } }); } catch (e) { console.log(e.name); }",
        "InvalidStateError|https://site.test/dir/api a"
    )]
    [InlineData(
        "x.open('GET', 'api'); x.send({ toString() { console.log('text'); return 'b'; } });",
        "text|https://site.test/dir/api "
    )]
    public void A_body_that_changes_its_own_request_leaves_one_request(string script, string expected)
    {
        FakeNetwork network = Network();
        string log = LogOf($"const x = new XMLHttpRequest(); x.open('POST', 'api'); {script}", network);
        IEnumerable<string> sent = network
            .Requests.Skip(1)
            .Select(request => $"{request.Address} {Encoding.UTF8.GetString((request.Body ?? default).Span)}");
        Assert.Equal(expected, string.Join('|', new[] { log }.Where(text => text.Length > 0).Concat(sent)));
    }

    [Fact]
    public void Scripts_hear_of_changes_in_the_xml_of_an_answer() =>
        Assert.Equal(
            "1 2|seen 1",
            LogOf(
                "const x = new XMLHttpRequest(); x.open('GET', 'api'); x.onload = () => { const d = x.responseXML, l = d.getElementsByTagName('a'), n = l.length;"
                    + " new MutationObserver(r => console.log('seen', r.length)).observe(d, { childList: true, subtree: true });"
                    + " d.documentElement.append(d.createElement('a')); console.log(n, l.length); }; x.send();",
                new FakeNetwork().Give(Api, "text/xml", "<r><a/></r>")
            )
        );
}
