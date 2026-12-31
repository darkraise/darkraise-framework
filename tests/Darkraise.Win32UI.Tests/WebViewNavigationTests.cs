using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Web pages in the control: what a browser's window needs of it, with a network that gives a test's answers.
[Collection("ThemeManager")]
public sealed class WebViewNavigationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-webview-navigation-").FullName;

    public WebViewNavigationTests() => ThemeManager.Initialize();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static WebNavigation To(string path) => new() { Address = "https://site.test" + path };

    private static Servers Site() =>
        new Servers()
            .Html("/a", "<title>A</title><a id=l href=/b style='position:fixed'>link</a><div style='height:5000px'></div>")
            .Html("/b", "<title>B</title><p>Text");

    private static WebViewHarness Open(Servers servers, string path)
    {
        var web = new WebViewHarness();
        web.View.Network = servers;
        Go(web, To(path));
        return web;
    }

    private static void Go(WebViewHarness web, WebNavigation navigation)
    {
        web.View.Navigate(navigation);
        web.Settle();
    }

    private string Write(string name, string html)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllText(path, WebViewHarness.Sheet + html);
        return path;
    }

    [Fact]
    public void Without_a_network_a_web_address_fails()
    {
        using var web = new WebViewHarness();
        WebLoadFailedEventArgs? failed = null;
        web.View.LoadFailed += (_, e) => failed = e;
        Go(web, To("/a"));
        Assert.Equal(
            ("https://site.test/a", "Network access is off.", NetworkFailure.RefusedAddress),
            (failed!.Path, failed.Reason, failed.NetworkFailure)
        );
        Assert.Equal((null, 0, false), (web.View.Address, web.View.History.Count, web.View.IsBusy));
    }

    [Fact]
    public void Views_with_one_storage_share_what_a_site_keeps()
    {
        const string Counts = "<title></title><script>document.title = localStorage.n = +(localStorage.n ?? 0) + 1</script>";
        Servers servers = Site().Html("/n", Counts);
        var storage = new WebStorage();
        string[] titles =
        [
            .. new[] { storage, null, storage }.Select(shared =>
            {
                using var web = new WebViewHarness();
                web.View.RunsScripts = true;
                web.View.Network = servers;
                web.View.Storage = shared;
                Go(web, To("/n"));
                return web.View.Title!;
            }),
        ];
        Assert.Equal(["1", "1", "2"], titles);
    }

    [Fact]
    public void A_link_is_followed_when_the_host_navigates_and_the_history_leads_back()
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/a");
        int moves = 0;
        web.View.HistoryChanged += (_, _) => moves++;
        web.View.NavigationRequested += (_, e) => web.View.Navigate(e.Navigation!);
        Assert.Equal(("https://site.test/a", "A", null), (web.View.Address, web.View.Title, web.View.Source));
        Assert.False(web.View.CanGoBack || web.View.GoBack());

        web.View.ScrollTo(null, 0, 900);
        web.Click("#l");
        web.Settle();
        Assert.Equal(("B", "https://site.test/a"), (web.View.Title, servers.Requests[^1].Referrer));
        Assert.Equal((true, false, 1, 1), (web.View.CanGoBack, web.View.CanGoForward, web.View.HistoryIndex, moves));

        Assert.True(web.View.GoBack());
        web.Settle();
        Assert.Equal(("A", 900f), (web.View.Title, web.View.Frame!.ScrollY));
        Assert.Equal(NetworkCacheMode.PreferKept, servers.Requests[^1].CacheMode);
        Assert.True(web.View.GoForward());
        web.Settle();
        Assert.Equal(["A", "B"], web.View.History.Select(entry => entry.Title));
        Assert.Equal((false, "B"), (web.View.GoForward(), web.View.Title));
    }

    [Fact]
    public void A_page_is_loaded_before_its_files_and_escape_ends_the_rest()
    {
        Servers servers = new Servers().Html("/a", "<title>A</title><p>x<img src=/slow.png><script src=/slow.js></script>");
        servers.Held.Add("https://site.test/slow.png");
        servers.Held.Add("https://site.test/slow.js");
        using var web = new WebViewHarness();
        web.View.Network = servers;
        var told = new List<string>();
        web.View.Loaded += (_, _) => told.Add($"loaded {web.View.IsComplete}");
        web.View.Completed += (_, _) => told.Add($"completed {web.View.IsComplete}");
        Go(web, To("/a"));
        Assert.Equal(["loaded False"], told);
        Assert.Equal((false, true, "A"), (web.View.IsLoading, web.View.IsBusy, web.View.Title));
        Assert.Equal(WebLoadStage.LoadingFiles, web.View.Progress.Stage);

        Assert.True(web.View.PressKey("Escape"));
        web.Settle();
        web.Settle();
        Assert.Equal(["loaded False", "completed True"], told);
        Assert.Equal((false, WebLoadProgress.None), (web.View.IsBusy, web.View.Progress));
        Assert.False(web.View.PressKey("Escape"));
    }

    [Fact]
    public void Back_passes_over_the_places_a_page_made_by_itself()
    {
        Servers servers = Site().Html("/trap", "<title>Trap</title><p>x<script>history.pushState(1, '', '#1')</script>");
        using WebViewHarness web = Open(servers, "/a");
        Go(web, To("/trap"));
        Assert.Equal((2, 3), (web.View.HistoryIndex, web.View.History.Count));

        Assert.True(web.View.GoBack());
        web.Settle();
        Assert.Equal(("A", 0), (web.View.Title, web.View.HistoryIndex));
        Assert.True(web.View.GoForward());
        web.Settle();
        // It has made its place again.
        Assert.Equal(("Trap", 3), (web.View.Title, web.View.HistoryIndex));
        Assert.True(web.View.GoBack());
        web.Settle();
        Assert.Equal("A", web.View.Title);
    }

    [Fact]
    public void A_reload_asks_the_server_again_and_keeps_the_place()
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/a");
        web.View.ScrollTo(null, 0, 700);
        web.View.Reload();
        web.Settle();
        Assert.Equal((2, NetworkCacheMode.Revalidate), (servers.Requests.Count, servers.Requests[^1].CacheMode));
        Assert.Equal((700f, 1), (web.View.Frame!.ScrollY, web.View.History.Count));

        // With another option the page is made anew, and is at the same address.
        web.View.RunsScripts = false;
        web.View.Reload();
        web.Settle();
        Assert.Equal((3, "https://site.test/a", 1), (servers.Requests.Count, web.View.Address, web.View.History.Count));
    }

    // What another page's link gives: that page is told to the server, and is no more allowed than its own network.
    private static WebNavigation Led(string path, string from = "https://other.test")
    {
        WebOrigin origin = WebOrigin.Of(from);
        return To(path) with { Initiator = new NetworkInitiator(origin, origin, false), Referrer = from + "/page" };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_reload_with_another_option_still_tells_who_led_to_the_page(bool isNetwork)
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/b");
        Go(web, Led("/a"));
        NetworkRequest asked = servers.Requests[^1];
        web.View.ScrollTo(null, 0, 700);
        if (isNetwork)
            web.View.Network = servers = Site();
        else
            web.View.RunsAnimations = !web.View.RunsAnimations;

        web.View.Reload();
        web.Settle();

        NetworkRequest again = servers.Requests[^1];
        Assert.NotSame(asked, again);
        Assert.Equal(
            (asked.Address, asked.Initiator, "https://other.test/page", NetworkCacheMode.Revalidate),
            (again.Address, again.Initiator, again.Referrer, again.CacheMode)
        );
        Assert.Equal(("A", 700f), (web.View.Title, web.View.Frame!.ScrollY));
    }

    [Fact]
    public void A_reload_without_the_cache_still_tells_who_led_to_the_page()
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/b");
        Go(web, Led("/a"));
        NetworkRequest asked = servers.Requests[^1];
        web.View.ScrollTo(null, 0, 700);

        web.View.ReloadWithoutCache();
        web.Settle();

        NetworkRequest again = servers.Requests[^1];
        Assert.NotSame(asked, again);
        Assert.Equal(
            (asked.Address, asked.Initiator, "https://other.test/page", NetworkCacheMode.Reload),
            (again.Address, again.Initiator, again.Referrer, again.CacheMode)
        );
        Assert.Equal((700f, 2, 1), (web.View.Frame!.ScrollY, web.View.History.Count, web.View.HistoryIndex));
    }

    [Fact]
    public void Back_shows_a_page_with_the_options_of_now()
    {
        Servers servers = Site()
            .Html("/s", "<title>Off</title><div style='height:5000px'></div><script>document.title = 'Ran'</script>");
        using WebViewHarness web = Open(servers, "/b");
        Go(web, Led("/s"));
        Assert.Equal("Ran", web.View.Title);
        web.View.ScrollTo(null, 0, 600);
        Go(web, To("/a"));
        web.View.RunsScripts = false;

        Assert.True(web.View.GoBack());
        web.Settle();

        Assert.Equal(("Off", 600f), (web.View.Title, web.View.Frame!.ScrollY));
        NetworkRequest again = servers.Requests[^1];
        Assert.Equal(
            ("https://other.test", "https://other.test/page", NetworkCacheMode.PreferKept),
            (again.Initiator?.Origin.ToString(), again.Referrer, again.CacheMode)
        );
        Assert.False(web.View.Go(1) || web.View.Go(-1));
    }

    [Fact]
    public void Back_with_another_option_shows_files_and_markup_too()
    {
        string file = Write("file.html", "<title>File</title>");
        using WebViewHarness web = Open(Site(), "/a");
        web.View.LoadHtml(WebViewHarness.Sheet + "<title>Markup</title>", _folder);
        web.Settle();
        Go(web, new WebNavigation { Address = file });
        Go(web, To("/b"));
        web.View.RunsScripts = false;

        Assert.True(web.View.Go(-1));
        web.Settle();
        Assert.Equal(("File", file), (web.View.Title, web.View.Source));

        web.View.LoadHtml(WebViewHarness.Sheet + "<title>Markup</title>", _folder);
        web.Settle();
        Go(web, To("/b"));
        web.View.RunsScripts = true;
        Assert.True(web.View.GoBack());
        web.Settle();
        Assert.Equal(("Markup", "about:blank"), (web.View.Title, web.View.Address));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_form_is_sent_again_with_another_option_only_when_the_user_agrees(int by)
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/b");
        Go(web, Led("/a") with { Method = "POST", Body = "x=1"u8.ToArray(), ContentType = "text/plain" });
        if (by < 0)
            Go(web, To("/b"));
        string? title = web.View.Title;
        int asked = servers.Requests.Count;
        web.View.RunsScripts = false;

        Assert.True(web.View.Go(by));
        web.Settle();
        Assert.Equal((title, asked, false), (web.View.Title, servers.Requests.Count, web.View.IsBusy));
        Assert.Equal(["https://site.test/a"], web.Host.Resends);

        web.Host.AllowsResend = true;
        Assert.True(web.View.Go(by));
        web.Settle();
        NetworkRequest sent = servers.Requests[^1];
        Assert.Equal(
            ("A", "POST", "x=1", "https://other.test", asked + 1),
            (
                web.View.Title,
                sent.Method,
                System.Text.Encoding.ASCII.GetString(sent.Body!.Value.Span),
                sent.Initiator?.Origin.ToString(),
                servers.Requests.Count
            )
        );
        Assert.Equal(2, web.Host.Resends.Count);
    }

    [Fact]
    public void A_page_that_cannot_be_loaded_says_why_and_is_tried_again()
    {
        Servers servers = Site().Fail("/gone", NetworkFailure.Certificate, "Not trusted.");
        using WebViewHarness web = Open(servers, "/a");
        WebLoadFailedEventArgs? failed = null;
        web.View.LoadFailed += (_, e) => failed = e;
        Go(web, To("/gone"));
        Assert.Equal(
            ("https://site.test/gone", "Not trusted.", NetworkFailure.Certificate, 0, false),
            (failed!.Address, failed.Reason, failed.NetworkFailure, failed.Status, failed.KeepsPage)
        );
        Assert.Equal((null, 1, true), (web.View.Frame, web.View.HistoryIndex, web.View.CanGoBack));

        servers.Html("/gone", "<title>Back</title>");
        web.View.Reload();
        web.Settle();
        Assert.Equal(("Back", 2), (web.View.Title, web.View.History.Count));

        Go(web, To("/missing"));
        Assert.Equal((404, NetworkFailure.None), (failed!.Status, failed.NetworkFailure));
    }

    [Fact]
    public void A_file_goes_to_the_host_and_the_page_stays()
    {
        Servers servers = Site()
            .Give("/file", 200, "application/zip", "zip", ("Content-Disposition", "attachment; filename=\"a b.zip\""))
            .Give("/none", 204, null, "");
        using WebViewHarness web = Open(servers, "/a");
        web.View.LoadFailed += (_, e) => Assert.Fail(e.Reason);
        Go(web, To("/file"));
        Assert.True(servers.Bodies[^1].IsClosed);
        Go(web, To("/none"));

        WebDownloadRequestedEventArgs? asked = null;
        web.View.DownloadRequested += (_, e) => asked = e;
        Go(web, To("/file"));
        Assert.Equal("a b.zip", asked!.SuggestedName);
        Assert.False(servers.Bodies[^1].IsClosed);
        asked.Answer.Dispose();
        Assert.Equal(("A", 1, false), (web.View.Title, web.View.History.Count, web.View.IsBusy));
    }

    [Fact]
    public void A_file_that_the_page_made_goes_where_the_others_go()
    {
        Servers servers = Site()
            .Html(
                "/made",
                "<title>Made</title><a id=l download='a.txt' href='data:text/plain,made' style='position:fixed'>save</a>"
                    + "<button id=b style='position:fixed;top:200px'>b</button>"
                    + "<script>document.getElementById('b').onclick = () => document.getElementById('l').click()</script>"
            );
        using var web = new WebViewHarness();
        web.View.Network = servers;
        web.View.RunsScripts = true;
        Go(web, To("/made"));

        web.Click("#l");
        web.Settle();
        Assert.Equal("a.txt", Assert.Single(web.Host.Downloads).SuggestedName);

        var asked = new List<WebDownloadRequestedEventArgs>();
        web.View.DownloadRequested += (_, e) => asked.Add(e);
        web.Click("#l");
        web.Settle();
        web.Click("#b");
        web.Settle();
        Assert.Single(web.Host.Downloads);
        Assert.Equal([(true, true), (true, false)], asked.Select(e => (e.IsMadeByPage, e.IsOfUser)));
        Assert.Equal(("a.txt", "https://site.test/made"), (asked[0].SuggestedName, asked[0].Answer.Address));
        using var text = new StreamReader(asked[0].Answer.Body);
        Assert.Equal("made", text.ReadToEnd());
        Assert.Equal(("Made", 1), (web.View.Title, web.View.History.Count));
    }

    [Fact]
    public void A_frame_is_shown_scrolled_and_gives_its_files()
    {
        Servers servers = Site()
            .Html(
                "/frames",
                "<title>Frames</title><iframe src=/inner style='position:absolute;border:0;left:0;top:0;width:200px;height:100px'></iframe>"
            )
            .Html(
                "/inner",
                "<a href=/file style='position:absolute;width:200px;height:50px'>Get</a><div style='height:400px'></div>"
            )
            .Give("/file", 200, "application/zip", "zip", ("Content-Disposition", "attachment; filename=x.zip"));
        using WebViewHarness web = Open(servers, "/frames");
        web.View.LoadFailed += (_, e) => Assert.Fail(e.Reason);
        WebDownloadRequestedEventArgs? asked = null;
        web.View.DownloadRequested += (_, e) => asked = e;
        Assert.False(web.View.IsBusy);

        web.Click((50, 20));
        web.Settle();
        Assert.Equal(("x.zip", true), (asked!.SuggestedName, asked.IsOfUser));
        asked.Answer.Dispose();

        Assert.True(web.Wheel((50, 60), -120));
        web.Settle();
        Assert.Equal(("Frames", 1, "https://site.test/frames"), (web.View.Title, web.View.History.Count, web.View.Address));
    }

    [Fact]
    public void A_view_that_is_not_seen_shows_no_message()
    {
        const string Ask =
            "<title>x</title><script>alert('a'); const c = confirm('c'), p = prompt('p', 'q'); document.title = c + ' ' + p</script>";
        using var web = new WebViewHarness();
        web.Host.ConfirmAnswer = _ => true;
        web.Host.PromptAnswer = (_, text) => text;
        web.View.Network = Site().Html("/ask", Ask);
        web.View.RunsScripts = true;
        web.View.Visible = false;
        Go(web, To("/ask"));
        Assert.Equal("false null", web.View.Title);
        Assert.Empty(web.Host.Alerts);
        Assert.Empty(web.Host.Confirms);
        Assert.Empty(web.Host.Prompts);

        web.View.Visible = true;
        Go(web, To("/ask"));
        Assert.Equal(("true q", 1), (web.View.Title, web.Host.Alerts.Count));

        // A host that words the caption knows whether the user is there.
        string? caption = "Message from site.test";
        web.View.MessageCaption = () => caption;
        web.View.Visible = false;
        Go(web, To("/ask"));
        Assert.Equal(("true q", 2), (web.View.Title, web.Host.Alerts.Count));
        caption = null;
        web.View.Visible = true;
        Go(web, To("/ask"));
        Assert.Equal(("false null", 2), (web.View.Title, web.Host.Alerts.Count));
    }

    [Fact]
    public void A_second_file_that_the_page_led_to_by_itself_leaves_the_page_too()
    {
        Servers servers = Site()
            .Html("/files", "<title>Files</title><script>setInterval(() => location = '/file', 20)</script>")
            .Give("/file", 200, "application/zip", "zip");
        using var web = new WebViewHarness();
        web.View.Network = servers;
        web.View.RunsScripts = true;
        var given = new List<bool>();
        web.View.LoadFailed += (_, e) => Assert.Fail(e.Reason);
        web.View.NavigationRequested += (_, e) => web.View.Navigate(e.Navigation!);
        web.View.DownloadRequested += (_, e) =>
        {
            given.Add(e.IsOfUser);
            e.Answer.Dispose();
        };
        Go(web, To("/files"));
        web.Run(TimeSpan.FromMilliseconds(200));

        Assert.Equal([false], given);
        Assert.True(servers.Requests.Count > 3);
        Assert.Equal(("Files", 1), (web.View.Title, web.View.History.Count));

        web.View.StopLoading();
        Go(web, To("/file"));
        Assert.Equal([false, true], given);
    }

    [Fact]
    public void A_form_that_is_not_kept_any_more_leaves_the_page_after_another_option()
    {
        using WebViewHarness web = Open(Site(), "/b");
        // Past what a page keeps of all its history.
        Go(web, Led("/b") with { Method = "POST", Body = new byte[WebLimits.Default.MaxResourceBytes + 1] });
        Go(web, To("/a"));
        web.View.LoadFailed += (_, e) => Assert.Fail(e.Reason);
        web.Host.AllowsResend = true;
        web.View.RunsScripts = !web.View.RunsScripts;

        Assert.False(web.View.GoBack());
        web.Settle();
        Assert.Equal(("A", 3), (web.View.Title, web.View.History.Count));
        Assert.Empty(web.Host.Resends);

        // With the options of before the page itself would go there.
        web.View.RunsScripts = !web.View.RunsScripts;
        Assert.False(web.View.GoBack());
        web.Settle();
        Assert.Equal(("A", 3, 2), (web.View.Title, web.View.History.Count, web.View.HistoryIndex));
        Assert.True(web.View.Go(-2));
        web.Settle();
        Assert.Equal("B", web.View.Title);
    }

    [Fact]
    public void The_host_hears_of_the_link_under_the_pointer_and_of_a_menu_on_it()
    {
        using WebViewHarness web = Open(Site(), "/a");
        var links = new List<string?>();
        WebContextMenuEventArgs? menu = null;
        WebNavigationEventArgs? led = null;
        web.View.HoveredLinkChanged += (_, _) => links.Add(web.View.HoveredLink);
        web.View.ContextMenuRequested += (_, e) => menu = e;
        web.View.NavigationRequested += (_, e) => led = e;
        Assert.True(web.View.HoverElement("#l"));
        var box = web.View.BoxOf("#l")!.Value;
        web.View.OnMouseDown(MouseButton.Right, box.X + 2, box.Y + 2);
        web.View.OnMouseUp(MouseButton.Right, box.X + 2, box.Y + 2);
        web.View.OnMouseLeave();
        Assert.Equal(["https://site.test/b", null], links);
        Assert.Equal("https://site.test/b", menu!.Link);
        Assert.Null(led);

        menu.OpenLink();
        Assert.Equal(("https://site.test/b", true, true), (led!.Location, led.NewWindow, led.InBackground));
        Assert.Equal("https://site.test", led.Navigation!.Initiator!.Origin.ToString());
        led = null;
        Go(web, To("/b"));
        menu.OpenLink();
        Assert.Null(led);
    }

    [Fact]
    public void A_file_to_save_that_is_not_there_leaves_the_page()
    {
        using WebViewHarness web = Open(Site(), "/a");
        WebLoadFailedEventArgs? failed = null;
        web.View.LoadFailed += (_, e) => failed = e;
        Go(web, To("/missing") with { DownloadName = "" });
        Assert.Equal((true, 404, "A"), (failed!.KeepsPage, failed.Status, web.View.Title));
    }

    [Fact]
    public void Stopping_a_load_leaves_the_page_and_progress_tells_of_it()
    {
        Servers servers = Site();
        using WebViewHarness web = Open(servers, "/a");
        var stages = new List<WebLoadStage>();
        web.View.ProgressChanged += (_, _) => stages.Add(web.View.Progress.Stage);
        web.View.Navigate(To("/b"));
        Assert.Equal((WebLoadStage.Waiting, "https://site.test/b"), (web.View.Progress.Stage, web.View.Progress.Address));
        web.View.StopLoading();
        Assert.False(web.View.IsBusy);
        web.Settle();
        Assert.Equal(("A", WebLoadProgress.None), (web.View.Title, web.View.Progress));
        web.Run(TimeSpan.FromMilliseconds(100));
        Go(web, To("/b"));
        web.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal(WebLoadStage.Idle, stages[^1]);
        Assert.Contains(stages, stage => stage != WebLoadStage.Idle);
    }

    [Fact]
    public void Source_follows_the_history_and_only_local_files_are_watched()
    {
        string first = Write("first.html", "<title>First</title>");
        string second = Write("second.html", "<title>Second</title>");
        using var web = new WebViewHarness();
        web.View.Network = Site();
        web.View.AutoReload = true;
        web.View.Source = first;
        web.Settle();
        web.View.Source = second;
        web.Settle();
        Assert.True(web.View.GoBack());
        web.Settle();
        Assert.Equal(("First", first), (web.View.Title, web.View.Source));
        Assert.Equal([first], web.Watched);
        File.WriteAllText(first, "<title>Changed</title>");
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal(("Changed", 2), (web.View.Title, web.View.History.Count));

        Go(web, To("/a"));
        Assert.Equal((null, 0), (web.View.Source, web.Watching));
        web.View.Source = null;
        Assert.Equal((null, null), (web.View.Address, web.View.Frame));
        web.View.Source = first;
        web.Settle();
        Assert.Equal("Changed", web.View.Title);
    }

    [Fact]
    public void A_file_to_save_leaves_the_page_watched()
    {
        string page = Write("page.html", "<title>Page</title>");
        using var web = new WebViewHarness();
        web.View.Network = Site().Give("/file", 200, "application/zip", "zip");
        web.View.AutoReload = true;
        web.View.Source = page;
        web.Settle();
        Go(web, To("/file"));
        Assert.Equal((1, page), (web.Watching, web.View.Source));
        File.WriteAllText(page, "<title>Changed</title>");
        web.Change();
        web.Advance(TimeSpan.FromMilliseconds(200));
        Assert.Equal("Changed", web.View.Title);
    }

    private sealed class Body(string text) : MemoryStream(System.Text.Encoding.UTF8.GetBytes(text))
    {
        internal bool IsClosed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsClosed = true;
            base.Dispose(disposing);
        }
    }

    // What no test gave is a 404 without a body.
    private sealed class Servers : IPageNetwork
    {
        private readonly Dictionary<string, Func<string, NetworkResponse>> _answers = new(StringComparer.Ordinal);

        internal List<NetworkRequest> Requests { get; } = [];

        internal List<Body> Bodies { get; } = [];

        // Addresses that never answer.
        internal HashSet<string> Held { get; } = [];

        internal Servers Html(string path, string html) => Give(path, 200, "text/html", WebViewHarness.Sheet + html);

        internal Servers Give(string path, int status, string? type, string text, params (string Name, string Value)[] headers)
        {
            _answers["https://site.test" + path] = address =>
            {
                var body = new Body(text);
                Bodies.Add(body);
                return new NetworkResponse(address, status, body)
                {
                    MediaType = type,
                    Headers = [.. headers.Select(header => new NetworkHeader(header.Name, header.Value))],
                };
            };
            return this;
        }

        internal Servers Fail(string path, NetworkFailure failure, string reason)
        {
            _answers["https://site.test" + path] = address => NetworkResponse.Failed(address, failure, reason);
            return this;
        }

        public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            cancellationToken.ThrowIfCancellationRequested();
            if (Held.Contains(request.Address))
            {
                var never = new TaskCompletionSource<NetworkResponse>();
                cancellationToken.Register(() => never.TrySetCanceled(cancellationToken));
                return never.Task;
            }
            return Task.FromResult(
                _answers.TryGetValue(request.Address.Split('#')[0], out Func<string, NetworkResponse>? answer)
                    ? answer(request.Address)
                    : new NetworkResponse(request.Address, 404, Stream.Null)
            );
        }

        public string GetScriptCookies(string address, NetworkInitiator page) => "";

        public void SetScriptCookie(string address, NetworkInitiator page, string cookie) { }
    }
}
