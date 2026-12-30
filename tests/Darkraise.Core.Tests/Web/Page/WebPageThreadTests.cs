using Darkraise.Tests.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// D5: the page belongs to the thread that created it; reads run as background work and come back through posts.
[Trait("Category", "Webview")]
public sealed class WebPageThreadTests
{
    [Fact]
    public void Every_member_refuses_another_thread()
    {
        using var host = new ThreadedWebHost();
        WebPage page = host.Invoke(() => WebPage.Create(WebPages.Options(), host));
        Action[] calls =
        [
            () => page.LoadAsync("a.html"),
            () => page.LoadHtml("<p>", "."),
            () => page.Update(),
            () => page.ScrollBy(0, 1),
            () => page.HitTest(0, 0),
            () => _ = page.Report,
            () => page.SelectionColor = default,
            page.Unload,
            page.Dispose,
        ];

        foreach (Action call in calls)
            Assert.Throws<InvalidOperationException>(call);
        host.Invoke(() =>
        {
            page.Dispose();
            return 0;
        });
    }

    [Fact]
    public void Reads_run_in_the_background_and_layout_on_the_owner_thread()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<link rel=stylesheet href=a.css><p>Text</p>");
        folder.Write("a.css", "p { margin: 0 }");
        using var host = new ThreadedWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        var measurer = new ThreadRecordingMeasurer(WebUnitLayout.Measurer());
        WebPage page = host.Invoke(() => WebPage.Create(WebPages.Options(loader, measurer), host));

        Task<WebLoadResult> load = host.Invoke(() => page.LoadAsync(path));
        Assert.True(load.Wait(TimeSpan.FromSeconds(30)));
        bool painted = host.Invoke(() => page.Update() is not null);

        Assert.True(load.Result.IsLoaded);
        Assert.True(painted);
        Assert.Equal(2, loader.Calls.Count);
        Assert.All(loader.Calls, call => Assert.NotEqual(host.OwnerThreadId, call.Thread));
        Assert.NotEmpty(measurer.Threads);
        Assert.All(measurer.Threads, thread => Assert.Equal(host.OwnerThreadId, thread));
        host.Invoke(() =>
        {
            page.Dispose();
            return 0;
        });
    }

    [Fact]
    public void A_post_run_off_the_owner_thread_fails_the_load()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<p>Text</p>");
        var host = new InlineHost();
        using var page = WebPage.Create(WebPages.Options(), host);

        Task<WebLoadResult> load = page.LoadAsync(path);
        host.Background!.Join(TimeSpan.FromSeconds(30));

        Assert.True(load.IsFaulted);
        Assert.IsType<InvalidOperationException>(load.Exception!.InnerException);
        Assert.Null(page.Document);
    }

    // A broken host: it runs background work on a thread of its own and posts inline on that thread.
    private sealed class InlineHost : IWebHost
    {
        internal Thread? Background { get; private set; }

        public TimeSpan Now => TimeSpan.Zero;

        public void Post(Action callback) => callback();

        public bool SetClipboardText(string text) => false;

        public void ShowAlert(string message) { }

        public void RunBackground(Action work)
        {
            Background = new Thread(() => work());
            Background.Start();
        }
    }
}
