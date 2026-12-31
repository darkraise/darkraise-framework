using Darkraise.Tests.Web.Images;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Requests, storage and modules of a page that still loads.
[Trait("Category", "Webview")]
public sealed class WebPageJoinedTests
{
    private const string Site = "https://site.test/";

    private const string Tell =
        "<script>const tell = (what) => console.log(what + ' ' + document.readyState);"
        + "document.addEventListener('DOMContentLoaded', () => tell('content')); addEventListener('load', () => tell('load'));</script>";

    private static FakeNetwork Network(string html, params string[] held)
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "page", Tell + html);
        network.Give(Site + "data", "text/plain", "D"u8.ToArray());
        network.Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 4));
        foreach (string file in held)
            network.Hold(Site + file);
        return network;
    }

    private static void Begin(NetworkPage page)
    {
        page.View.LoadAsync(new WebNavigation { Address = Site + "page" });
        page.Settle();
    }

    private static void Arrive(FakeNetwork network, NetworkPage page, string file)
    {
        network.LetGo(Site + file);
        page.Settle();
    }

    [Theory]
    [InlineData("fetch('data').then((r) => r.text()).then(tell)")]
    [InlineData("const x = new XMLHttpRequest(); x.open('GET', 'data'); x.onload = () => tell(x.responseText); x.send()")]
    public void An_answer_reaches_a_page_whose_scripts_wait(string ask)
    {
        FakeNetwork network = Network(
            $"<script>{ask}</script><script src=slow.js></script><script>tell('last')</script>",
            "slow.js",
            "data"
        );
        network.Give(Site + "slow.js", "text/javascript", "tell('slow')");
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Empty(page.Log);

        Arrive(network, page, "data");
        Assert.Equal(["D loading"], page.Log);

        Arrive(network, page, "slow.js");
        Assert.Equal(["D loading", "slow loading", "last loading", "content interactive", "load complete"], page.Log);
    }

    [Fact]
    public void The_load_event_waits_for_pictures_and_not_for_requests()
    {
        FakeNetwork network = Network(
            "<script>fetch('data').then((r) => r.text()).then(tell)</script><img src=i.png>",
            "i.png",
            "data"
        );
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.False(page.View.IsComplete);

        Arrive(network, page, "i.png");
        Assert.True(page.View.IsComplete);
        Assert.Equal(["content interactive", "load complete"], page.Log);

        Arrive(network, page, "data");
        Assert.Equal(["content interactive", "load complete", "D complete"], page.Log);
    }

    [Fact]
    public void A_module_that_awaits_an_answer_holds_up_nothing()
    {
        FakeNetwork network = Network(
            "<script type=module>const r = await fetch('data'); tell(await r.text());</script><script type=module>tell('next')</script>",
            "data"
        );
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Equal(["next interactive", "content interactive", "load complete"], page.Log);

        Arrive(network, page, "data");
        Assert.Equal("D complete", page.Log[^1]);
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void Early_scripts_share_what_is_stored_with_later_ones_and_other_pages()
    {
        FakeNetwork network = Network(
            "<script>localStorage.n = 1; addEventListener('storage', (e) => tell(e.key + e.newValue))</script>"
                + "<script async src=a.js></script><script src=slow.js></script><script>tell('last ' + localStorage.n)</script>",
            "slow.js",
            "a.js"
        );
        network.Give(Site + "a.js", "text/javascript", "localStorage.n += 1; tell('async')");
        network.Give(Site + "slow.js", "text/javascript", "");
        network.Html(Site + "other", "<p>o<script></script>");
        var storage = new WebStorage();
        using NetworkPage page = network.Page(storage: storage);
        using NetworkPage other = network.Open(Site + "other", storage);
        Begin(page);
        Arrive(network, page, "a.js");
        Assert.Equal(["async loading"], page.Log);
        Assert.Equal("11", other.Eval("localStorage.n"));

        other.Run("localStorage.n = 'x'");
        page.Settle();
        Assert.Equal(["async loading", "nx loading"], page.Log);

        Arrive(network, page, "slow.js");
        Assert.Equal("last x loading", page.Log[2]);
    }

    [Fact]
    public void What_a_script_writes_stands_behind_it_and_its_scripts_run_before_the_next()
    {
        FakeNetwork network = Network(
            "<div id=d><script>document.write('<b>1</b><script src=slow.js><\\/script>'); document.writeln('<i>', 2, '</i>')</script></div>"
                + "<script>tell([...document.getElementById('d').children].map((e) => e.localName).join())</script>",
            "slow.js"
        );
        network.Give(Site + "slow.js", "text/javascript", "tell('slow'); document.write(\"<script>tell('inner')<\\/script>\")");
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Empty(page.Log);

        Arrive(network, page, "slow.js");
        Assert.Equal(
            ["slow loading", "inner loading", "script,b,script,script,i loading", "content interactive", "load complete"],
            page.Log
        );
    }

    [Theory]
    [InlineData("<script>document.write('<link rel=icon><p id=p>x')</script>", "BODY")]
    [InlineData("<script defer src=late.js></script>", "null")]
    [InlineData("<script>setTimeout(() => document.write('<p id=p>x'))</script>", "null")]
    public void Content_written_in_the_head_goes_to_the_body_and_later_writing_is_left_out(string head, string expected)
    {
        FakeNetwork network = Network($"{head}<body><p>1");
        network.Give(Site + "late.js", "text/javascript", "document.write('<p id=p>x')");
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Equal(expected, page.Eval("(p => p && p.parentNode.nodeName)(document.getElementById('p'))"));
        Assert.Equal(expected == "null" ? 1 : 0, page.Issues.Count(issue => issue.Kind == PageIssueKind.Script));
    }

    [Fact]
    public void A_stop_ends_requests_of_a_page_that_still_loads_and_its_scripts_go_on()
    {
        FakeNetwork network = Network(
            "<script>fetch('data').catch((e) => tell(e.name)); setTimeout(() => tell('timer'), 50)</script><img src=i.png>",
            "i.png",
            "data"
        );
        using NetworkPage page = network.Page();
        Begin(page);
        page.View.StopLoading();
        page.Settle();
        page.Advance(60);

        Assert.True(network.Tokens[network.Asked.ToList().IndexOf(Site + "data")].IsCancellationRequested);
        Assert.Contains("timer complete", page.Log);
    }
}
