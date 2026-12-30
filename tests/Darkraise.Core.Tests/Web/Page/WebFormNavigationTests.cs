using System.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Forms of pages of web servers: where they go, in whose name and with which referrer.
[Trait("Category", "Webview")]
public sealed class WebFormNavigationTests
{
    private const string Script = "<script>0</script>";

    [Theory]
    [InlineData("", "https://site.test/dir/page.html?q=1", "https://site.test/dir/page.html?x")]
    [InlineData("action=next.html", "https://site.test/dir/next.html?q=1", "https://site.test/dir/page.html?x")]
    [InlineData("action=https://b.test/ referrerpolicy=x rel=noreferrer", "https://b.test/?q=1", null)]
    public void A_form_goes_in_the_name_of_its_page(string attributes, string address, string? referrer)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<form id=f {attributes}><input name=q value=1></form>{Script}",
            "https://site.test/dir/page.html?x"
        );

        page.Eval("f.requestSubmit()");

        WebNavigation next = page.Next;
        Assert.Equal((address, "GET", referrer), (next.Address, next.Method, next.Referrer));
        Assert.Equal(WebOrigin.Of("https://site.test"), next.Initiator!.Origin);
    }

    [Theory]
    [InlineData("https://b.test/x/", "https://b.test/x/go")]
    [InlineData("sub/", "https://site.test/dir/sub/go")]
    public void An_action_starts_from_the_base_element(string href, string action)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<base href='{href}'><form id=f method=post action=go><input name=q value=1></form>{Script}"
        );
        page.Eval("f.submit()");
        Assert.Equal((action, "POST"), (page.Next.Address, page.Next.Method));
        Assert.Equal("q=1", Encoding.ASCII.GetString(page.Next.Body!.Value.Span));
    }

    // Until the page has loaded, what a script does adds no entry to the history.
    [Fact]
    public void A_form_sent_while_the_page_loads_takes_its_place()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<form id=f action=/a></form><script>f.submit()</script>");
        Assert.True(page.Next.ReplacesEntry);
    }

    [Theory]
    [InlineData("no-referrer", null, null)]
    [InlineData("origin", "https://site.test/", "https://site.test/")]
    [InlineData("same-origin", "https://site.test/dir/page.html", null)]
    [InlineData("origin-when-cross-origin", "https://site.test/dir/page.html", "https://site.test/")]
    [InlineData("unknown, strict-origin", "https://site.test/", "https://site.test/")]
    public void The_referrer_policy_of_the_server_holds_for_all_the_page_asks(string policy, string? own, string? other)
    {
        const string Html = "<img src=/a.png><img src=https://b.test/b.png><a id=l href=/next>x</a>" + Script;
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/dir/page.html",
            "text/html",
            Html,
            headers: [("Referrer-Policy", policy)]
        );
        using NetworkPage page = network.Open("https://site.test/dir/page.html");
        page.Eval("l.click()");
        Assert.Equal((own, other, own), (Of("https://site.test/a.png"), Of("https://b.test/b.png"), page.Next.Referrer));

        string? Of(string address) => network.Requests.Single(request => request.Address == address).Referrer;
    }

    [Fact]
    public void Markup_and_elements_have_a_referrer_policy_of_their_own()
    {
        var network = new FakeNetwork();
        using NetworkPage page = network.OpenHtml(
            "<meta name=referrer content=never><img src=/a.png><script src=/a.js referrerpolicy=origin></script>"
                + "<a id=l href=/next referrerpolicy=unsafe-url>x</a>"
        );
        page.Eval("l.click()");
        Assert.Equal(
            [null, "https://site.test/"],
            ((string[])["https://site.test/a.png", "https://site.test/a.js"]).Select(address =>
                network.Requests.Single(request => request.Address == address).Referrer
            )
        );
        Assert.Equal("https://site.test/dir/page.html", page.Next.Referrer);
    }
}
