using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// D5: Dispose cancels the page's reads and drops every post that arrives later.
[Trait("Category", "Webview")]
public sealed class WebPageLifetimeTests
{
    [Fact]
    public void A_read_queued_before_dispose_never_runs()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<p>Text</p>");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        var page = WebPage.Create(WebPages.Options(loader), host);

        Task<WebLoadResult> load = page.LoadAsync(path);
        page.Dispose();
        host.RunUntilIdle();

        Assert.True(load.IsCanceled);
        Assert.Empty(loader.Calls);
        Assert.Equal(0, host.PendingCount);
    }

    [Fact]
    public void Sheets_read_after_dispose_are_dropped()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<link rel=stylesheet href=a.css><link rel=stylesheet href=b.css>");
        folder.Write("a.css", "@import 'c.css';");
        folder.Write("b.css", "p { color: red }");
        folder.Write("c.css", "p { color: blue }");
        var host = new SteppedHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        var page = WebPage.Create(WebPages.Options(loader), host);

        Task<WebLoadResult> load = page.LoadAsync(path);
        Assert.True(host.RunOne()); // the page's read
        Assert.True(host.RunOne()); // its post: parse, then the two sheets' reads queued
        Assert.True(host.RunOne()); // a.css read, its post queued
        page.Dispose();
        host.RunUntilIdle();

        Assert.True(load.IsCanceled);
        Assert.Equal(2, loader.Calls.Count);
        Assert.Equal(0, host.Pending);
        Assert.Throws<ObjectDisposedException>(() => page.Update());
        Assert.Throws<ObjectDisposedException>(() => _ = page.Report);
        Assert.Throws<ObjectDisposedException>(() => page.LoadHtml("<p>", folder.Path));
        page.Dispose();
    }

    [Fact]
    public void A_loaded_page_releases_its_document()
    {
        var host = new ManualWebHost();
        var page = WebPage.Create(WebPages.Options(), host);
        page.LoadHtml("<p id=a>Text</p>", Path.GetTempPath());
        page.Update();
        Darkraise.Text.Html.Core.HtmlDocument document = page.Document!;

        page.Dispose();

        Assert.Null(page.Document);
        Assert.Null(document.MutationObserver);
    }

    [Fact]
    public void Unload_drops_the_page_and_everything_the_user_did_in_it_and_the_next_load_works()
    {
        (WebPage page, ManualWebHost host) = WebInteraction.Open(
            "<title>First</title><img src='gone.png'><a id=a href='#b'>link</a><div style='height: 3000px'></div>"
        );
        using (page)
        {
            WebInteraction.Key(page, "Tab");
            WebInteraction.Key(page, "a", WebModifiers.Control);
            page.ScrollBy(0, 500);
            page.Update();

            page.Unload();

            Assert.Null(page.Document);
            Assert.Null(page.Frame);
            Assert.Null(page.Update());
            Assert.Null(page.FocusedElement);
            Assert.Equal(("", "", "default"), (page.Title, page.SelectedText, page.Cursor));
            Assert.Empty(page.Report.Items);

            page.LoadHtml("<title>Second</title><div style='height: 3000px'></div>", AppContext.BaseDirectory);
            host.RunUntilIdle();
            Assert.Equal((0, "Second"), (page.Update()!.ScrollY, page.Title));
        }
    }

    [Fact]
    public void Unload_cancels_a_load_that_is_not_done()
    {
        var host = new ManualWebHost();
        using var page = WebPage.Create(WebPages.Options(), host);
        Task<WebLoadResult> load = page.LoadAsync("page.html");

        page.Unload();
        host.RunUntilIdle();

        Assert.True(load.IsCanceled);
        Assert.Null(page.Document);
    }
}
