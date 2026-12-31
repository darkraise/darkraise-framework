using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// How far a load is, as a host shows it, and the end of one that the user stops.
[Trait("Category", "Webview")]
public sealed class WebProgressTests
{
    private const string Address = "https://site.test/dir/page.html";
    private const string Html =
        "<title>New</title><link rel=stylesheet href=a.css><img src=a.png><img src=a.png><p>Text<script>0</script>";

    [Fact]
    public void A_load_tells_of_the_wait_the_document_and_its_files()
    {
        FakeNetwork network = new FakeNetwork().Html(Address, Html).Hold(Address).Hold("https://site.test/dir/a.css");
        using NetworkPage page = network.Page();
        var told = new List<WebLoadStage>();
        page.View.ProgressChanged += (_, _) => told.Add(page.View.Progress.Stage);

        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address + "#x" });
        Assert.Equal(new WebLoadProgress(WebLoadStage.Waiting, Address + "#x", 0, null, 0, 0), page.View.Progress);
        Assert.Empty(told);
        page.Host.RunUntilIdle();
        Assert.Equal([WebLoadStage.Waiting], told);
        page.Host.Advance(TimeSpan.FromMilliseconds(20));
        network.LetGo(Address);
        page.Host.RunUntilIdle();
        Assert.Equal(new WebLoadProgress(WebLoadStage.LoadingFiles, Address + "#x", Html.Length, null, 1, 2), page.View.Progress);
        page.Host.Advance(TimeSpan.FromMilliseconds(20));
        network.LetGo("https://site.test/dir/a.css");
        page.Host.RunUntilIdle();
        Assert.True(load.Result.IsLoaded);
        // The page is shown; it is done once its scripts have had their load event.
        Assert.Equal(WebLoadStage.LoadingFiles, page.View.Progress.Stage);
        page.View.Update();
        page.Host.RunUntilIdle();
        Assert.Equal(WebLoadProgress.None, page.View.Progress);
        // At most once a frame: the last word comes when the next one is due.
        TimeSpan due = Assert.NotNull(page.View.NextWake);
        Assert.True(due <= page.Host.Now + TimeSpan.FromMilliseconds(16));
        page.Host.Advance(TimeSpan.FromMilliseconds(16));
        page.View.Update();
        Assert.Equal(WebLoadStage.Idle, told[^1]);
        Assert.True(told.Count <= 4);
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void A_stop_before_the_document_leaves_the_page_as_it_is()
    {
        FakeNetwork network = new FakeNetwork()
            .Html("https://site.test/a", "<title>Old</title>")
            .Html(Address, Html)
            .Hold(Address);
        using NetworkPage page = network.Open("https://site.test/a");
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();
        page.View.StopLoading();
        Assert.True(load.IsCanceled);
        Assert.True(network.Tokens[^1].IsCancellationRequested);
        page.Host.RunUntilIdle();
        Assert.Equal(("Old", WebLoadProgress.None, 1), (page.View.Title, page.View.Progress, page.View.History.Count));
    }

    [Fact]
    public void A_stop_after_the_document_shows_it_with_what_it_has()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Address, Html + "<style>@import 'b.css'</style>")
            .Give("https://site.test/dir/a.css", "text/css", "@import 'late.css'; p { color: red }")
            .Hold("https://site.test/dir/a.css")
            .Hold("https://site.test/dir/b.css");
        using NetworkPage page = network.Page();
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.RunUntilIdle();
        Assert.False(load.IsCompleted);
        page.View.StopLoading();
        page.Host.RunUntilIdle();
        Assert.True(load.Result.IsLoaded);
        Assert.Equal("New", page.View.Title);
        Assert.Contains(page.Issues, issue => issue.Message.Contains("The loading was stopped.", StringComparison.Ordinal));

        // The page may ask for more, which a stop ends too.
        network.Hold("https://site.test/dir/c.png").Give("https://site.test/dir/d.png", "image/png", "x");
        page.Run("var i = document.createElement('img'); i.src = 'c.png'; i.onerror = () => i.title = 'failed'");
        page.Host.RunUntilIdle();
        page.View.StopLoading();
        page.Settle();
        Assert.Equal("failed", page.Eval("i.title"));
        page.Run("i.src = 'd.png'");
        page.Host.RunUntilIdle();
        Assert.Equal("https://site.test/dir/d.png", network.Asked.Last());
    }

    [Fact]
    public void A_refresh_that_waits_is_dropped_by_a_stop()
    {
        using NetworkPage page = new FakeNetwork().OpenHtml("<meta http-equiv=refresh content='1;url=/next'>");
        page.View.StopLoading();
        page.Host.Advance(TimeSpan.FromSeconds(2));
        page.View.Update();
        Assert.Empty(page.Asked);
    }
}
