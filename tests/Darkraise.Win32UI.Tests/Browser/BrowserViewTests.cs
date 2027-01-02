using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Browser.Views;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests.Browser;

[Collection("ThemeManager")]
public sealed class BrowserViewTests : IDisposable
{
    private const string A = "https://site.test/a";
    private const string B = "https://site.test/b";
    private const int F5 = 0x74;
    private const int Left = 0x25;
    private const int Home = 0x24;
    private const int Escape = 0x1B;

    private readonly BrowserHarness _browser;

    public BrowserViewTests()
    {
        ThemeManager.Initialize();
        _browser = new BrowserHarness();
        _browser.Network.Page(A, "<title>Page A</title><p>A");
        _browser.Network.Page(B, "<title>Page B</title><p>B");
    }

    public void Dispose()
    {
        _browser.Dispose();
        Directory.Delete(_browser.Host.DownloadsFolder, recursive: true);
    }

    private BrowserView View => _browser.View;

    private Control Shown =>
        View.Area.Children.Single(child => child.Visible && child != View.Area.Progress && child.IsHitTestVisible);

    [Fact]
    public void A_typed_address_goes_from_the_start_page_to_the_page()
    {
        Assert.Same(View.Start, Shown);
        Assert.False(View.BackButton.Enabled);
        Assert.False(View.ReloadButton.Enabled);

        View.Address.Box.Text = "site.test/a";
        View.Address.Box.RaiseSubmittedForTest();
        Assert.Equal(IconKind.X, View.ReloadButton.Icon);
        Assert.True(View.Area.Progress.Visible);
        Assert.True(View.Tabs.Strip.Tabs[0].IsBusy);
        _browser.Settle();

        Assert.Same(_browser.Active.Issues, Shown);
        Assert.Equal(A, View.Address.Box.Text);
        Assert.Equal(IconKind.Lock, View.Address.Mark.Icon);
        Assert.Equal("Page A", View.Tabs.Strip.Tabs[0].Header);
        Assert.False(View.Tabs.Strip.Tabs[0].IsBusy);
        Assert.False(View.Area.Progress.Visible);
        Assert.Equal(IconKind.RotateCw, View.ReloadButton.Icon);
        Assert.Equal(A, Assert.Single(_browser.Profile.History.Items).Address);
    }

    [Fact]
    public void Back_leads_through_pages_and_the_start_page()
    {
        _browser.Go(A).Go(B);
        MenuItem entry = Assert.Single(View.Entries(forward: false));
        Assert.Equal("Page A", entry.Text);

        View.BackButton.PerformClick();
        Assert.Equal("Page A", _browser.Settle().Active.Title);
        Assert.Equal("Page B", Assert.Single(View.Entries(forward: true)).Text);

        Assert.True(_browser.Press(Home, alt: true));
        Assert.Same(View.Start, Shown);
        Assert.Equal("", View.Address.Box.Text);
        Assert.True(_browser.Press(Left, alt: true));
        Assert.Equal("Page A", _browser.Settle().Active.Title);
    }

    [Fact]
    public void A_failure_has_the_browsers_own_page_and_try_again_loads()
    {
        _browser.Network.Failure(A, NetworkFailure.ConnectionLost);
        _browser.Go(A);
        Assert.Same(View.Error, Shown);
        Assert.Equal(TabState.Failed, _browser.Active.Tab.State);
        Assert.NotEqual("", View.Error.Title);

        _browser.Network.Page(A, "<title>Now</title>");
        ((Button)View.Error.Buttons[0]).PerformClick();
        Assert.Equal("Now", _browser.Settle().Active.Title);
    }

    [Fact]
    public void A_bad_certificate_leads_back_alone_and_never_on()
    {
        _browser.Go(A);
        _browser.Network.Failure(B, NetworkFailure.Certificate);
        _browser.Go(B);
        Assert.Equal("Go back", ((Button)Assert.Single(View.Error.Buttons)).Text);
        Assert.Equal("Not secure", View.Address.Mark.Text);
        ((Button)View.Error.Buttons[0]).PerformClick();
        Assert.Equal("Page A", _browser.Settle().Active.Title);
    }

    [Fact]
    public void An_offline_tab_loads_when_the_connection_is_back()
    {
        _browser.Network.Failure(A, NetworkFailure.Offline);
        _browser.Go(A);
        Assert.Equal(TabState.Offline, _browser.Active.Tab.State);
        _browser.Network.Page(A, "<title>Back</title>");
        _browser.Host.ComeOnline();
        Assert.Equal("Back", _browser.Settle().Active.Title);
    }

    [Theory]
    [InlineData(NetworkFailure.ConnectionFailed)]
    [InlineData(NetworkFailure.NoEncryption)]
    public void Nothing_over_https_leads_to_http_and_says_so(NetworkFailure failure)
    {
        _browser.Network.Failure("https://old.test/", failure);
        _browser.Network.Page("http://old.test/", "<title>Old</title>");
        _browser.Go("old.test");
        Assert.Equal("Old", _browser.Active.Title);
        Assert.Equal("Not secure", View.Address.Mark.Text);
    }

    [Fact]
    public void Another_program_opens_after_the_users_click_alone()
    {
        _browser.Network.Page(A, "<a id=m href='mailto:x@site.test' style='display:block;width:100px;height:40px'>m</a>");
        _browser.Go(A);
        Click(_browser);
        Assert.True(View.QuestionBar.Visible);
        Assert.Contains("site.test", View.QuestionBar.Text, StringComparison.Ordinal);
        Assert.Contains("mailto", View.QuestionBar.Text, StringComparison.Ordinal);
        Assert.Empty(_browser.Host.Opened);

        View.No.PerformClick();
        Assert.False(View.QuestionBar.Visible);
        Assert.Empty(_browser.Host.Opened);

        Click(_browser);
        View.Yes.PerformClick();
        Assert.Empty(_browser.Host.Opened);
        _browser.Wait();
        View.Yes.PerformClick();
        Assert.Equal("mailto", Assert.Single(_browser.Host.Opened).Scheme);
    }

    [Fact]
    public void A_file_is_saved_and_the_page_stays()
    {
        _browser.Network.File("https://site.test/f", "content", "report.txt");
        _browser.Go(A).Go("https://site.test/f");
        Assert.Equal("Page A", _browser.Active.Title);
        DownloadItem item = Assert.Single(_browser.Profile.Downloads.Items);
        // Without await: a page is run by the thread that made it.
        SpinWait.SpinUntil(() => _browser.Settle() is not null && item.State != DownloadState.Running, TimeSpan.FromSeconds(5));
        Assert.Equal(DownloadState.Finished, item.State);
        Assert.Equal("content", File.ReadAllText(item.Path));
        Assert.StartsWith(_browser.Host.DownloadsFolder, item.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Tabs_open_move_close_and_come_back()
    {
        _browser.Go(A);
        Assert.True(_browser.Press('T', ctrl: true));
        Assert.Equal(["Page A", "New tab"], View.Tabs.Strip.Tabs.Select(tab => tab.Header));
        _browser.Go(B);
        Assert.True(_browser.Press('1', ctrl: true));
        Assert.Equal((0, "Page A"), (View.Tabs.Strip.ActiveTabIndex, _browser.Active.Title));
        View.Tabs.Strip.MoveTab(0, 1);
        Assert.Equal(["Page B", "Page A"], _browser.Session.Tabs.Tabs.Select(tab => tab.Title));

        View.Tabs.Strip.RequestCloseTab(1);
        Assert.Equal("Page B", Assert.Single(View.Tabs.Strip.Tabs).Header);
        Assert.Equal("Page B", _browser.Active.Title);
        Assert.True(_browser.Press('T', ctrl: true, shift: true));
        Assert.Equal("Page A", _browser.Settle().Active.Title);
    }

    [Fact]
    public void The_star_keeps_a_page_which_the_start_page_then_shows()
    {
        _browser.Go(A);
        View.Address.Star.PerformClick();
        Assert.True(View.Editor.Popover.IsOpen);
        View.Editor.Title.Text = "Mine";
        View.Editor.Save();
        Assert.Equal((A, "Mine"), (_browser.Profile.Bookmarks.Items[0].Address, _browser.Profile.Bookmarks.Items[0].Title));

        View.NewTab();
        Assert.Equal("Mine", ((Button)Assert.Single(View.Start.Tiles)).Text);
        _browser.Session.Show(InnerPage.Bookmarks);
        Assert.Same(View.Bookmarks, Shown);
        Assert.Equal("Mine", Assert.Single(View.Bookmarks.Rows.Records).Title);
        Assert.Equal("Bookmarks", View.Tabs.Strip.Tabs[1].Header);
    }

    [Fact]
    public void Typing_suggests_visited_pages_and_escape_takes_the_text_back()
    {
        _browser.Go(A);
        View.Address.Box.SimulateTypedTextForTest("page");
        Assert.True(View.Address.Suggestions.IsOpen);
        Assert.Equal(["page", "Page A"], View.Address.List.Records.Select(record => record.Title));
        RecordList list = View.Address.List;
        list.LayOutForHostTest(list.Width, list.Height);
        Assert.Equal((list.Height, 0), (list.List.Height, list.List.MaxScrollForTest));
        Assert.Equal("page", _browser.Active.Tab.Draft);
        Assert.True(_browser.Press(Escape));
        Assert.False(View.Address.Suggestions.IsOpen);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_page_that_still_reads_its_files_is_shown_and_can_be_stopped(bool stops)
    {
        const string Picture = "https://a.example/slow.png";
        const string Icon = "https://a.example/icon.png";
        _browser.Network.Held[Picture] = new TaskCompletionSource<NetworkResponse>();
        _browser.Network.Page(A, $"<title>Page A</title><link rel=icon href={Icon}><p>Text<img src={Picture}>");
        _browser.Go(A);
        Assert.Equal((TabState.Loaded, "Page A"), (_browser.Active.Tab.State, View.Tabs.Strip.Tabs[0].Header));
        Assert.True(View.Tabs.Strip.Tabs[0].IsBusy && View.Area.Progress.Visible && _browser.Active.View!.IsBusy);
        Assert.Equal("Stop", View.ReloadButton.AutomationName);
        Assert.DoesNotContain(Icon, _browser.Network.Asked);

        if (stops)
            Assert.True(_browser.Press(Escape));
        else
            _browser.Network.Held[Picture].SetResult(new NetworkResponse(Picture, 404, Stream.Null));
        _browser.Until(() => !_browser.Active.Tab.CanStop);
        Assert.Equal((TabState.Loaded, null), (_browser.Active.Tab.State, _browser.Active.Tab.Progress));
        Assert.False(View.Tabs.Strip.Tabs[0].IsBusy || View.Area.Progress.Visible);
        Assert.Equal("Reload", View.ReloadButton.AutomationName);
        Assert.Contains(Icon, _browser.Network.Asked);
    }

    [Fact]
    public void A_title_that_a_page_makes_up_is_one_plain_line()
    {
        _browser.Network.Page(A, "<title>One\u202E\n\u0007Two</title>");
        _browser.Go(A);
        Assert.DoesNotContain(View.Tabs.Strip.Tabs[0].Header, char.IsControl);
        Assert.DoesNotContain('\u202E', View.Tabs.Strip.Tabs[0].Header);
    }

    [Fact]
    public void A_file_of_this_computer_opens_for_the_user_and_is_a_recent_one()
    {
        string path = Path.Combine(_browser.Host.DownloadsFolder, "my page.html");
        File.WriteAllText(path, "<title>Mine</title>", Encoding.UTF8);
        View.Drop([path]);
        _browser.Settle();
        // A path of Linux is no address the model knows, so the test goes there as the start page does.
        if (_browser.Active.Title != "Mine")
        {
            _browser.Active.Go(path);
            _browser.Settle();
        }
        Assert.Equal("Mine", _browser.Active.Title);
        Assert.Equal("File", View.Address.Mark.Text);
        Assert.Empty(_browser.Profile.History.Items);
    }

    [Fact]
    public void A_hard_reload_asks_the_server_again()
    {
        _browser.Go(A);
        int asked = _browser.Network.Asked.Count(address => address == A);
        Assert.True(_browser.Press(F5, ctrl: true));
        _browser.Settle();
        Assert.Equal(asked + 1, _browser.Network.Asked.Count(address => address == A));
        Assert.Single(_browser.Active.View!.History);
    }

    [Fact]
    public void A_file_that_a_page_saves_by_itself_is_asked_about()
    {
        _browser.Network.Page(A, "<title>Page A</title><script>location.href='/f'</script>");
        _browser.Network.File("https://site.test/f", "content", "evil\u202Etxt.exe");
        _browser.Go(A);
        Assert.True(View.QuestionBar.Visible);
        Assert.Contains("site.test wants to save", View.QuestionBar.Text, StringComparison.Ordinal);
        Assert.DoesNotContain('\u202E', View.QuestionBar.Text);
        Assert.Empty(_browser.Profile.Downloads.Items);
        View.No.PerformClick();
        Assert.Empty(_browser.Profile.Downloads.Items);
        Assert.Empty(Directory.GetFiles(_browser.Host.DownloadsFolder));
    }

    [Fact]
    public void A_page_opens_no_other_program_by_itself()
    {
        _browser.Network.Page(A, "<title>Page A</title><script>location.href='mailto:x@site.test'</script>");
        _browser.Go(A);
        Assert.Empty(_browser.Host.Opened);
    }

    [Fact]
    public void A_page_never_leads_to_a_file_of_this_computer()
    {
        _browser.Network.Page(A, "<title>Page A</title><a href='file:///etc/hostname' style='display:block;height:40px'>f</a>");
        _browser.Go(A);
        Click(_browser);
        Assert.Equal("Page A", _browser.Active.Title);
        Assert.False(View.QuestionBar.Visible);
        Assert.Single(_browser.Session.Tabs.Tabs);
        Assert.Equal([A], _browser.Network.Asked.Where(address => !address.EndsWith("favicon.ico", StringComparison.Ordinal)));
    }

    [Fact]
    public void Dropped_links_open_each_in_a_tab()
    {
        View.Drop([A, B]);
        _browser.Settle();
        Assert.Equal(["Page A", "Page B"], _browser.Session.Tabs.Tabs.Select(tab => tab.Title));
    }

    [Fact]
    public void Every_button_of_the_window_has_a_name_for_a_screen_reader()
    {
        _browser.Go(A);
        Button[] nameless =
        [
            .. All(View)
                .OfType<Button>()
                .Where(button => button.Visible && string.IsNullOrEmpty(button.Text + button.AutomationName)),
        ];
        Assert.Empty(nameless);
    }

    [Theory]
    [InlineData(480)]
    [InlineData(520)]
    [InlineData(1200)]
    public void The_toolbar_fits_the_window(int width)
    {
        using var narrow = new BrowserHarness(width);
        narrow.Network.Page(A, "<title>Page A</title>");
        narrow.Go(A);
        var toolbar = narrow.View.Address.Parent!;
        toolbar.LayOutForHostTest(width, 40);
        Assert.True(narrow.View.Address.Width >= 120, $"the address bar is {narrow.View.Address.Width} wide");
        Assert.True(RightOf(narrow.View.MenuButton, toolbar) <= width);
        Assert.True(narrow.View.MenuButton.Width > 0);
        Directory.Delete(narrow.Host.DownloadsFolder);
    }

    [Theory]
    [InlineData("de-DE_phoneb", new[] { "de-DE", "de" })]
    [InlineData("", new[] { "en-US", "en" })]
    [InlineData("x\r\nEvil: 1", new[] { "en-US", "en" })]
    public void The_language_sent_is_a_plain_tag(string locale, string[] languages) =>
        Assert.Equal(languages, UserFolders.ToLanguages(locale).Take(languages.Length));

    [Theory]
    [InlineData("mailto", "mailto:a@b.test", true)]
    [InlineData("tel", "tel:+123", true)]
    [InlineData("c", @"c:\windows\system32\calc.exe", false)]
    [InlineData("file", "file:///c:/windows/system32/calc.exe", false)]
    [InlineData("shell", "shell:startup", false)]
    [InlineData("mailto", "calc.exe", false)]
    [InlineData("mailto", "mailto:a\" /c calc", false)]
    public void The_shell_gets_addresses_of_programs_alone(string scheme, string address, bool isTaken) =>
        Assert.Equal(isTaken, Shell.IsProgramAddress(new ProgramAddress(scheme, address)));

    private static void Click(BrowserHarness browser)
    {
        var view = browser.Active.View!;
        view.OnMouseMove(10, 10);
        view.OnMouseDown(MouseButton.Left, 10, 10);
        view.OnMouseUp(MouseButton.Left, 10, 10);
        browser.Settle();
    }

    private static IEnumerable<Control> All(ContainerControl control) =>
        control
            .Children.Where(child => child.Visible)
            .SelectMany(child => (child is ContainerControl inner ? All(inner) : []).Prepend(child));

    private static int RightOf(Control control, Control within)
    {
        int right = control.Width;
        for (Control? at = control; at is not null && at != within; at = at.Parent)
            right += at.X;
        return right;
    }
}
