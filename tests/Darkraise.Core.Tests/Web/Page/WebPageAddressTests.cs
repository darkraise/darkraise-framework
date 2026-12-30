using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Who a page of a web server is: its address, origin, base, referrer and cookies, and what its addresses start from.
[Trait("Category", "Webview")]
public sealed class WebPageAddressTests
{
    private const string Script = "<script>0</script>";

    [Theory]
    [InlineData("document.URL", "https://site.test:8443/a/b.html?q=1#frag")]
    [InlineData("document.baseURI", "https://site.test:8443/a/b.html?q=1#frag")]
    [InlineData("location.href", "https://site.test:8443/a/b.html?q=1#frag")]
    [InlineData("location.protocol", "https:")]
    [InlineData("location.host", "site.test:8443")]
    [InlineData("location.hostname", "site.test")]
    [InlineData("location.port", "8443")]
    [InlineData("location.origin", "https://site.test:8443")]
    [InlineData("location.pathname", "/a/b.html")]
    [InlineData("location.search", "?q=1")]
    [InlineData("location.hash", "#frag")]
    [InlineData("document.domain", "site.test")]
    [InlineData("document.referrer", "")]
    [InlineData("URL.createObjectURL(new Blob([])).slice(0, 31)", "blob:https://site.test:8443/000")]
    public void A_page_of_a_server_knows_its_address(string member, string value)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(Script, "https://site.test:8443/a/b.html?q=1#frag");

        Assert.Equal(value, page.Eval(member));
        Assert.Equal("https://site.test:8443/a/b.html?q=1#frag", page.View.Address);
        Assert.Equal(WebOrigin.Of("https://site.test:8443"), page.View.Origin);
    }

    [Theory]
    [InlineData("location.protocol = 'http'", "http://site.test/dir/page.html?q")]
    [InlineData("location.host = 'other.test:81'", "https://other.test:81/dir/page.html?q")]
    [InlineData("location.hostname = 'other.test'", "https://other.test/dir/page.html?q")]
    [InlineData("location.port = 81", "https://site.test:81/dir/page.html?q")]
    [InlineData("location.pathname = 'x y'", "https://site.test/x%20y?q")]
    [InlineData("location.search = 'a=b#c'", "https://site.test/dir/page.html?a=b%23c")]
    [InlineData("location = '//other.test/x'", "https://other.test/x")]
    [InlineData("location.assign('../x')", "https://site.test/x")]
    public void Setting_a_part_of_the_location_asks_for_the_other_address(string script, string address)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(Script, "https://site.test/dir/page.html?q");
        page.Settle();

        page.Run(script);

        Assert.Equal((address, address), (page.Next.Address, page.Asked[0].Location));
        Assert.Equal(("https://site.test/dir/page.html?q", false), (page.Next.Referrer, page.Next.ReplacesEntry));
        Assert.Equal(WebOrigin.Of("https://site.test"), page.Next.Initiator!.Origin);
    }

    [Fact]
    public void A_base_element_moves_what_addresses_start_from_as_scripts_change_it()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            "<head><base target=x><base href='/other/'></head><a id=a href='x?y'></a><img id=i src='z.png'>" + Script
        );

        Assert.Equal("https://site.test/other/", page.Eval("document.baseURI"));
        Assert.Equal("https://site.test/other/x?y", page.Eval("a.href"));
        Assert.Equal("https://site.test/other/z.png", page.Eval("i.src"));
        page.Run("document.querySelector('base[href]').href = 'https://cdn.test/b/c'");
        Assert.Equal("https://cdn.test/b/x?y", page.Eval("a.href"));
        Assert.Equal("https://cdn.test/b/c", page.Eval("document.querySelector('base[href]').href"));
        page.Run("document.querySelector('base[href]').href = 'data:text/plain,x'");
        Assert.Equal("https://site.test/dir/x?y", page.Eval("a.href"));
        page.Run("document.querySelector('base[href]').remove()");
        Assert.Equal("https://site.test/dir/page.html", page.Eval("document.baseURI"));
        page.Run("document.head.innerHTML = '<base href=\"sub/\">'");
        Assert.Equal("https://site.test/dir/sub/x?y", page.Eval("a.href"));
    }

    [Fact]
    public void Pushed_state_takes_any_address_of_the_origin_and_moves_the_page_there()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<a id=a href=x></a>" + Script);

        page.Run("history.pushState(1, '', '/new/path?q#f')");

        Assert.Equal("https://site.test/new/path?q#f", page.View.Address);
        Assert.Equal("https://site.test/new/x", page.Eval("a.href"));
        Assert.Contains(
            "SecurityError",
            page.Eval("(() => { try { history.pushState(1, '', 'https://other.test/') } catch (e) { return e } })()")
        );
        page.Run("history.back()");
        page.Settle();
        Assert.Equal("https://site.test/dir/page.html", page.Eval("location.href"));
    }

    [Fact]
    public void Cookies_go_to_the_network_with_the_pages_address()
    {
        var network = new FakeNetwork { Cookies = "a=1; b=2" };
        using NetworkPage page = network.OpenHtml(Script);

        Assert.Equal("a=1; b=2", page.Eval("document.cookie"));
        page.Run("document.cookie = 'c=3; path=/'");
        Assert.Equal([("https://site.test/dir/page.html", "c=3; path=/")], network.CookiesSet);
    }

    [Theory]
    [InlineData("https://user:pw@site.test/from?x#y", "https://site.test/from?x")]
    [InlineData("https://other.test/from?x", "https://other.test/")]
    [InlineData("http://site.test/from", "http://site.test/")]
    [InlineData("file:///home/me/secret.html", "")]
    public void A_page_learns_as_much_of_who_led_there_as_its_server(string referrer, string told)
    {
        using NetworkPage page = new FakeNetwork().Html("https://site.test/", Script).Page();

        page.Load(new WebNavigation { Address = "https://site.test/", Referrer = referrer });

        Assert.Equal(told, page.Eval("document.referrer"));
    }

    [Fact]
    public void An_http_page_learns_nothing_of_the_https_page_that_led_there()
    {
        using NetworkPage page = new FakeNetwork().Html("http://site.test/", Script).Page();

        page.Load(new WebNavigation { Address = "http://site.test/", Referrer = "https://site.test/from" });

        Assert.Equal("", page.Eval("document.referrer"));
    }

    [Fact]
    public void The_storage_of_an_origin_is_that_of_all_its_pages()
    {
        FakeNetwork network = new FakeNetwork().Html("https://other.test/", Script).Html("https://site.test/b", Script);
        using NetworkPage page = network.OpenHtml(Script);
        page.Run("localStorage.x = 1");

        page.Load(new WebNavigation { Address = "https://other.test/" });
        Assert.Equal("undefined", page.Eval("localStorage.x"));
        page.Load(new WebNavigation { Address = "https://site.test/b" });
        Assert.Equal("1", page.Eval("localStorage.x"));
    }

    [Fact]
    public void A_local_page_with_a_base_on_the_web_takes_its_files_from_there()
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<!doctype html><base href='https://cdn.test/a/'><link rel=stylesheet href='s.css'><p id=p>x" + Script
        );
        FakeNetwork network = new FakeNetwork().Give("https://cdn.test/a/s.css", "text/css", "p { color: red }");
        using NetworkPage page = network.Page();

        Assert.True(page.Load(new WebNavigation { Address = path + "#p" }).IsLoaded);

        Assert.Equal("rgb(255, 0, 0)", WebInteraction.Computed(page.View, "p", "color"));
        Assert.Equal(("#p", ""), (page.Eval("location.hash"), page.Eval("document.referrer")));
        NetworkRequest asked = Assert.Single(network.Requests);
        Assert.True(asked.Initiator is { IsLocalNetwork: true, Origin.IsOpaque: true });
        Assert.Null(asked.Referrer);
    }

    [Fact]
    public void A_local_base_moves_the_folder_of_relative_files()
    {
        using var folder = new TempFolder();
        folder.Write("sub/s.css", "p { color: red }");
        string path = folder.Write(
            "page.html",
            "<!doctype html><base href='sub/'><link rel=stylesheet href='s.css'><p id=p>x" + Script
        );
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, path);
        using (page)
        {
            page.Update();
            Assert.Equal("rgb(255, 0, 0)", WebInteraction.Computed(page, "p", "color"));
        }
    }

    [Fact]
    public void Without_a_network_a_base_on_the_web_leaves_the_pages_files_here()
    {
        using var folder = new TempFolder();
        folder.Write("a.css", "p { color: red }");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        using WebPage page = WebPage.Create(WebPages.Options(loader), host);

        Task<WebLoadResult> load = page.LoadHtml(
            "<!doctype html><base href='https://site.test/x/'><link rel=stylesheet href=a.css><p>x",
            folder.Path
        );
        host.RunUntilIdle();
        page.Update();

        Assert.True(load.Result.IsLoaded);
        Assert.Equal([Path.Combine(folder.Path, "a.css")], loader.Calls.Select(call => call.Location));
        Assert.Equal("rgb(255, 0, 0)", WebInteraction.Computed(page, "p", "color"));
        Assert.Empty(page.Report.Items);
    }
}
