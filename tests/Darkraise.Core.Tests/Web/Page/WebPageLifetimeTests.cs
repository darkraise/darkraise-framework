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
}
