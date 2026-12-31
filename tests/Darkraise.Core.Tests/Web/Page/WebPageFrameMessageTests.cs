using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebPageFrameMessageTests
{
    private const string Echo =
        "<script>onmessage = e => { console.log('frame', JSON.stringify(e.data), e.origin, e.source === parent); e.source.postMessage({ back: e.data }, e.origin) }</script>";

    private readonly FakeNetwork _network = new();

    [Fact]
    public void Messages_go_both_ways_as_copies_with_their_origin()
    {
        using NetworkPage page = _network.OpenFrame(Echo);
        page.Run(
            "onmessage = e => console.log('page', JSON.stringify(e.data), e.origin, e.source === f.contentWindow, e.ports.length)"
        );

        page.Run("f.contentWindow.postMessage({ a: [1, 'x'] }, 'https://other.test/any')");
        page.Rest();

        Assert.Equal(
            ["""frame {"a":[1,"x"]} https://site.test true""", """page {"back":{"a":[1,"x"]}} https://other.test true 0"""],
            page.Log
        );
    }

    [Theory]
    [InlineData("'https://site.test'", false)]
    [InlineData("'https://other.test:444'", false)]
    [InlineData("'http://other.test'", false)]
    [InlineData("'/'", false)]
    [InlineData("undefined", false)]
    [InlineData("{ targetOrigin: 'https://other.test' }", true)]
    [InlineData("'*'", true)]
    public void A_message_is_given_only_to_the_origin_it_names(string target, bool isGiven)
    {
        using NetworkPage page = _network.OpenFrame("<script>onmessage = e => console.log(e.data)</script>");

        page.Run($"f.contentWindow.postMessage('m', {target})");
        page.Rest();

        Assert.Equal(isGiven ? ["m"] : [], page.Log);
        Assert.Equal(
            !isGiven,
            page.Issues.Any(issue => issue.Message.StartsWith("A message was not given", StringComparison.Ordinal))
        );
    }

    // A frame that is stopped for its memory at any point of a call leaves nothing that goes in another's name.
    [Fact]
    public void A_message_has_the_origin_of_the_page_that_sent_it_wherever_the_sender_was_stopped()
    {
        var limits = new WebLimits { Scripts = new Darkraise.Scripting.ScriptLimits { MaxTaskAllocation = 100_000 } };
        _network.Html(FrameSites.Other, "<!doctype html><script></script>");
        using NetworkPage page = _network.Page(limits: limits);
        _network.Html(FrameSites.Top, $"<!doctype html><script></script><iframe id=f src='{FrameSites.Other}'></iframe>");
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        page.Run("onmessage = e => console.log(e.data, e.origin)");
        int sent = 0;
        int bytes = 100_000;
        for (; sent < 20 && bytes > 0; bytes -= 16)
        {
            if (page.Frame().Dom!.Engine.Evaluate($"new Uint8Array({bytes}); parent.postMessage('frame', '*')").Error is null)
                sent++;
            page.Run("postMessage('page', '*')");
            page.Rest();
        }
        Assert.InRange(bytes, 1, 99_000);
        Assert.Equal(["frame https://other.test", "page https://site.test"], page.Log.Distinct().Order());
    }

    [Theory]
    [InlineData("https://other.test", "")]
    [InlineData("https://third.test", "")]
    [InlineData("https://other.test", "onmessage = () => {}")]
    public void A_sender_does_not_learn_whether_a_message_was_for_the_page_there(string target, string script)
    {
        using NetworkPage page = _network.OpenFrame($"<script>{script}</script>");
        page.Run(
            $"var c = new MessageChannel(); c.port1.onclose = () => console.log('closed'); f.contentWindow.postMessage(1, '{target}', [c.port2])"
        );
        page.Rest();
        Assert.Empty(page.Log);
    }

    // Nor by what it sends through the port that is left to it, also once the page there is gone.
    [Theory]
    [InlineData("https://other.test", "")]
    [InlineData("https://third.test", "")]
    [InlineData("https://other.test", "var port; onmessage = e => { port = e.ports[0] }")]
    [InlineData("https://other.test", "var port; onmessage = e => { port = e.ports[0]; port.start() }")]
    public void The_port_that_is_left_does_not_tell_either(string target, string script)
    {
        using NetworkPage page = _network.OpenFrame($"<script>{script}</script>");
        page.Run(
            "function chain(port, n) { const c = new MessageChannel(); c.port1.onclose = () => console.log('closed ' + n);"
                + " port.postMessage(n, [c.port2]); return c.port1 }"
                + $"var c = new MessageChannel(); f.contentWindow.postMessage(1, '{target}', [c.port2])"
        );
        page.Rest();
        page.Run("var d = chain(c.port1, 1); chain(d, 2)");
        page.Rest();
        page.Run("chain(d, 3); for (let i = 0; i < 1100; i++) c.port1.postMessage(i); chain(c.port1, 4)");
        page.Rest();
        page.Run("f.src = 'https://site.test/none'");
        page.Rest();
        page.Run("chain(c.port1, 5); chain(d, 6)");
        page.Rest();
        Assert.Empty(page.Log);
    }

    [Theory]
    [InlineData("https://other.test", "")]
    [InlineData("https://third.test", "")]
    [InlineData("https://other.test", "var port; onmessage = e => { port = e.ports[0]; port.start() }")]
    public void A_port_that_its_own_script_closes_is_closed_wherever_the_other_end_is(string target, string script)
    {
        using NetworkPage page = _network.OpenFrame($"<script>{script}</script>");
        page.Run($"var c = new MessageChannel(); f.contentWindow.postMessage(1, '{target}', [c.port2])");
        page.Rest();
        page.Run(
            "c.port1.onclose = () => console.log('own'); c.port1.close(); const d = new MessageChannel();"
                + " d.port1.onclose = () => console.log('closed'); c.port1.postMessage(1, [d.port2])"
        );
        page.Rest();
        Assert.Equal(["closed"], page.Log);
    }

    [Fact]
    public void Wrong_calls_throw()
    {
        using NetworkPage page = _network.OpenFrame("x");

        Assert.Equal("SyntaxError", page.View.Throws("f.contentWindow.postMessage(1, 'no origin')"));
        Assert.Equal("DataCloneError", page.View.Throws("f.contentWindow.postMessage(() => 1, '*')"));
        Assert.Equal("TypeError", page.View.Throws("f.contentWindow.postMessage()"));
    }

    [Fact]
    public void A_page_can_post_to_itself()
    {
        using NetworkPage page = _network.OpenTop("");

        page.Run("addEventListener('message', e => console.log(e.data, e.origin, e.source === window)); postMessage(7, '*')");
        page.Rest();

        Assert.Equal(["7 https://site.test true"], page.Log);
    }

    [Theory]
    [InlineData("window.document")]
    [InlineData("window.localStorage")]
    [InlineData("window.location.href")]
    [InlineData("window.eval")]
    [InlineData("window.x = 1; 'use strict'; Object.defineProperty(window, 'x', { value: 1 })")]
    public void Pages_do_not_reach_into_each_other(string use)
    {
        using NetworkPage page = _network.OpenFrame("x");

        Assert.Equal("SecurityError", page.View.Throws(use.Replace("window", "f.contentWindow", StringComparison.Ordinal)));
        Assert.Equal("SecurityError", page.Frame().Throws(use.Replace("window", "parent", StringComparison.Ordinal)));
        Assert.Equal("null", page.Eval("f.contentDocument"));
        Assert.Equal("null", page.Frame().Eval("frameElement"));
    }

    [Fact]
    public void Windows_know_each_other()
    {
        using NetworkPage page = _network.OpenFrame("<iframe name=deep></iframe>");

        Assert.Equal(
            "true true true 1 1 false",
            page.Eval(
                "[f.contentWindow === window[0], window.inner === window[0], window[0].parent === window, length, f.contentWindow.length, f.contentWindow.closed].join(' ')"
            )
        );
        WebPage frame = page.Frame();
        Assert.Equal(
            "inner false true true",
            frame.Eval("[name, parent === window, parent === top, deep.parent === window].join(' ')")
        );
        Assert.Equal("true true", page.Eval("[parent === window, top === window].join(' ')"));
        Assert.Equal("true false", frame.FramePages[0].Dom is null ? "true false" : "");
    }

    [Fact]
    public void A_promise_can_give_a_window()
    {
        using NetworkPage page = _network.OpenFrame("x");

        page.Run("setTimeout(() => Promise.resolve(f.contentWindow).then(w => console.log(w === f.contentWindow)))");
        page.Rest();

        Assert.Equal(["true"], page.Log);
    }

    [Fact]
    public void Too_many_messages_are_left_out()
    {
        using NetworkPage page = _network.OpenFrame("<script>n = 0; onmessage = () => n++</script>");

        page.Run("for (let i = 0; i < 1500; i++) f.contentWindow.postMessage(i, '*')");
        page.Rest();

        Assert.Equal("1000", page.Frame().Eval("n"));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("too many wait there", StringComparison.Ordinal));
    }

    [Fact]
    public void An_iframe_has_its_members()
    {
        using NetworkPage page = _network.OpenTop(
            "<iframe id=f src=frame.html sandbox='allow-forms' allow='fullscreen' loading=LAZY></iframe>"
        );

        Assert.Equal(
            "HTMLIFrameElement https://site.test/frame.html true false lazy fullscreen",
            page.Eval(
                "[f.constructor.name, f.src, f.sandbox.contains('allow-forms'), f.allowFullscreen, f.loading, f.allow].join(' ')"
            )
        );
        Assert.Equal("allow-forms allow-scripts", page.Eval("(f.sandbox.add('allow-scripts'), f.getAttribute('sandbox'))"));
    }
}
