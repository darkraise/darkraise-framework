using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// How a page is left: in whose name, with what the user did, and only for an address that was read and is of a known kind.
[Trait("Category", "Webview")]
public sealed class WebLeavingTests
{
    private const string Address = "https://site.test/dir/page.html";
    private const string Script = "<script>0</script>";

    private const string Ways =
        "<a id=l href=/next>x</a><br><a id=w href=/next target=_blank>x</a><br><form id=f action=/next><button id=b>Go</button></form>"
        + Script;

    private const string MakeRefresh =
        "document.head.insertAdjacentHTML('beforeend', '<meta http-equiv=refresh content=\"0;url=/next\">')";

    private static void Press(NetworkPage page) => page.View.DispatchKey(new WebKeyEvent("a"));

    [Theory]
    [InlineData("#l", null)]
    [InlineData("#w", null)]
    [InlineData("#b", null)]
    [InlineData(null, "l.click()")]
    [InlineData(null, "w.click()")]
    [InlineData(null, "f.submit()")]
    [InlineData(null, "f.requestSubmit()")]
    [InlineData(null, "location = '/next'")]
    [InlineData(null, "location.replace('/next')")]
    [InlineData(null, "location.pathname = '/next'")]
    [InlineData(null, "open('/next')")]
    [InlineData(null, "open('/next', '_self')")]
    [InlineData(null, MakeRefresh)]
    public void A_page_leads_on_in_its_own_name(string? clicked, string? script)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(Ways, Address + "?q#h");
        if (script is null)
            WebInteraction.Click(page.View, clicked!);
        else
        {
            Press(page);
            page.Run(script);
        }
        page.Advance(1);

        AssertInTheNameOf("https://site.test", page.Next);
        Assert.Equal(Address + "?q", page.Next.Referrer);
    }

    [Theory]
    [InlineData("<meta http-equiv=refresh content='0;url=/next'>", null)]
    [InlineData("<p>x", "0;url=/next")]
    public void A_refresh_leads_on_in_the_name_of_its_page(string markup, string? header)
    {
        FakeNetwork network = new FakeNetwork().Give(
            Address,
            "text/html",
            markup,
            headers: header is null ? [] : [("Refresh", header)]
        );
        using NetworkPage page = network.Page();
        _ = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();
        page.Advance(1);

        AssertInTheNameOf("https://site.test", page.Next);
        Assert.Equal(Address, page.Next.Referrer);
    }

    // Else a page could have the browser ask for an address the user once typed as if the user did.
    [Theory]
    [InlineData("history.back()")]
    [InlineData("history.go(-1)")]
    public void A_script_goes_through_the_history_in_the_name_of_its_page(string script)
    {
        FakeNetwork network = new FakeNetwork().Html(Address, "<title>First</title>").Html("https://b.test/", Script);
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Address, Referrer = "https://a.test/" });
        page.Load(new WebNavigation { Address = "https://b.test/" });

        page.Run(script);
        page.Settle();

        AssertInTheNameOf("https://b.test", page.Next);
        Assert.Equal((Address, "https://a.test/", false), (page.Next.Address, page.Next.Referrer, page.Next.IsUsers));
        Assert.True(page.Follow().IsLoaded);
        AssertInTheNameOf("https://b.test", network.Requests[^1].Initiator);
        // The user's own way there stays the user's.
        page.Go(0);
        Assert.Null(network.Requests[^1].Initiator);
    }

    [Theory]
    [InlineData("l.click()")]
    [InlineData("f.submit()")]
    [InlineData("location = 'https://b.test/'")]
    [InlineData("location.reload()")]
    [InlineData("open('https://b.test/')")]
    public void A_local_page_leads_on_in_its_own_name_and_tells_no_address(string script)
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<a id=l href='https://b.test/'>x</a><form id=f action='https://b.test/'></form>" + Script
        );
        using NetworkPage page = OpenLocal(path);
        Press(page);
        page.Run(script);

        NetworkInitiator initiator = page.Next.Initiator!;
        Assert.Equal((true, true, null), (initiator.Origin.IsOpaque, initiator.IsLocalNetwork, page.Next.Referrer));
    }

    [Theory]
    [InlineData("https://site.test/moved.html", true)]
    [InlineData("https://b.test/x.html", false)]
    [InlineData("http://site.test/x.html", false)]
    public void A_file_of_another_origin_does_not_get_the_links_name(string answered, bool isSaved)
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            _ => FakeNetwork.Answer(answered, "text/html", "<title>Other</title>"u8.ToArray())
        );
        using NetworkPage page = network.OpenHtml("<a id=l href=/file download=mine.txt>x</a>");
        WebInteraction.Click(page.View, "#l");
        WebLoadResult result = page.Follow();

        Assert.Equal((isSaved ? "mine.txt" : null, !isSaved), (result.DownloadName, result.IsLoaded));
        Assert.Equal(isSaved ? Address : answered, page.View.Address);
        result.Download?.Dispose();
    }

    [Fact]
    public void Another_origins_file_goes_by_its_own_name()
    {
        FakeNetwork network = new FakeNetwork().Give(
            "https://site.test/file",
            _ => FakeNetwork.Answer("https://b.test/theirs.zip", "application/zip", [1])
        );
        using NetworkPage page = network.OpenHtml("<a id=l href=/file download=mine.txt>x</a>");
        WebInteraction.Click(page.View, "#l");
        WebLoadResult result = page.Follow();
        result.Download!.Dispose();
        Assert.Equal("theirs.zip", result.DownloadName);
    }

    private static void AssertInTheNameOf(string origin, WebNavigation navigation) =>
        AssertInTheNameOf(origin, navigation.Initiator);

    private static void AssertInTheNameOf(string origin, NetworkInitiator? initiator) =>
        Assert.Equal((WebOrigin.Of(origin), false), (initiator?.Origin, initiator?.IsLocalNetwork));

    private static NetworkPage OpenLocal(string path)
    {
        NetworkPage page = new FakeNetwork().Page();
        _ = page.View.LoadAsync(path);
        page.Host.RunUntilIdle();
        page.View.Update();
        return page;
    }
}
