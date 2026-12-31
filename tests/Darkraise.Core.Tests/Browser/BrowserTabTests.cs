using Darkraise.Browser.Model;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Browser;

// "The browser window's states" of docs/dforge/specs/2026-12-31-webview-browser-contracts.md.
[Trait("Category", "Webview")]
public sealed class BrowserTabTests
{
    private readonly BrowserTab _tab = new();

    private static BrowserTab Loaded(string address, string title = "")
    {
        var tab = new BrowserTab();
        tab.Go(address);
        tab.ShowLoaded(address, title);
        return tab;
    }

    private static (bool Back, bool Forward, bool Reload, bool Stop) Buttons(BrowserTab tab) =>
        (tab.CanGoBack, tab.CanGoForward, tab.CanReload, tab.CanStop);

    [Fact]
    public void A_new_tab_shows_the_start_page_and_nothing_else()
    {
        Assert.Equal((TabState.Empty, TabArea.StartPage, "New tab", ""), (_tab.State, _tab.Area, _tab.Title, _tab.BarText));
        Assert.Equal((SecurityMark.None, TabIcon.StartPage, null), (_tab.Security, _tab.Icon, _tab.Progress));
        Assert.Equal((false, false, false, false), Buttons(_tab));
    }

    [Fact]
    public void What_stood_there_stays_until_the_new_page_is_there()
    {
        BrowserTab tab = Loaded("https://a.example/", "A");

        tab.Go("http://b.example/x");

        Assert.Equal((TabState.Loading, TabArea.Page, "A"), (tab.State, tab.Area, tab.Title));
        Assert.Equal(("http://b.example/x", SecurityMark.None), (tab.BarText, tab.Security));
        Assert.Equal((false, false, false, true), Buttons(tab));

        tab.ShowLoaded("http://b.example/y", "");
        Assert.Equal((TabState.Loaded, "http://b.example/y", "http://b.example/y"), (tab.State, tab.Title, tab.BarText));
        Assert.Equal((SecurityMark.NotSecure, TabIcon.Globe, null), (tab.Security, tab.Icon, tab.Progress));
        Assert.Equal((false, false, true, false), Buttons(tab));
    }

    [Fact]
    public void A_page_that_leads_elsewhere_is_not_shown_under_the_other_address()
    {
        BrowserTab tab = Loaded("https://a.example/", "A");
        tab.Draft = "what the user types";

        tab.Go("https://bank.example/", byPage: true);

        Assert.Equal(("https://a.example/", "what the user types"), (tab.Address, tab.BarText));
        tab.Draft = null;
        Assert.Equal(SecurityMark.Secure, tab.Security);

        // An empty tab has no content that could be taken for the other site's.
        _tab.Go("https://bank.example/", byPage: true);
        Assert.Equal(("https://bank.example/", "bank.example", SecurityMark.None), (_tab.BarText, _tab.Title, _tab.Security));
    }

    [Theory]
    [InlineData("https://a.example/", SecurityMark.Secure, TabIcon.Globe)]
    [InlineData("http://a.example/", SecurityMark.NotSecure, TabIcon.Globe)]
    [InlineData("file:///home/me/a%20b.html", SecurityMark.File, TabIcon.File)]
    [InlineData("about:blank", SecurityMark.None, TabIcon.Globe)]
    public void The_address_gives_the_mark_and_the_icon(string address, SecurityMark mark, TabIcon icon)
    {
        BrowserTab tab = Loaded(address);

        Assert.Equal((mark, icon), (tab.Security, tab.Icon));
    }

    [Fact]
    public void Stop_brings_back_what_was_there_and_an_empty_tab_keeps_the_address()
    {
        BrowserTab tab = Loaded("https://a.example/", "A");
        tab.Go("https://b.example/");
        tab.Go("https://c.example/");
        tab.Stop();
        Assert.Equal((TabState.Loaded, "https://a.example/", SecurityMark.Secure), (tab.State, tab.BarText, tab.Security));

        _tab.Go("https://a.example/");
        _tab.Stop();
        Assert.Equal((TabState.Empty, "https://a.example/", "New tab"), (_tab.State, _tab.BarText, _tab.Title));
        Assert.Equal((SecurityMark.None, false), (_tab.Security, _tab.CanStop));
    }

    [Theory]
    [InlineData(NetworkFailure.Offline, TabState.Offline, SecurityMark.None)]
    [InlineData(NetworkFailure.Certificate, TabState.CertificateError, SecurityMark.NotTrusted)]
    [InlineData(NetworkFailure.HostNotFound, TabState.Failed, SecurityMark.None)]
    [InlineData(NetworkFailure.None, TabState.Failed, SecurityMark.None)]
    public void A_failure_picks_the_state(NetworkFailure failure, TabState state, SecurityMark mark)
    {
        _tab.Go("https://a.example/x");

        Assert.Null(_tab.Fail(new TabFailure("https://a.example/x", failure)));

        Assert.Equal((state, TabArea.Error, "a.example"), (_tab.State, _tab.Area, _tab.Title));
        Assert.Equal(("https://a.example/x", mark, TabIcon.Warning), (_tab.BarText, _tab.Security, _tab.Icon));
        Assert.Equal((false, false, true, false), Buttons(_tab));
    }

    [Fact]
    public void Http_comes_after_https_only_where_nothing_answers()
    {
        var typed = new AddressTarget(AddressKind.Web, "https://a.example/", "http://a.example/");

        _tab.Go(typed);
        Assert.Equal("http://a.example/", _tab.Fail(new TabFailure("https://a.example/", NetworkFailure.ConnectionFailed)));
        Assert.Equal((TabState.Loading, "http://a.example/"), (_tab.State, _tab.BarText));
        Assert.Null(_tab.Fail(new TabFailure("http://a.example/", NetworkFailure.ConnectionFailed)));
        Assert.Equal(TabState.Failed, _tab.State);

        _tab.Go(typed);
        Assert.Null(_tab.Fail(new TabFailure("https://a.example/", NetworkFailure.Certificate)));
        _tab.Go(typed);
        Assert.Equal("http://a.example/", _tab.Fail(new TabFailure("https://a.example/", NetworkFailure.NoEncryption)));
        // https answered and led to another server.
        _tab.Go(typed);
        Assert.Null(_tab.Fail(new TabFailure("https://b.example/", NetworkFailure.TimedOut)));
    }

    [Fact]
    public void A_name_typed_offline_still_has_its_http_address_when_it_is_tried_again()
    {
        _tab.Go(new AddressTarget(AddressKind.Web, "https://old.example/", "http://old.example/"));
        Assert.Null(_tab.Fail(new TabFailure("https://old.example/", NetworkFailure.Offline)));
        _tab.Draft = "my long search";

        _tab.GoAgain(byItself: true);
        Assert.Equal((TabState.Loading, "https://old.example/", "my long search"), (_tab.State, _tab.Address, _tab.BarText));
        Assert.Equal("http://old.example/", _tab.Fail(new TabFailure("https://old.example/", NetworkFailure.ConnectionFailed)));
        Assert.Equal("my long search", _tab.BarText);
        Assert.Null(_tab.Fail(new TabFailure("http://old.example/", NetworkFailure.ConnectionFailed)));
        _tab.GoAgain();
        Assert.Equal("http://old.example/", _tab.BarText);

        // A bad certificate leads to no address without one, however often it is asked for.
        _tab.Go(new AddressTarget(AddressKind.Web, "https://old.example/", "http://old.example/"));
        Assert.Null(_tab.Fail(new TabFailure("https://old.example/", NetworkFailure.Certificate)));
        _tab.GoAgain();
        Assert.Null(_tab.Fail(new TabFailure("https://old.example/", NetworkFailure.ConnectionFailed)));
    }

    [Fact]
    public void A_file_to_save_leaves_the_tab_as_it_was_and_closes_one_opened_for_it()
    {
        BrowserTab tab = Loaded("https://a.example/");
        tab.Go("https://a.example/file.zip", byPage: true);
        Assert.False(tab.TakeDownload());
        Assert.Equal((TabState.Loaded, "https://a.example/"), (tab.State, tab.Address));

        var opened = new BrowserTab { Opener = tab };
        opened.Go("https://a.example/file.zip", byPage: true);
        Assert.True(opened.TakeDownload());

        _tab.Go("https://a.example/file.zip");
        Assert.False(_tab.TakeDownload());
        Assert.Equal((TabState.Empty, ""), (_tab.State, _tab.BarText));
    }

    [Fact]
    public void The_progress_never_goes_back_in_one_load()
    {
        _tab.ShowProgress(new WebLoadProgress(WebLoadStage.Receiving, "", 50, 100, 0, 0));
        Assert.Null(_tab.Progress);
        _tab.Go("https://a.example/");
        Assert.Equal(0d, _tab.Progress);

        double last = 0;
        foreach (
            WebLoadProgress step in (WebLoadProgress[])
                [
                    new(WebLoadStage.Receiving, "", 0, null, 0, 0),
                    new(WebLoadStage.Receiving, "", 1 << 20, null, 0, 0),
                    new(WebLoadStage.LoadingFiles, "", 1 << 20, null, 1, 2),
                    new(WebLoadStage.LoadingFiles, "", 1 << 20, null, 2, 2),
                ]
        )
        {
            _tab.ShowProgress(step);
            Assert.True(_tab.Progress > last);
            last = _tab.Progress!.Value;
        }
        _tab.ShowProgress(new WebLoadProgress(WebLoadStage.LoadingFiles, "", 1 << 20, null, 2, 9));
        Assert.Equal(last, _tab.Progress);
        Assert.True(last < 1);
        _tab.Go("https://b.example/");
        Assert.Equal(0d, _tab.Progress);
    }

    [Fact]
    public void A_page_whose_files_still_arrive_is_loaded_and_can_be_stopped()
    {
        _tab.Go("https://a.example/");
        _tab.ShowProgress(new WebLoadProgress(WebLoadStage.LoadingFiles, "", 9, null, 1, 2));
        _tab.ShowLoaded("https://a.example/", "A", isArriving: true);
        Assert.Equal((TabState.Loaded, true, true, 0.725), (_tab.State, _tab.CanStop, _tab.CanReload, _tab.Progress));
        _tab.ShowProgress(new WebLoadProgress(WebLoadStage.LoadingFiles, "", 9, null, 2, 2));
        Assert.Equal(0.95, _tab.Progress);

        // Another load that comes to nothing leaves it as it is.
        _tab.Go("https://a.example/none", byPage: true);
        _tab.KeepPage();
        Assert.Equal((TabState.Loaded, true), (_tab.State, _tab.CanStop));
        _tab.ShowComplete();
        Assert.Equal((TabState.Loaded, false, true, null), (_tab.State, _tab.CanStop, _tab.CanReload, _tab.Progress));
    }

    [Fact]
    public void Back_leaves_the_start_page_for_the_page_under_it()
    {
        BrowserTab tab = Loaded("https://a.example/", "A");
        tab.ShowHistory("https://a.example/", canGoBack: false, canGoForward: true);

        tab.ShowStart();
        tab.ShowTitle("A, later");
        Assert.Equal((TabState.Empty, "", "New tab"), (tab.State, tab.BarText, tab.Title));
        Assert.Equal((true, false, false, false), Buttons(tab));
        Assert.Equal((true, false), (tab.CoversPage, _tab.CoversPage));

        Assert.True(tab.ReturnToPage());
        Assert.Equal((TabState.Loaded, "A, later"), (tab.State, tab.Title));
        Assert.Equal((false, true, true, false), Buttons(tab));
        Assert.False(tab.ReturnToPage());
    }

    [Fact]
    public void What_the_page_changes_is_shown_and_an_icon_of_another_site_is_not()
    {
        BrowserTab tab = Loaded("https://a.example/", "A");
        int changes = 0;
        tab.Changed += (_, _) => changes++;

        tab.ShowTitle("B\nsecond line\u202E");
        tab.ShowHistory("https://a.example/next", canGoBack: true, canGoForward: false);
        tab.ShowIcon("https://b.example/", new byte[] { 1 });
        Assert.Equal((2, "B second line", "https://a.example/next"), (changes, tab.Title, tab.Address));
        Assert.Equal((TabIcon.Globe, false), (tab.Icon, tab.HasStoppedUpdating));

        tab.ShowIcon("https://a.example/", new byte[] { 1 });
        tab.ShowStopped();
        tab.ShowStopped();
        Assert.Equal((4, TabIcon.Site, true), (changes, tab.Icon, tab.HasStoppedUpdating));
    }

    [Fact]
    public void Titles_and_addresses_of_any_size_are_one_short_line()
    {
        BrowserTab tab = Loaded(
            "http://a.example/" + new string('x', 70_000),
            new string(' ', 1000) + "A\r\n" + new string('b', 1 << 20)
        );

        Assert.Equal("A " + new string('b', 510) + "…", tab.Title);
        // The address bar has all of it, to go to and to copy, up to the longest that any server takes.
        Assert.Equal(("http://a.example/" + new string('x', 65_519) + "…", SecurityMark.NotSecure), (tab.BarText, tab.Security));
    }
}
