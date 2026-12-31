using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// WebSocket, EventSource and Worker, none of which gets a connection: what their constructors refuse as Chrome 150 does, and
// the events of one that fails as the standards have them.
[Trait("Category", "Webview")]
public sealed class ConnectionTests
{
    [Theory]
    [InlineData(
        "new WebSocket('nope:')",
        "! SyntaxError: Failed to construct 'WebSocket': The URL's scheme must be either 'http', 'https', 'ws', or 'wss'. 'nope' is not allowed."
    )]
    [InlineData(
        "new WebSocket('ftp://a.test/')",
        "! SyntaxError: Failed to construct 'WebSocket': The URL's scheme must be either 'http', 'https', 'ws', or 'wss'. 'ftp' is not allowed."
    )]
    [InlineData(
        "new WebSocket('wss://a.test/#x')",
        "! SyntaxError: Failed to construct 'WebSocket': The URL contains a fragment identifier ('x'). Fragment identifiers are not allowed in WebSocket URLs."
    )]
    [InlineData("new WebSocket()", "! TypeError: Failed to construct 'WebSocket': 1 argument required, but only 0 present.")]
    [InlineData(
        "new WebSocket('wss://a.test','a b')",
        "! SyntaxError: Failed to construct 'WebSocket': The subprotocol 'a b' is invalid."
    )]
    [InlineData(
        "new WebSocket('wss://a.test',['a','a'])",
        "! SyntaxError: Failed to construct 'WebSocket': The subprotocol 'a' is duplicated."
    )]
    [InlineData(
        "var w=new WebSocket('wss://a.test:9/x?y');[w.url,w.readyState,w.bufferedAmount,w.extensions,w.protocol,w.binaryType,w.CLOSED,WebSocket.OPEN,w.onopen].join()",
        "wss://a.test:9/x?y,0,0,,,blob,3,1,"
    )]
    [InlineData("var w=new WebSocket('https://a.test');w.url", "wss://a.test/")]
    [InlineData(
        "new WebSocket('wss://a.test').send('x')",
        "! InvalidStateError: Failed to execute 'send' on 'WebSocket': Still in CONNECTING state."
    )]
    [InlineData(
        "var w=new WebSocket('wss://a.test');w.close(4,'x')",
        "! InvalidAccessError: Failed to execute 'close' on 'WebSocket': The close code must be either 1000, or between 3000 and 4999. 4 is neither."
    )]
    [InlineData(
        "var w=new WebSocket('wss://a.test');w.close(66536)",
        "! InvalidAccessError: Failed to execute 'close' on 'WebSocket': The close code must be either 1000, or between 3000 and 4999. 65535 is neither."
    )]
    [InlineData("var w=new WebSocket('wss://a.test');w.close(3000,'x');w.readyState", "2")]
    [InlineData("var w=new WebSocket('wss://a.test');w.binaryType='arraybuffer';w.binaryType='x';w.binaryType", "arraybuffer")]
    [InlineData(
        "new EventSource('http://[')",
        "! SyntaxError: Failed to construct 'EventSource': Cannot open an EventSource to 'http://['. The URL is invalid."
    )]
    [InlineData("new EventSource()", "! TypeError: Failed to construct 'EventSource': 1 argument required, but only 0 present.")]
    [InlineData(
        "var w=new EventSource('https://a.test/x');[w.url,w.readyState,w.withCredentials,w.CLOSED,EventSource.CONNECTING,w.onmessage,(w.close(),w.readyState)].join()",
        "https://a.test/x,0,false,2,0,,2"
    )]
    [InlineData(
        "new WebSocket('ws://a.test')",
        "! SecurityError: Failed to construct 'WebSocket': An insecure WebSocket connection may not be initiated from a page loaded over HTTPS."
    )]
    [InlineData("new WebSocket('/x').url", "wss://site.test/x")]
    [InlineData("new Worker('http://[')", "! SyntaxError: Failed to construct 'Worker': 'http://[' is not a valid URL.")]
    [InlineData(
        "new Worker('https://a.test/x.js')",
        "! SecurityError: Failed to construct 'Worker': Script at 'https://a.test/x.js' cannot be accessed from origin 'https://site.test'."
    )]
    [InlineData("new Worker()", "! TypeError: Failed to construct 'Worker': 1 argument required, but only 0 present.")]
    [InlineData(
        "new Worker('w.js').postMessage(() => 1)",
        "! DataCloneError: Failed to execute 'postMessage' on 'Worker': () => 1 could not be cloned."
    )]
    [InlineData("typeof navigator.serviceWorker", "undefined")]
    public void A_script_gets_what_Chrome_gives(string source, string expected)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<script></script>");
        string script =
            $"(() => {{ try {{ {(source.Contains(';') ? source.Insert(source.LastIndexOf(';') + 1, "return ") : "return " + source)} }} catch (e) {{ return `! ${{e.name}}: ${{e.message}}`; }} }})()";
        Assert.Equal(expected, page.Eval(script));
    }

    [Theory]
    [InlineData(
        """
            const w = new WebSocket('wss://a.test/s?key=1');
            w.onerror = (e) => L(e.type, e.constructor.name, w.readyState);
            w.onclose = (e) => {
                L(e.type, e.constructor.name, e.code, e.reason, e.wasClean, w.readyState, e.bubbles);
                w.send('abc'); w.close(); L(w.bufferedAmount, w.readyState);
            };
            L(w.readyState);
            """,
        "0|error Event 3|close CloseEvent 1006  false 3 false|3 3"
    )]
    [InlineData(
        "const w = new WebSocket('wss://a.test'); w.onerror = (e) => L(e.type, w.readyState); w.onclose = (e) => L(e.type, e.code); w.close(); L(w.readyState);",
        "2|error 3|close 1006"
    )]
    [InlineData(
        "const w = new EventSource('/x'); w.onerror = (e) => L(e.type, e.constructor.name, w.readyState);",
        "error Event 2"
    )]
    [InlineData("const w = new EventSource('/x'); w.onerror = (e) => L(e.type); w.close();", "")]
    [InlineData(
        "const w = new Worker('w.js'); w.onerror = (e) => L(e.type, e.constructor.name, e.cancelable); w.postMessage(1);",
        "error Event false"
    )]
    [InlineData("const w = new Worker('w.js'); w.onerror = (e) => L(e.type); w.terminate();", "")]
    [InlineData("new Worker(URL.createObjectURL(new Blob(['1']))).onerror = (e) => L(e.type);", "error")]
    public void One_that_fails_tells_its_script_and_the_report(string source, string expected)
    {
        FakeNetwork network = new();
        using NetworkPage page = network.OpenHtml("<script></script>");
        int asked = network.Requests.Count;
        page.Run($"{{ const L = (...a) => console.log(a.join(' ')); {source} }}");
        page.Settle();
        Assert.Equal(expected, string.Join('|', page.Log));
        Assert.Equal(asked, network.Requests.Count);
        Assert.Contains(page.View.Report.Items, item => item.Kind == PageIssueKind.Network && item.Message.Contains("failed: "));
    }
}
