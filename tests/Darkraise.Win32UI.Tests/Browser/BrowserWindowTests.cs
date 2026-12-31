using Darkraise.Browser.Model;
using Darkraise.Browser.Views;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Browser;

// Who has the focus and the keys of the window, and what a page can do with a tab that the user has.
[Collection("ThemeManager")]
public sealed class BrowserWindowTests : IDisposable
{
    private const string A = "https://site.test/a";
    private const string B = "https://site.test/b";
    private const string C = "https://other.test/c";
    private const int Left = 0x25;
    private const int Home = 0x24;
    private const int Down = 0x28;
    private const int Escape = 0x1B;
    private const int F11 = 0x7A;

    private readonly BrowserHarness _browser;

    public BrowserWindowTests()
    {
        ThemeManager.Initialize();
        _browser = new BrowserHarness();
        _browser.Network.Page(A, "<title>Page A</title><a href=/b style='display:block;width:200px;height:40px'>b</a>");
        _browser.Network.Page(B, "<title>Page B</title><p>B");
        _browser.Network.Page(C, "<title>Page C</title><p>C");
    }

    public void Dispose()
    {
        _browser.Dispose();
        Directory.Delete(_browser.Host.DownloadsFolder, recursive: true);
    }

    private BrowserView View => _browser.View;

    private Control? Focused => _browser.Window.FocusedControl;

    private void Type(string text)
    {
        View.Address.Box.SimulateTypedTextForTest(text);
        View.Address.Box.RaiseSubmittedForTest();
        _browser.Settle();
    }

    private void Click(MouseButton button = MouseButton.Left)
    {
        var view = _browser.Active.View!;
        view.OnMouseMove(10, 10);
        view.OnMouseDown(button, 10, 10);
        view.OnMouseUp(button, 10, 10);
        _browser.Settle();
    }

    private void AssertFocused(Control expected)
    {
        Assert.Same(expected, Focused);
        for (Control? control = expected; control is not null; control = control.Parent)
            Assert.True(control.Visible);
    }

    [Fact]
    public void The_focus_goes_to_what_the_window_shows()
    {
        _browser.Settle();
        AssertFocused(View.Address.Box);
        Type("site.test/a");
        AssertFocused(_browser.Active.View!);

        _browser.Network.Failure(B, NetworkFailure.ConnectionLost);
        Click();
        AssertFocused(View.Error.Buttons[0]);
        _browser.Network.Failure(B, NetworkFailure.TimedOut);
        ((Button)View.Error.Buttons[0]).PerformClick();
        _browser.Settle();
        AssertFocused(View.Error.Buttons[0]);
        _browser.Network.Page(B, "<title>Page B</title>");
        ((Button)View.Error.Buttons[0]).PerformClick();
        _browser.Settle();
        AssertFocused(_browser.Active.View!);

        Assert.True(_browser.Press(Home, alt: true));
        _browser.Settle();
        AssertFocused(View.Address.Box);
        Assert.True(_browser.Press(Left, alt: true));
        _browser.Settle();
        AssertFocused(_browser.Active.View!);
    }

    [Fact]
    public void Only_a_tab_for_typing_opens_in_the_address_bar()
    {
        _browser.Go(A);
        Assert.True(_browser.Press('H', ctrl: true));
        _browser.Settle();
        AssertFocused(View.History.Search);
        Assert.True(_browser.Press('T', ctrl: true));
        _browser.Settle();
        AssertFocused(View.Address.Box);
        View.Drop([C]);
        _browser.Settle();
        AssertFocused(_browser.Active.View!);

        _browser.Session.Tabs.Close(_browser.Active.Tab);
        _browser.Settle();
        AssertFocused(View.History.Search);
        Assert.True(_browser.Press('T', ctrl: true, shift: true));
        _browser.Settle();
        Assert.Equal("Page C", _browser.Active.Title);
        AssertFocused(_browser.Active.View!);
    }

    [Fact]
    public void The_address_bar_keeps_the_user_who_types_in_it()
    {
        _browser.Session.GoTo(A);
        _browser.Press('L', ctrl: true);
        View.Address.Box.SimulateTypedTextForTest("oth");
        _browser.Settle();
        Assert.Equal("Page A", _browser.Active.Title);
        AssertFocused(View.Address.Box);
        Assert.Equal("oth", View.Address.Box.Text);

        // A question that was answered leaves no focus on its hidden button.
        _browser.Network.Page(B, "<title>Page B</title><script>location.href='/f'</script>");
        _browser.Network.File("https://site.test/f", "x", "x.zip");
        _browser.Go(B);
        _browser.Window.SetFocus(View.No);
        View.No.PerformClick();
        _browser.Settle();
        AssertFocused(_browser.Active.View!);
    }

    [Fact]
    public void An_open_menu_has_the_keys_first()
    {
        _browser.Go(A);
        using var popover = new Popover
        {
            Target = View.MenuButton,
            HwndFreeOpenForTest = true,
            Content = new Label(),
        };
        _browser.Window.InputRouter!.PushOverlay(popover);
        Assert.False(_browser.Press(Escape));
        Assert.False(_browser.Press('T', ctrl: true));
        Assert.Single(_browser.Session.Tabs.Tabs);
        _browser.Window.InputRouter.PopOverlay(popover);
        Assert.True(_browser.Press('T', ctrl: true));

        // The list below the address bar is its own.
        View.Address.Box.SimulateTypedTextForTest("page");
        Assert.True(View.Address.Suggestions.IsOpen);
        Assert.True(_browser.Press('T', ctrl: true));
    }

    [Fact]
    public void Full_screen_shows_the_address_bar_while_it_is_needed()
    {
        _browser.Go(A);
        Control toolbar = View.Address.Parent!;
        Assert.True(_browser.Press(F11));
        _browser.Settle();
        Assert.False(toolbar.Visible);
        AssertFocused(_browser.Active.View!);

        Assert.True(_browser.Press('L', ctrl: true));
        _browser.Settle();
        Assert.True(toolbar.Visible);
        AssertFocused(View.Address.Box);
        Type("site.test/b");
        Assert.Equal(("Page B", false), (_browser.Active.Title, toolbar.Visible));

        Assert.True(_browser.Press('T', ctrl: true));
        _browser.Settle();
        Assert.True(toolbar.Visible);
        Assert.True(_browser.Press(F11));
        Assert.True(toolbar.Visible);
    }

    [Fact]
    public void A_long_address_is_whole_in_the_bar_and_goes_where_it_goes()
    {
        string address = $"https://site.test/?q={new string('x', 3000)}end";
        _browser.Network.Page(address, "<title>Long</title>");
        _browser.Go(address);
        Assert.Equal(address, View.Address.Box.Text);
        int asked = _browser.Network.Asked.Count(it => it == address);
        View.Address.Box.RaiseSubmittedForTest();
        _browser.Settle();
        Assert.Equal((asked + 1, 1), (_browser.Network.Asked.Count(it => it == address), _browser.Active.View!.History.Count));
        Assert.True(View.Tabs.Strip.Tabs[0].Tooltip!.Length < 1000);
    }

    [Fact]
    public void Enter_in_an_empty_bar_brings_the_address_back()
    {
        _browser.Go(A);
        View.Address.Enter(_browser.Window);
        View.Address.Box.SimulateTypedTextForTest("");
        View.Address.Box.RaiseSubmittedForTest();
        _browser.Settle();
        Assert.Equal((A, null), (View.Address.Box.Text, _browser.Active.Tab.Draft));
        AssertFocused(View.Address.Box);
    }

    [Fact]
    public void A_file_of_another_computer_is_neither_opened_nor_searched_for()
    {
        Type(@"\\server\share\report.html");
        View.Drop([@"\\server\share\report.html"]);
        View.Drop(["two words"]);
        _browser.Settle();
        Assert.Empty(_browser.Network.Asked);
        Assert.Equal(
            [
                "Files on other computers cannot be opened",
                "Files on other computers cannot be opened",
                "\"two words\" is neither a file nor an address",
            ],
            _browser.Host.Notes
        );
    }

    [Fact]
    public void The_list_of_back_leads_out_of_the_browsers_own_pages()
    {
        _browser.Go(A).Go(B);
        _browser.Active.Inner = InnerPage.Settings;
        Assert.Equal(["Page B", "Page A"], View.Entries(forward: false).Select(item => item.Text));
        Assert.Empty(View.Entries(forward: true));
        View.Entries(forward: false)[1].Command!.Execute(null);
        Assert.Equal(("Page A", InnerPage.None), (_browser.Settle().Active.Title, _browser.Active.Inner));

        _browser.Active.ShowStart();
        Assert.Equal(["Page A"], View.Entries(forward: false).Select(item => item.Text));
        View.Entries(forward: false)[0].Command!.Execute(null);
        Assert.Equal("Page A", _browser.Settle().Active.Title);
        _browser.Active.Forward();
        _browser.Settle().Active.ShowStart();
        View.Entries(forward: false)[1].Command!.Execute(null);
        Assert.Equal("Page A", _browser.Settle().Active.Title);

        // It is filled when it opens, and what a page does later leaves it alone.
        ContextMenu menu = View.ForwardButton.ContextMenu!;
        menu.ShowAtControl(View.ForwardButton);
        MenuItem item = Assert.Single(menu.Items);
        _browser.Go(C);
        Assert.Same(item, Assert.Single(menu.Items));
    }

    [Fact]
    public void Back_from_the_start_page_gives_up_the_load()
    {
        _browser.Go(A);
        _browser.Active.ShowStart();
        _browser.Session.GoTo(C);
        Assert.Equal(TabState.Loading, _browser.Active.Tab.State);
        Assert.True(_browser.Active.Back());
        Assert.Equal("Page A", _browser.Settle().Active.Title);
        Assert.False(_browser.Active.View!.IsLoading);
        Assert.Single(_browser.Active.View.History);
    }

    [Fact]
    public void Back_passes_over_the_address_that_nothing_answered()
    {
        _browser.Go(A);
        _browser.Network.Failure("https://old.test/", NetworkFailure.ConnectionFailed);
        _browser.Network.Page("http://old.test/", "<title>Old</title>");
        _browser.Go("old.test");
        Assert.Equal("Old", _browser.Active.Title);
        Assert.True(_browser.Active.Back());
        Assert.Equal(("Page A", TabState.Loaded), (_browser.Settle().Active.Title, _browser.Active.Tab.State));
    }

    [Fact]
    public void Coming_online_loads_and_leaves_what_the_user_types()
    {
        _browser.Network.Failure("https://site.test/", NetworkFailure.Offline);
        _browser.Go("site.test");
        View.Address.Box.SimulateTypedTextForTest("my words");
        _browser.Network.Failure("https://site.test/", NetworkFailure.ConnectionFailed);
        _browser.Network.Page("http://site.test/", "<title>Back</title>");
        _browser.Active.Inner = InnerPage.Settings;
        _browser.Host.ComeOnline();
        _browser.Settle();
        Assert.Equal(("Back", InnerPage.Settings), (_browser.Active.Tab.Title, _browser.Active.Inner));
        Assert.Equal("my words", View.Address.Box.Text);
    }

    [Fact]
    public void A_page_below_the_start_page_does_not_take_the_tab_back()
    {
        _browser.Network.Page(
            A,
            "<title>Page A</title><script>setInterval(() => { alert('here'); location = '/b'; }, 1000);"
                + "setInterval(() => { document.title = 'Mine'; location = 'mailto:x@site.test'; }, 700)</script>"
        );
        _browser.Go(A);
        _browser.Active.ShowStart();
        _browser.RunPages(5000);
        Assert.Equal((TabState.Empty, "New tab"), (_browser.Active.Tab.State, _browser.Active.Title));
        Assert.False(View.QuestionBar.Visible);
        Assert.DoesNotContain(B, _browser.Network.Asked);

        // Where the user goes from there it does not stop.
        _browser.Go(C);
        Assert.Equal("Page C", _browser.Active.Title);
    }

    [Fact]
    public void A_page_that_goes_on_by_itself_has_one_place_in_the_history()
    {
        _browser.Go(C);
        _browser.Network.Page(A, "<title>Page A</title><script>setTimeout(() => location = '/b', 100)</script>");
        _browser.Go(A);
        Assert.Equal(["Page A", "Page C"], _browser.Profile.History.Items.Select(visit => visit.Title));
        _browser.RunPages(200);
        Assert.Equal("Page B", _browser.Active.Title);
        Assert.Equal(["Page B", "Page C"], _browser.Profile.History.Items.Select(visit => visit.Title));
        _browser.Go(C);
        Assert.Equal(3, _browser.Profile.History.Items.Count);
    }

    [Fact]
    public void The_history_page_keeps_its_choice_and_takes_its_time()
    {
        _browser.Go(A).Go(B);
        _browser.Press('H', ctrl: true);
        _browser.Wait();
        RecordList rows = View.History.Rows;
        rows.SelectedIndex = 2;
        Assert.Equal("Page A", rows.Records[2].Title);

        _browser.Profile.History.Add("https://site.test/1", "One");
        Assert.Equal(("Page A", 3), (rows.Records[rows.SelectedIndex].Title, rows.SelectedIndex));
        for (int i = 2; i < 100; i++)
            _browser.Profile.History.Add($"https://site.test/{i}", $"No {i}");
        _browser.Settle();
        Assert.Equal(4, rows.Records.Count);
        _browser.Wait();
        Assert.Equal((102, "Page A"), (rows.Records.Count, rows.Records[rows.SelectedIndex].Title));

        _browser.Profile.History.Remove(_browser.Profile.History.Items.Single(visit => visit.Title == "Page A"));
        _browser.Wait();
        Assert.Equal(-1, rows.SelectedIndex);
    }

    [Fact]
    public void A_file_that_a_page_makes_is_a_download_like_any_other()
    {
        _browser.Network.Page(
            A,
            "<title>Page A</title><a id=l download=a.txt href='data:text/plain,made' style='display:block;height:40px'>s</a>"
                + "<script>let on = false; const l = document.getElementById('l');"
                + "document.onkeydown = () => l.click()</script>"
        );
        _browser.Go(A);
        Click();
        DownloadItem item = Assert.Single(_browser.Profile.Downloads.Items);
        _browser.Until(() => item.State != DownloadState.Running);
        Assert.Equal((DownloadState.Finished, "made"), (item.State, File.ReadAllText(item.Path)));
        Assert.Equal(A, Assert.Single(_browser.Files.Marks).Address);
        Assert.Equal(("Page A", TabState.Loaded), (_browser.Active.Title, _browser.Active.Tab.State));
    }

    [Fact]
    public void Only_the_page_that_is_seen_speaks_to_the_user()
    {
        _browser.Network.Page(A, "<title>Page A</title><script>alert('first'); setInterval(() => alert('again'), 1000)</script>");
        TabPage page = _browser.Go(A).Active;
        Assert.Equal(["first"], _browser.HostOf(page).Alerts);
        _browser.Press('T', ctrl: true);
        _browser.RunPages(1000);
        Assert.Single(_browser.HostOf(page).Alerts);
        _browser.Press('1', ctrl: true);
        _browser.RunPages(1000);
        Assert.Equal(["first", "again"], _browser.HostOf(page).Alerts);
        page.Inner = InnerPage.Settings;
        _browser.RunPages(1000);
        Assert.Equal(2, _browser.HostOf(page).Alerts.Count);
    }

    [Fact]
    public void What_the_disk_keeps_is_not_called_cleared()
    {
        _browser.Go(A).BreakOff();
        _browser.Files.WriteFailure = _browser.Files.DeleteFailure = new IOException("held");
        _browser.Host.Agrees = true;
        Button clear = Buttons(View.History).Single(button => button.Text == "Clear browsing data...");
        clear.PerformClick();
        _browser.Until(() => _browser.Host.Notes.Count > 0);
        Assert.Contains(_browser.Host.Notes, note => note.StartsWith("Some browsing data", StringComparison.Ordinal));
        Assert.DoesNotContain("Browsing data was cleared", _browser.Host.Notes);
        _browser.Files.WriteFailure = _browser.Files.DeleteFailure = null;
    }

    private static IEnumerable<Button> Buttons(ContainerControl control) =>
        control.Children.SelectMany(child =>
            child is Button button ? [button]
            : child is ContainerControl inner ? Buttons(inner)
            : []
        );

    [Fact]
    public void Another_question_starts_the_time_again()
    {
        _browser.Network.Page(A, "<title>Page A</title><a href='mailto:x@site.test' style='display:block;height:40px'>m</a>");
        _browser.Go(A);
        Click();
        Click();
        _browser.Wait();
        View.Yes.PerformClick();
        Assert.Single(_browser.Host.Opened);
        Assert.True(View.QuestionBar.Visible);
        View.Yes.PerformClick();
        Assert.Single(_browser.Host.Opened);
        _browser.Wait();
        View.Yes.PerformClick();
        Assert.Equal(2, _browser.Host.Opened.Count);

        // It waits below a page of the browser, and starts again there.
        Click();
        _browser.Wait();
        _browser.Active.Inner = InnerPage.Settings;
        Assert.False(View.QuestionBar.Visible);
        _browser.Active.Inner = InnerPage.None;
        View.Yes.PerformClick();
        Assert.Equal(2, _browser.Host.Opened.Count);
        Assert.True(View.QuestionBar.Visible);
    }

    [Fact]
    public void A_page_below_the_start_page_says_nothing_while_the_next_one_loads()
    {
        _browser.Go(A);
        TabPage page = _browser.Active;
        page.ShowStart();
        Assert.Null(page.View!.MessageCaption!());
        page.Go("https://elsewhere.test/");
        Assert.Equal((TabState.Loading, true), (page.Tab.State, page.Tab.CoversPage));
        Assert.Null(page.View!.MessageCaption!());
    }

    [Fact]
    public void A_screen_reader_hears_the_suggestion_chosen_and_the_page_that_speaks()
    {
        _browser.Go(A);
        Assert.Equal("Message from site.test", _browser.Active.View!.MessageCaption!());
        _browser.Press('T', ctrl: true);
        _browser.Settle();
        Assert.Equal("Search or enter an address", View.Address.Mark.AutomationName);
        View.Address.Box.SimulateTypedTextForTest("page");

        Func<bool> listening = AutomationEvents.ClientsAreListening;
        List<string> heard = [];
        AutomationEvents.Announced = (_, text) => heard.Add(text);
        AutomationEvents.ClientsAreListening = () => true;
        try
        {
            View.Address.Box.KeyInterceptor!(Down);
            View.Address.Box.KeyInterceptor!(Down);
            View.Address.Box.KeyInterceptor!(Down);
        }
        finally
        {
            AutomationEvents.ClientsAreListening = listening;
            AutomationEvents.Announced = null;
        }
        Assert.Equal(["page, Search with DuckDuckGo", "Page A, https://site.test/a, Switch to tab", "page"], heard);
    }
}
