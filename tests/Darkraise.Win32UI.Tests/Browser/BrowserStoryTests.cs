using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Browser.Views;
using Darkraise.Tests.Browser;
using Darkraise.Tests.Web.Networking;
using Darkraise.Web;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Browser;

// What a person does from one end to the other, with every step through the controls and the profile.
[Collection("ThemeManager")]
public sealed class BrowserStoryTests : IDisposable
{
    private const string A = "https://site.test/a";
    private const string B = "https://site.test/b";
    private const string C = "https://other.test/c";
    private const string Html = "Content-Type: text/html; charset=utf-8";
    private const int Up = 0x26;
    private const int Down = 0x28;
    private const int Tab = 0x09;
    private const int Delete = 0x2E;
    private const int Plus = 0xBB;

    private readonly List<BrowserHarness> _browsers = [];

    public BrowserStoryTests() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (BrowserHarness browser in _browsers)
        {
            browser.Dispose();
            Directory.Delete(browser.Host.DownloadsFolder, recursive: true);
        }
    }

    private BrowserHarness Start(MemoryProfile? files = null, HttpPageNetwork? network = null)
    {
        var browser = new BrowserHarness(files: files, network: network);
        _browsers.Add(browser);
        browser.Network.Page(A, "<title>Page A</title><a href=/b style='display:block;width:200px;height:40px'>b</a>");
        browser.Network.Page(B, "<title>Page B</title><p>B");
        browser.Network.Page(C, "<title>Page C</title><p>C");
        return browser;
    }

    private static MemoryProfile WithSettings(Func<SettingsValues, SettingsValues> change)
    {
        var files = new MemoryProfile();
        var profile = new BrowserProfile(files, files, files, act => act(), TimeProvider.System);
        profile.Settings.Change(change);
        profile.CloseAsync().Wait(TimeSpan.FromSeconds(10));
        return files;
    }

    [Fact]
    public void A_visit_from_the_address_bar_to_a_saved_file_and_the_next_day()
    {
        BrowserHarness browser = Start(WithSettings(now => now with { OpensLastTabs = true }));
        BrowserView view = browser.View;

        // An address, a link into a new tab, and back in the first one.
        Type(browser, "site.test/a");
        Assert.Equal("Page A", browser.Active.Title);
        Click(browser, MouseButton.Middle);
        Assert.Equal(["Page A", "Page B"], Titles(browser));
        Assert.Equal("Page A", browser.Active.Title);
        Click(browser);
        Assert.Equal("Page B", browser.Active.Title);
        view.BackButton.PerformClick();
        Assert.Equal("Page A", browser.Settle().Active.Title);
        Assert.True(browser.Press(Tab, ctrl: true));

        // A server that is away, and then back.
        browser.Network.Failure("https://late.test/", NetworkFailure.TimedOut);
        browser.Network.Failure("http://late.test/", NetworkFailure.TimedOut);
        Type(browser, "late.test");
        Assert.Equal("This site takes too long", view.Error.Title);
        browser.Network.Page("http://late.test/", "<title>Late</title>");
        ((Button)view.Error.Buttons[0]).PerformClick();
        Assert.Equal(("Late", "Not secure"), (browser.Settle().Active.Title, view.Address.Mark.Text));

        // A file, which is opened by a click alone.
        browser.Network.File("https://site.test/f", "content", "report.txt");
        Type(browser, "https://site.test/f");
        DownloadItem item = Assert.Single(browser.Profile.Downloads.Items);
        browser.Until(() => item.State != DownloadState.Running);
        Assert.Equal(["report.txt was saved"], browser.Host.Notes);
        Assert.Equal("https://site.test/f", Assert.Single(browser.Files.Marks).Address);
        Assert.Empty(browser.Host.OpenedFiles);
        view.DownloadsButton.PerformClick();
        view.Downloads.Rows.List.ItemActivatedForTest(0);
        Assert.Equal([item.Path], browser.Host.OpenedFiles);
        browser.Session.Tabs.Close(browser.Active.Tab);

        // A bookmark and a larger page.
        Assert.True(browser.Press('1', ctrl: true));
        Assert.True(browser.Press('D', ctrl: true));
        view.Editor.Title.Text = "My A";
        view.Editor.Save();
        Assert.True(browser.Press(Plus, ctrl: true));
        double zoom = browser.Active.View!.Zoom;
        Assert.NotEqual(1, zoom);

        // The next day all of it is there. Only the tab that is shown asks its server.
        BrowserHarness next = Start(browser.Close());
        Assert.Empty(next.Network.Asked);
        next.Settle();
        Assert.Equal(["Page A", "late.test"], Titles(next));
        Assert.Equal(("Page A", zoom), (next.Active.Title, next.Active.View!.Zoom));
        Assert.DoesNotContain("http://late.test/", next.Network.Asked);
        next.Network.Page("http://late.test/", "<title>Late</title>");
        Assert.True(next.Press(Tab, ctrl: true));
        Assert.Equal("Late", next.Settle().Active.Title);
        Assert.Equal("My A", next.Profile.Bookmarks.Find(A)?.Title);
        Assert.Contains(next.Profile.History.Items, visit => visit.Title == "Page B");
        Assert.Equal("report.txt", Assert.Single(next.Profile.Downloads.Items).Name);
    }

    [Fact]
    public void Tabs_of_a_browser_that_broke_off_open_only_when_the_user_agrees()
    {
        BrowserHarness browser = Start();
        browser.Go(A);
        browser.View.NewTab();
        browser.Go(C);
        MemoryProfile files = browser.BreakOff();

        BrowserHarness next = Start(files);
        Assert.True(next.Settle().View.OfferBar.Visible);
        Assert.Contains("your 2 tabs", next.View.OfferBar.Text, StringComparison.Ordinal);
        Assert.Empty(next.Network.Asked);

        // It breaks off again before the answer: the tabs are offered again.
        next.Go(B);
        next = Start(next.BreakOff());
        Assert.Equal([A, C], next.Session.OfferedTabs?.Tabs);
        next.View.OpenOffered.PerformClick();
        Assert.False(next.Settle().View.OfferBar.Visible);
        Assert.Equal(["site.test", "Page C"], Titles(next));
        Assert.Same(next.Active.Issues, Shown(next));

        next = Start(next.BreakOff());
        next.View.RefuseOffered.PerformClick();
        Assert.Equal(["New tab"], Titles(next.Settle()));
        Assert.True(next.Press('T', ctrl: true, shift: true));
        Assert.Equal("Page A", next.Settle().Active.Title);

        // One that was closed without an answer offers them again, and keeps what was open beside them.
        next = Start(Start(next.BreakOff()).Close());
        Assert.True(next.View.OfferBar.Visible);
        next.View.RefuseOffered.PerformClick();
        Assert.True(next.Press('T', ctrl: true, shift: true));
        Assert.Equal("Page A", next.Settle().Active.Title);

        // One that was closed is not offered, and its tabs wait for "Reopen closed tab".
        next = Start(next.Close());
        Assert.False(next.View.OfferBar.Visible);
        Assert.Equal(["New tab"], Titles(next));
        Assert.True(next.Press('T', ctrl: true, shift: true));
        Assert.Equal("Page A", next.Settle().Active.Title);
    }

    [Fact]
    public void A_profile_in_use_opens_no_tabs_and_says_so()
    {
        BrowserHarness browser = Start(WithSettings(now => now with { OpensLastTabs = true }));
        browser.Go(A).BreakOff();
        using IDisposable? held = browser.Files.TryLock("browser");
        BrowserHarness other = Start(browser.Files);
        Assert.True(other.Profile.IsShared);
        Assert.False(other.View.OfferBar.Visible);
        Assert.Equal(["New tab"], Titles(other));
        Assert.Contains("Another Darkraise Browser", Assert.Single(other.Host.Notes), StringComparison.Ordinal);
        Assert.True(other.Press('T', ctrl: true, shift: true));
        Assert.Equal("Page A", other.Settle().Active.Title);
    }

    [Fact]
    public async Task Cookies_and_kept_files_last_until_they_are_cleared()
    {
        await using var sites = Shop();
        BrowserHarness browser = Start(network: sites.Network);
        Visit(browser, "https://shop.example/login", "in");
        await using var later = Shop();
        browser = Start(browser.Close(), later.Network);
        Visit(browser, "https://shop.example/", "Hello user=ada");

        browser.Active.Zoom(1);
        browser.View.NewTab();
        browser.Host.Agrees = false;
        ClearButton(browser).PerformClick();
        Assert.NotEmpty(browser.Settle().Profile.History.Items);
        browser.Host.Agrees = true;
        ClearButton(browser).PerformClick();
        browser.Until(() => browser.Host.Notes.Contains("Browsing data was cleared"));

        Assert.Empty(browser.Profile.History.Items);
        Assert.Empty(later.Network.ExportCookies());
        Assert.Equal(1, browser.Profile.Settings.ZoomOf("https://shop.example/"));
        Assert.False(browser.Session.CanReopen);
        int asked = later.Asked.Count(ask => ask.Target == "/");
        Visit(browser, "https://shop.example/", "Hello nobody");
        Assert.Equal(asked + 1, later.Asked.Count(ask => ask.Target == "/"));

        await using var last = Shop();
        browser = Start(browser.Close(), last.Network);
        Visit(browser, "https://shop.example/", "Hello nobody");
    }

    [Fact]
    public async Task What_a_site_stores_is_for_all_tabs_and_lasts_until_the_cookies_are_cleared()
    {
        await using var sites = Shop();
        BrowserHarness browser = Start(network: sites.Network);
        Visit(browser, "https://shop.example/count", "1 1");
        browser.View.NewTab();
        Visit(browser, "https://shop.example/count", "2 1");
        Visit(browser, "https://shop.example/counted", "2 1");
        await using var later = Shop();
        browser = Start(browser.Close(), later.Network);
        browser.View.NewTab();
        Visit(browser, "https://shop.example/counted", "2 0");

        browser.Host.Agrees = true;
        ClearButton(browser).PerformClick();
        browser.Until(() => browser.Host.Notes.Contains("Browsing data was cleared"));
        browser.View.NewTab();
        Visit(browser, "https://shop.example/counted", "0 0");
    }

    [Fact]
    public async Task Clearing_at_the_end_leaves_bookmarks_and_settings()
    {
        await using var sites = Shop();
        BrowserHarness browser = Start(
            WithSettings(now => now with { ClearsOnExit = true, OpensLastTabs = true }),
            sites.Network
        );
        Visit(browser, "https://shop.example/login", "in");
        browser.Profile.Bookmarks.Add(A, "Mine");
        MemoryProfile files = browser.Close();
        Assert.Equal(["bookmarks.json", "settings.json"], files.Files.Keys.Order(StringComparer.Ordinal));

        browser = Start(files);
        Assert.Equal(["New tab"], Titles(browser));
        Assert.False(browser.Session.CanReopen);
    }

    [Fact]
    public async Task A_page_reaches_the_local_network_only_by_the_users_word()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, "<title>Wiki</title><script>location.href='http://router.example/reboot'</script>", Html),
            tls: true
        );
        sites.Serve("router.example", _ => PageSites.Reply(200, "<title>Router</title>", Html), address: "192.168.0.1");
        BrowserHarness browser = Start(WithSettings(now => now with { OpensLastTabs = true }), sites.Network);
        browser.Session.GoTo("https://wiki.example/");
        browser.Until(() => browser.Active.Tab.State == TabState.Failed);
        Assert.Equal("A page led to your own network", browser.View.Error.Title);

        // None of these is the user's word for it.
        browser.Active.Reload();
        browser.Until(() => browser.Active.Tab.State == TabState.Failed);
        browser.Active.Reload(isHard: true);
        browser.Until(() => browser.Active.Tab.State == TabState.Failed);
        BrowserHarness next = Start(browser.Close(), sites.Network);
        Assert.Equal(["New tab"], Titles(next.Settle()));
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "router.example");
    }

    [Fact]
    public async Task Open_anyway_opens_an_address_of_the_local_network()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, "<title>Wiki</title><script>location.href='http://router.example/'</script>", Html),
            tls: true
        );
        sites.Serve("router.example", _ => PageSites.Reply(200, "<title>Router</title>", Html), address: "192.168.0.1");
        BrowserHarness browser = Start(network: sites.Network);
        browser.Session.GoTo("https://wiki.example/");
        browser.Until(() => browser.Active.Tab.State == TabState.Failed);
        Assert.Equal(["Go back", "Open anyway"], browser.View.Error.Buttons.Select(button => ((Button)button).Text));
        var anyway = (Button)browser.View.Error.Buttons[1];

        // A click that was meant for what stood there before, and one while a key is held, open nothing.
        // Each click starts the time again.
        for (int i = 0; i < 3; i++)
        {
            anyway.PerformClick();
            Assert.Equal(TabState.Failed, browser.Active.Tab.State);
            browser.Wait(499);
        }
        browser.Host.IsInputDown = true;
        browser.Wait(1);
        browser.Settle();
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "router.example");
        browser.Wait(1000);
        anyway.PerformClick();
        Assert.Equal(TabState.Failed, browser.Active.Tab.State);
        browser.Host.IsInputDown = false;
        browser.Wait();
        anyway.PerformClick();
        browser.Until(() => browser.Active.Title == "Router");
    }

    [Fact]
    public async Task Allow_for_this_site_lets_its_pages_ask_the_local_network()
    {
        await using var sites = new PageSites();
        sites.Serve(
            "wiki.example",
            _ => PageSites.Reply(200, "<title>Wiki</title><img src=http://camera.example/now.png>", Html)
        );
        sites.Serve("other.example", _ => PageSites.Reply(200, "<title>Other</title>", Html));
        sites.Serve("camera.example", _ => PageSites.Reply(404), address: "192.168.0.2");
        BrowserHarness browser = Start(network: sites.Network);
        Visit(browser, "http://wiki.example/", "Wiki");
        browser.Until(() => browser.View.Address.Issues.Visible);
        browser.View.Address.Issues.PerformClick();
        Button allow = Assert.Single(
            All(browser.Active.Issues!).OfType<Button>(),
            button => button.Text == "Allow for wiki.example"
        );
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "camera.example");

        // It is for that site alone, and not for the one that has taken its place.
        Visit(browser, "http://other.example/", "Other");
        browser.Wait();
        allow.PerformClick();
        browser.Settle();
        Visit(browser, "http://wiki.example/", "Wiki");
        browser.Until(() => browser.View.Address.Issues.Visible);
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "camera.example");
        allow = Assert.Single(All(browser.Active.Issues!).OfType<Button>(), button => button.Text == "Allow for wiki.example");
        // Its row can have come below the pointer just now.
        allow.PerformClick();
        Assert.Equal(TabState.Loaded, browser.Active.Tab.State);
        browser.Wait();
        allow.PerformClick();
        browser.Until(() => sites.Asked.Any(ask => ask.Host == "camera.example"));
    }

    [Fact]
    public void A_duplicate_keeps_who_led_to_the_page()
    {
        BrowserHarness browser = Start();
        browser.Go(A);
        var led = new NetworkInitiator(WebOrigin.Of("https://other.example/"), WebOrigin.Of("https://other.example/"), false);
        browser
            .Session.OpenTab()
            .Follow(
                new WebNavigation
                {
                    Address = B,
                    Initiator = led,
                    Referrer = "https://other.example/x",
                }
            );
        browser.Settle();
        TabPage first = browser.Active;
        Assert.Equal("Page B", first.Title);

        first.Duplicate();
        browser.Settle();

        Assert.NotSame(first, browser.Active);
        Assert.Equal("Page B", browser.Active.Title);
        NetworkRequest asked = browser.Network.LastPage!;
        Assert.Equal((B, led, "https://other.example/x"), (asked.Address, asked.Initiator, asked.Referrer));

        // The user typed this one.
        browser.Go(A);
        browser.Active.Duplicate();
        browser.Settle();
        Assert.Equal((A, null), (browser.Network.LastPage!.Address, browser.Network.LastPage.Initiator));

        // An address that gave no page is not opened anew in the user's name.
        browser.Go("https://nowhere.example/");
        Assert.False(browser.Active.CanDuplicate);
        int tabs = browser.Session.Tabs.Tabs.Count;
        browser.Active.Duplicate();
        Assert.Equal(tabs, browser.Session.Tabs.Tabs.Count);
    }

    [Fact]
    public void The_suggestions_lead_to_pages_tabs_and_a_search()
    {
        BrowserHarness browser = Start();
        browser.Go(A);
        browser.View.NewTab();
        browser.Go(C);
        browser.View.NewTab();
        AddressBar bar = browser.View.Address;

        bar.Box.SimulateTypedTextForTest("page");
        Assert.Equal("page", bar.List.Records[0].Title);
        Assert.Equal(["Page A", "Page C"], bar.List.Records.Skip(1).Select(record => record.Title).Order());
        Assert.All(bar.List.Records.Skip(1), record => Assert.Equal("Switch to tab", record.Trailing));
        int at = Enumerable.Range(0, 3).Single(i => bar.List.Records[i].Title == "Page A");
        for (int i = 0; i <= at; i++)
            Assert.True(bar.Box.KeyInterceptor!(Down));
        Assert.Equal(at, bar.List.SelectedIndex);
        bar.Box.RaiseSubmittedForTest();
        // The empty tab in which it was typed is not left behind.
        Assert.Equal(["Page A", "Page C"], Titles(browser.Settle()));
        Assert.Equal("Page A", browser.Active.Title);
        Assert.Equal(A, bar.Box.Text);

        bar.Box.SimulateTypedTextForTest("other.test/c?x");
        Assert.True(bar.Box.KeyInterceptor!(Up));
        Assert.Equal(("other.test/c?x", "Search with DuckDuckGo"), (Selected(bar).Title, Selected(bar).Detail));
        bar.Box.RaiseSubmittedForTest();
        browser.Settle();
        Assert.Contains("https://duckduckgo.com/?q=other.test%2Fc%3Fx", browser.Network.Asked);
    }

    [Fact]
    public void Every_setting_reaches_the_profile_and_what_follows_it()
    {
        BrowserHarness browser = Start();
        browser.Go(A);
        browser.View.NewTab();
        browser.Session.Show(InnerPage.Settings);
        SettingsPage page = browser.View.Settings;
        Assert.True(page.Visible);

        Flip(page.LastTabs);
        Flip(page.Asks);
        Flip(page.Scripts);
        Flip(page.DoNotTrack);
        Flip(page.Revocation);
        page.Search.SelectedIndex = (int)SearchEngine.Custom;
        page.SearchAddress.SimulateTypedTextForTest("https://find.example/?q=%s");
        page.Theme.SelectedIndex = (int)BrowserTheme.Dark;
        browser.Host.Picked = @"C:\Files";
        page.Folder.PerformClick();
        browser.Settle();

        SettingsValues now = browser.Profile.Settings.Values;
        Assert.Equal(
            new SettingsValues
            {
                OpensLastTabs = true,
                AsksWhereToSave = true,
                RunsScripts = false,
                SendsDoNotTrack = true,
                ChecksRevocation = false,
                Search = SearchEngine.Custom,
                SearchAddress = "https://find.example/?q=%s",
                Theme = BrowserTheme.Dark,
                DownloadFolder = @"C:\Files",
            },
            now
        );
        Assert.Equal(@"C:\Files", page.FolderRow.Description);
        Assert.False(browser.Session.PageOf(browser.Session.Tabs.Tabs[0]).View!.RunsScripts);
        Flip(page.ClearsOnExit);
        Assert.False(page.LastTabs.Enabled || page.LastTabs.IsOn);
        Flip(page.ClearsOnExit);
        Assert.True(page.LastTabs.Enabled && page.LastTabs.IsOn);

        Type(browser, "two words");
        Assert.Contains("https://find.example/?q=two%20words", browser.Network.Asked);
    }

    [Fact]
    public void Bookmarks_go_to_a_file_and_come_from_one()
    {
        BrowserHarness browser = Start();
        string file = Path.Combine(browser.Host.DownloadsFolder, "bookmarks.html");
        Assert.False(browser.View.BookmarkMenu()[1].IsEnabled);
        browser.Profile.Bookmarks.Add(A, "Mine");
        browser.Host.Picked = file;
        Choose(browser.View.BookmarkMenu(), "Export to a file...");
        browser.Until(() => browser.Host.Notes.Count == 1);
        Assert.Contains("Mine", File.ReadAllText(file), StringComparison.Ordinal);

        BrowserHarness other = Start();
        other.Host.Picked = file;
        Choose(other.View.BookmarkMenu(), "Import from a file...");
        other.Until(() => other.Host.Notes.Count == 1);
        Assert.Equal(["1 bookmark was added"], other.Host.Notes);
        Assert.Equal("Mine", ((Button)Assert.Single(other.View.Start.Tiles)).Text);
        other.Host.Picked = file + ".gone";
        Choose(other.View.BookmarkMenu(), "Import from a file...");
        other.Until(() => other.Host.Notes.Count == 2);
        Assert.Equal("The file could not be read. Nothing was added.", other.Host.Notes[1]);
    }

    [Fact]
    public void The_history_stands_below_its_days_and_loses_what_is_removed()
    {
        BrowserHarness browser = Start();
        browser.Go(A).Go(C);
        Assert.True(browser.Press('H', ctrl: true));
        RecordList rows = browser.View.History.Rows;
        Assert.Equal(["Today", "Page C", "Page A"], rows.Records.Select(row => row.Title));
        Assert.Equal([false, true, true], Enumerable.Range(0, 3).Select(rows.IsRow));

        rows.List.ItemActivatedForTest(0);
        Assert.Equal(InnerPage.History, browser.Active.Inner);
        browser.View.History.Search.SimulateTypedTextForTest("other");
        Assert.Equal(["Today", "Page C"], rows.Records.Select(row => row.Title));
        rows.List.ItemActivatedForTest(1);
        Assert.Equal(("Page C", InnerPage.None), (browser.Settle().Active.Title, browser.Active.Inner));
    }

    [Fact]
    public void A_download_can_be_cancelled_and_a_program_asks_before_it_runs()
    {
        BrowserHarness browser = Start();
        browser.Network.Answers["https://site.test/slow"] = () => Slow("https://site.test/slow", "slow.zip");
        browser.Go("https://site.test/slow");
        DownloadItem slow = Assert.Single(browser.Profile.Downloads.Items);
        Assert.Equal(1, browser.Profile.Downloads.RunningCount);
        Assert.True(browser.Press('J', ctrl: true));
        Choose(ItemMenu(browser.View.Downloads.Rows), "Cancel");
        browser.Until(() => slow.State == DownloadState.Cancelled);
        Assert.Empty(browser.Host.Notes);
        Assert.StartsWith("Cancelled", browser.View.Downloads.Rows.Records[0].Detail, StringComparison.Ordinal);
        browser.Until(() => Directory.GetFiles(browser.Host.DownloadsFolder).Length == 0);

        browser.Network.File("https://site.test/setup", "MZ", "setup.exe");
        browser.Go("https://site.test/setup");
        DownloadItem program = browser.Profile.Downloads.Items[0];
        browser.Until(() => program.State == DownloadState.Finished);
        Assert.True(browser.Press('J', ctrl: true));
        Choose(ItemMenu(browser.View.Downloads.Rows), "Open");
        Assert.Equal(["Run this file?"], browser.Host.Questions);
        Assert.Empty(browser.Host.OpenedFiles);
        browser.Host.Agrees = true;
        Choose(ItemMenu(browser.View.Downloads.Rows), "Open");
        Assert.Equal([program.Path], browser.Host.OpenedFiles);
    }

    [Fact]
    public void The_menu_leads_to_every_page_of_the_browser()
    {
        BrowserHarness browser = Start();
        browser.Go(A);
        foreach (
            InnerPage inner in (InnerPage[])[InnerPage.Bookmarks, InnerPage.History, InnerPage.Downloads, InnerPage.Settings]
        )
        {
            Choose(browser.View.MainMenu(), inner.ToString());
            Assert.Equal((inner, inner.ToString()), (browser.Active.Inner, Shown(browser).AutomationName));
        }
        Assert.True(browser.Press('1', ctrl: true));
        Choose(browser.View.MainMenu(), "Find in page");
        Assert.True(browser.Active.View!.IsFindBarOpen);
        Choose(browser.View.MainMenu(), "Zoom in");
        Choose(browser.View.MainMenu(), $"Reset zoom ({Math.Round(browser.Active.View!.Zoom * 100)} %)");
        Assert.Equal(1, browser.Active.View!.Zoom);
        Choose(browser.View.MainMenu(), $"About Darkraise Browser {SettingsPage.Version}");
        Assert.Contains("Darkraise Browser", Assert.Single(browser.Host.Told), StringComparison.Ordinal);
        browser.Active.View!.CloseFindBar();
        Assert.False(browser.View.MainMenu().Single(item => item.Text == "Reopen closed tab").IsEnabled);
    }

    private static PageSites Shop()
    {
        var sites = new PageSites();
        sites.Serve(
            "shop.example",
            ask =>
                ask.Target switch
                {
                    "/login" => PageSites.Reply(200, "<title>in</title>", Html, "Set-Cookie: user=ada; Max-Age=3600; Secure"),
                    "/" => PageSites.Reply(
                        200,
                        $"<title>Hello {ask.Header("Cookie") ?? "nobody"}</title>",
                        Html,
                        "Cache-Control: max-age=3600"
                    ),
                    "/count" or "/counted" => PageSites.Reply(
                        200,
                        "<title></title><script>for (const kept of [localStorage, sessionStorage]) {"
                            + "kept.n ??= 0; if (!location.pathname.endsWith('ed')) kept.n = +kept.n + 1; }"
                            + "document.title = localStorage.n + ' ' + sessionStorage.n</script>",
                        Html
                    ),
                    _ => PageSites.Reply(404),
                },
            tls: true
        );
        return sites;
    }

    private static void Visit(BrowserHarness browser, string address, string title)
    {
        browser.Session.GoTo(address);
        browser.Until(() => browser.Active.Tab.State == TabState.Loaded && browser.Active.Title == title);
    }

    private static Button ClearButton(BrowserHarness browser)
    {
        browser.Session.Show(InnerPage.History);
        return Assert.Single(
            All(browser.View.History).OfType<Button>(),
            button => button.Text.StartsWith("Clear", StringComparison.Ordinal)
        );
    }

    private static NetworkResponse Slow(string address, string name) =>
        new(address, 200, new EndlessBody())
        {
            MediaType = "application/octet-stream",
            Headers = [new NetworkHeader("Content-Disposition", $"attachment; filename=\"{name}\"")],
        };

    private static List<MenuItem> ItemMenu(RecordList rows) => rows.List.ItemContextMenu!(0)!.Items;

    private static void Choose(IReadOnlyList<MenuItem> menu, string text)
    {
        MenuItem item = Assert.Single(menu, item => item.Text == text);
        Assert.True(item.IsEnabled);
        item.Command!.Execute(null);
    }

    private static Darkraise.Browser.Views.Record Selected(AddressBar bar) => bar.List.Records[bar.List.SelectedIndex];

    private static void Flip(ToggleSwitch toggle) => toggle.IsOn = !toggle.IsOn;

    private static string[] Titles(BrowserHarness browser) => [.. browser.View.Tabs.Strip.Tabs.Select(tab => tab.Header)];

    private static Control Shown(BrowserHarness browser) =>
        browser.View.Area.Children.Single(child =>
            child.Visible && child != browser.View.Area.Progress && child.IsHitTestVisible
        );

    private static void Type(BrowserHarness browser, string text)
    {
        browser.View.Address.Box.SimulateTypedTextForTest(text);
        browser.View.Address.Box.RaiseSubmittedForTest();
        browser.Settle();
    }

    private static void Click(BrowserHarness browser, MouseButton button = MouseButton.Left)
    {
        var view = browser.Active.View!;
        view.OnMouseMove(10, 10);
        view.OnMouseDown(button, 10, 10);
        view.OnMouseUp(button, 10, 10);
        browser.Settle();
    }

    private static IEnumerable<Control> All(ContainerControl control) =>
        control.Children.SelectMany(child => (child is ContainerControl inner ? All(inner) : []).Prepend(child));

    // Some bytes, and then nothing until the reader gives up.
    private sealed class EndlessBody : MemoryStream
    {
        private bool _hasRead;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_hasRead)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            _hasRead = true;
            return Encoding.ASCII.GetBytes("some", buffer.Span);
        }
    }
}
