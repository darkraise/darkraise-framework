using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// MessageChannel and MessagePort, as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class MessageChannelTests
{
    private const string Script = """
        const log = []; const text = () => log.splice(0).join('; ');
        const c = new MessageChannel(), { port1: a, port2: b } = c;
        """;

    [Fact]
    public void A_port_hears_what_is_posted_to_the_other_one_in_tasks_of_their_own()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script
                + """
                log.push([c, a, a.onmessage, a instanceof EventTarget, c.port1 === a].join(' '));
                b.onmessage = e => { log.push([JSON.stringify(e.data), e.constructor.name, e.origin, e.source, e.ports.length, e.isTrusted, e.target === b].join(' ')); Promise.resolve().then(() => log.push('micro')); };
                a.postMessage({ x: [1] }); a.postMessage('two');
                log.push('after');
                """
        );
        page.Settle();
        Assert.Equal(
            """[object MessageChannel] [object MessagePort]  true true; after; {"x":[1]} MessageEvent   0 true true; micro; "two" MessageEvent   0 true true; micro""",
            page.Eval("text()")
        );
    }

    [Fact]
    public void Messages_wait_until_the_port_is_started()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script + "a.postMessage(1); a.postMessage(2); b.addEventListener('message', e => log.push(e.data));"
        );
        page.Settle();
        Assert.Equal("", page.Eval("text()"));

        page.Eval("b.start()");
        page.Settle();
        Assert.Equal("1; 2", page.Eval("text()"));
    }

    [Fact]
    public void A_closed_port_lets_what_was_posted_arrive_and_no_more()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Script
                + "b.onmessage = e => log.push(e.data); b.onclose = e => log.push(e.type); a.onclose = () => log.push('never');"
                + "a.postMessage(1); a.close(); a.postMessage(2); b.postMessage(3)"
        );
        page.Settle();
        Assert.Equal("1; close", string.Join("; ", page.Eval("text()").Split("; ").Order(StringComparer.Ordinal)));
    }

    [Theory]
    [InlineData("a.postMessage(b)", "DataCloneError")]
    [InlineData("a.postMessage(0, [a])", "DataCloneError")]
    [InlineData("a.postMessage(0, [b, b])", "DataCloneError")]
    [InlineData("a.postMessage(0, [{}])", "TypeError")]
    [InlineData("a.postMessage(0, 5)", "TypeError")]
    [InlineData("a.postMessage(0, { transfer: 5 })", "TypeError")]
    [InlineData("a.postMessage()", "TypeError")]
    [InlineData("new MessagePort()", "TypeError")]
    [InlineData("MessageChannel()", "TypeError")]
    [InlineData("a.postMessage(0, [new ArrayBuffer(4)])", "none")]
    [InlineData("a.postMessage(0, { transfer: [new MessageChannel().port1] })", "none")]
    public void Wrong_calls_throw(string call, string error)
    {
        using Scripted.Page page = Scripted.Open("", Script);
        Assert.Equal(error, page.Eval($"(() => {{ try {{ {call} }} catch (e) {{ return e.name }} return 'none' }})()"));
    }

    [Fact]
    public void A_port_goes_to_a_frame_and_back_with_what_waits_for_it()
    {
        var network = new FakeNetwork();
        using NetworkPage page = network.OpenFrame(
            "<script>onmessage = e => { const p = e.ports[0]; console.log(e.data.port === p, e.ports.length);"
                + "p.onmessage = m => { p.postMessage('got ' + m.data); if (m.data === 'back') parent.postMessage(0, '*', [p]) } }</script>"
        );
        page.Run(
            "c = new MessageChannel(); c.port1.onmessage = e => console.log(e.data); c.port1.postMessage('early');"
                + "f.contentWindow.postMessage({ port: c.port2 }, '*', [c.port2]); c.port2.postMessage('from none')"
        );
        page.Rest();
        Assert.Equal(["true 1", "got early"], page.Log);

        page.Run("onmessage = e => { e.ports[0].onmessage = m => console.log('home', m.data) }; c.port1.postMessage('back')");
        page.Rest();
        page.Run("c.port1.postMessage('again')");
        page.Rest();

        Assert.Equal(["true 1", "got early", "got back", "home again"], page.Log);
    }

    [Theory]
    [InlineData("f.remove()")]
    [InlineData("f.src = 'https://other.test/next'")]
    public void A_port_whose_page_is_gone_hears_no_more(string leave)
    {
        FakeNetwork network = new FakeNetwork().Html("https://other.test/next", "<script>console.log('next')</script>");
        using NetworkPage page = network.OpenFrame(
            "<script>onmessage = e => { port = e.ports[0]; port.onmessage = m => console.log('frame', m.data); port.postMessage('here') }</script>"
        );
        page.Run(
            "c = new MessageChannel(); c.port1.onmessage = e => console.log(e.data); f.contentWindow.postMessage(0, '*', [c.port2])"
        );
        page.Rest();
        Assert.Equal(["here"], page.Log);

        page.Run($"c.port1.postMessage('waits'); {leave}; c.port1.postMessage('late')");
        page.Rest();
        page.Run("for (let i = 0; i < 2000; i++) c.port1.postMessage(i); c.port1.close()");
        page.Rest();

        Assert.DoesNotContain("frame late", page.Log);
        Assert.DoesNotContain("frame 0", page.Log);
        Assert.DoesNotContain(page.Issues, issue => issue.Kind == PageIssueKind.Limit);
    }

    [Fact]
    public void Messages_that_wait_count_for_the_memory_of_the_page_and_a_frame_leaves_only_so_many()
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 32 * 1024 * 1024 } };
        using (
            Scripted.Page page = Scripted.Open(
                "",
                Script + "const s = 'x'.repeat(1e6); onclick = () => { for (;;) a.postMessage([s + 1]) }",
                limits: limits
            )
        )
        {
            Assert.Equal("RangeError", page.View.Dom!.Engine.Evaluate("onclick()").Error?.Name);
        }

        using NetworkPage top = new FakeNetwork().OpenFrame(
            "<script>onmessage = e => { for (let i = 0; i < 1500; i++) e.ports[0].postMessage(i) }</script>"
        );
        top.Run("c = new MessageChannel(); n = 0; f.contentWindow.postMessage(0, '*', [c.port2])");
        top.Rest();
        top.Run("c.port1.onmessage = () => n++");
        top.Rest();
        Assert.Equal("1000", top.Eval("n"));
        Assert.Contains(top.Issues, issue => issue.Message.Contains("too many wait there", StringComparison.Ordinal));
    }

    // Each round leaves 4 MiB with a port and that port with another one, which nobody reads.
    private const string Nested = """
        const outer = new MessageChannel();
        function round() { const c = new MessageChannel(); c.port1.postMessage(new Uint8Array(4 << 20)); outer.port1.postMessage(null, [c.port2]); }
        function later() { const c = new MessageChannel(); outer.port1.postMessage(null, [c.port2]); c.port1.postMessage(new Uint8Array(4 << 20)); }
        """;

    [Theory]
    [InlineData("round()")]
    [InlineData("later()")]
    public void What_waits_in_a_port_that_waits_counts_for_the_memory_of_the_page(string round)
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 16 * 1024 * 1024 } };
        using Scripted.Page page = Scripted.Open("", Nested, limits: limits);

        int rounds = 0;
        while (rounds < 20 && page.View.Dom!.Engine.Evaluate(round).Error is null)
            rounds++;

        Assert.InRange(rounds, 1, 5);
        Assert.NotNull(page.View.Dom!.Engine.StoppedBy);
    }

    [Fact]
    public void A_frame_takes_no_more_than_64_MiB_in_the_ports_of_messages()
    {
        using NetworkPage top = new FakeNetwork().OpenFrame("<script>n = 0; onmessage = e => n++</script>");
        top.Run(
            """
            onclick = () => { for (let i = 0; i < 20; i++) {
                const c = new MessageChannel();
                c.port1.postMessage(new Uint8Array(4 << 20));
                f.contentWindow.postMessage(0, '*', [c.port2]);
            } }; dispatchEvent(new Event('click'))
            """
        );
        top.Rest();
        Assert.Equal("15", top.Frame().Eval("n"));
        Assert.Contains(top.Issues, issue => issue.Message.Contains("too many wait there", StringComparison.Ordinal));
    }

    [Fact]
    public void A_port_never_lies_in_itself_nor_deeper_than_16_ports()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Eval(
            """
            (() => {
                const a = new MessageChannel(), b = new MessageChannel();
                b.port2.postMessage(0, [a.port1]);
                a.port2.postMessage(0, [b.port1]);
                a.port2.postMessage(1); b.port2.postMessage(1);
                last = new MessageChannel(); first = last.port2;
                for (let i = 0; i < 40; i++) { const c = new MessageChannel(); c.port1.postMessage(i, [first]); first = c.port2; }
                depth = 0;
                (function open(port) { port.onmessage = e => { depth++; e.ports[0] && open(e.ports[0]); }; })(first);
            })()
            """
        );
        page.Settle();
        Assert.InRange(int.Parse(page.Eval("depth"), System.Globalization.CultureInfo.InvariantCulture), 1, 17);
        Assert.Contains(page.ScriptIssues, issue => issue.Message.Contains("too many wait there", StringComparison.Ordinal));
    }
}
