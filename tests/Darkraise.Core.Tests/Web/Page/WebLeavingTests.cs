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
