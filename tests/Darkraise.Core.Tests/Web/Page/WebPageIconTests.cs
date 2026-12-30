using System.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// The icon a browser's tab shows: which file it is, and that the page asks for it.
[Trait("Category", "Webview")]
public sealed class WebPageIconTests
{
    private const string Address = "https://site.test/a/page";

    [Theory]
    [InlineData("", "https://site.test/favicon.ico")]
    [InlineData("<link rel='shortcut ICON' href='one.ico'>", "https://site.test/a/one.ico")]
    [InlineData(
        "<link rel=icon href=16.png sizes=16x16><link rel=icon href=48.png sizes=48x48><link rel=icon href=192.png sizes=192x192>",
        "https://site.test/a/48.png"
    )]
    [InlineData("<link rel=icon href=a.svg><link rel=icon href=b type='image/svg+xml'>", "https://site.test/favicon.ico")]
    [InlineData("<link rel=stylesheet href='data:text/css,'><link rel=icon href=''>", "https://site.test/favicon.ico")]
    [InlineData("<link rel=icon href='https://cdn.test/i.png'>", "https://cdn.test/i.png")]
    public void The_page_asks_for_the_icon_it_names(string head, string expected)
    {
        FakeNetwork network = new FakeNetwork().Html(Address, head).Give(expected, "image/png", "icon");
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Address });

        Task<ReadOnlyMemory<byte>?> icon = page.View.ReadIconAsync();
        page.Host.RunUntilIdle();

        Assert.Equal("icon", Encoding.ASCII.GetString(icon.Result!.Value.Span));
        NetworkRequest asked = network.Requests[^1];
        Assert.Equal((expected, NetworkDestination.Image), (asked.Address, asked.Destination));
        Assert.Equal("https://site.test", asked.Initiator!.Origin.ToString());
    }

    [Fact]
    public void There_is_none_without_a_page_or_for_one_that_names_what_it_may_not_read()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Address, "<link rel=icon href='file:///etc/passwd'>")
            .Give("https://site.test/favicon.ico", "image/png", "icon");
        using NetworkPage page = network.Page();
        Assert.Null(page.View.ReadIconAsync().Result);
        page.Load(new WebNavigation { Address = Address });
        Assert.Null(page.View.ReadIconAsync().Result);
    }
}
