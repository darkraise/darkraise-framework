using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class ProfileStoresTests
{
    private readonly MemoryProfile _disk = new();
    private readonly ManualClock _clock = new();

    private BrowserProfile Open(MemoryProfile? disk = null) =>
        new(disk ?? _disk, disk ?? _disk, disk ?? _disk, act => act(), _clock);

    private async Task<BrowserProfile> ReopenAsync(BrowserProfile profile)
    {
        await profile.CloseAsync();
        return Open();
    }

    private string TextOf(string name) => Encoding.UTF8.GetString(_disk.Files[name]);

    [Fact]
    public async Task Bookmarks_keep_the_users_order_and_one_for_an_address()
    {
        BrowserProfile profile = Open();
        Bookmarks bookmarks = profile.Bookmarks;
        int changes = 0;
        bookmarks.Changed += (_, _) => changes++;

        bookmarks.Add("https://me:pw@a.example/", "A\r\npage\u202E");
        bookmarks.Add("https://b.example/", "");
        bookmarks.Add(@"C:\My pages\c.html", "C");
        bookmarks.Add("https://a.example/", "A");
        Assert.Null(bookmarks.Add("javascript:alert(1)", "J"));
        Assert.Null(bookmarks.Add("https://a.example/" + new string('a', 70_000), "Long"));
        Assert.Equal(4, changes);
        Assert.Equal("A, https://b.example/, C", string.Join(", ", bookmarks.Items.Select(item => item.Title)));
        Assert.Equal("https://a.example/", bookmarks.Items[0].Address);
        Assert.Same(bookmarks.Items[2], bookmarks.Find("file:///c:/my%20pages/C.HTML"));
        Assert.Null(bookmarks.Find("https://a.example/x"));

        bookmarks.Move(bookmarks.Items[2], 0);
        bookmarks.Move(bookmarks.Items[0], -5);
        Assert.True(bookmarks.Edit(bookmarks.Items[2], "https://a.example/", "B, now A"));
        Assert.False(bookmarks.Edit(bookmarks.Items[1], "about:blank", "x"));
        bookmarks = (await ReopenAsync(profile)).Bookmarks;

        Assert.Equal("C, B, now A", string.Join(", ", bookmarks.Items.Select(item => item.Title)));
        bookmarks.Remove(bookmarks.Items[0]);
        Assert.Equal("https://a.example/", Assert.Single(bookmarks.Items).Address);
    }

    [Fact]
    public void Bookmarks_go_to_other_browsers_and_back()
    {
        BrowserProfile profile = Open();
        profile.Bookmarks.Add("https://a.example/?a=1&b=\"2\"", "<b>A</b> & \"co\"");
        profile.Bookmarks.Add(@"C:\My pages\ü.html", "Ü");

        byte[] file = BookmarkFile.Write(profile.Bookmarks.Items);

        Assert.Equal(
            """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <META HTTP-EQUIV="Content-Type" CONTENT="text/html; charset=UTF-8">
            <TITLE>Bookmarks</TITLE>
            <H1>Bookmarks</H1>
            <DL><p>
                <DT><A HREF="https://a.example/?a=1&amp;b=&quot;2&quot;" ADD_DATE="1792108800">&lt;b&gt;A&lt;/b&gt; &amp; &quot;co&quot;</A>
                <DT><A HREF="file:///C:/My%20pages/%C3%BC.html" ADD_DATE="1792108800">&#220;</A>
            </DL><p>

            """.ReplaceLineEndings("\n"),
            Encoding.UTF8.GetString(file)
        );
        Assert.Equal(profile.Bookmarks.Items, BookmarkFile.Read(new MemoryStream(file), _clock));
    }

    [Fact]
    public void The_file_of_another_browser_gives_its_pages_alone()
    {
        const string file = """
            <!DOCTYPE NETSCAPE-Bookmark-file-1>
            <DL><p>
                <DT><H3 ADD_DATE="1">Folder</H3>
                <DL><p>
                    <DT><A HREF="https://a.example/" ADD_DATE="1700000000" ICON="data:image/png;base64,AAAA">A
                        page</A>
                    <DT><A HREF="javascript:alert(1)">Bookmarklet</A>
                    <DT><A HREF="file://server/a.html">Server</A>
                    <DT><A HREF="place:sort=8">Recent</A>
                </DL><p>
                <DT><A HREF="https://b.example/" ADD_DATE="99999999999999999999">Mine</A>
                <DT><A>No address</A>
                <DT><A HREF="https://c.example/"></A>
            </DL><p>
            """;
        BrowserProfile profile = Open();
        profile.Bookmarks.Add("https://b.example/", "My B");

        IReadOnlyList<Bookmark> read = BookmarkFile.Read(new MemoryStream(Encoding.UTF8.GetBytes(file)), _clock);

        Assert.Equal(["A page", "Mine", "https://c.example/"], read.Select(item => item.Title));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), read[0].Added);
        Assert.Equal(_clock.GetUtcNow(), read[1].Added);
        Assert.Equal(2, profile.Bookmarks.Import(read));
        Assert.Equal(0, profile.Bookmarks.Import(read));
        Assert.Equal(["My B", "A page", "https://c.example/"], profile.Bookmarks.Items.Select(item => item.Title));
        Assert.Empty(BookmarkFile.Read(new MemoryStream([0, 1, 2, 255]), _clock));
    }

    [Fact]
    public async Task Files_opened_last_come_first_and_twenty_are_kept()
    {
        BrowserProfile profile = Open();
        for (int i = 0; i < 25; i++)
            profile.Recent.Add($@"C:\{i}.html");
        profile.Recent.Add(@"c:\10.HTML");
        profile.Recent.Add(@"\\server\a.html");
        profile.Recent.Add("https://a.example/");
        profile.Recent.Remove(@"c:\24.html");

        profile = await ReopenAsync(profile);

        Assert.Equal(19, profile.Recent.Items.Count);
        Assert.Equal([@"c:\10.HTML", @"C:\23.html", @"C:\22.html"], profile.Recent.Items.Take(3));
        profile.Recent.Clear();
        Assert.Empty(profile.Recent.Items);
        await profile.Writer.FlushAsync();
        Assert.False(_disk.Files.ContainsKey("recent.json"));
    }

    [Fact]
    public async Task Settings_come_back_and_a_bad_value_is_the_default()
    {
        BrowserProfile profile = Open();
        var all = new SettingsValues
        {
            Search = SearchEngine.Custom,
            SearchAddress = "https://find.example/%s",
            OpensLastTabs = true,
            DownloadFolder = @"D:\Files",
            AsksWhereToSave = true,
            RunsScripts = false,
            SendsDoNotTrack = true,
            ChecksRevocation = false,
            Theme = BrowserTheme.Dark,
        };
        int changes = 0;
        profile.Settings.Changed += (_, _) => changes++;
        profile.Settings.Change(_ => all);
        profile.Settings.Change(now => now with { RunsScripts = false });
        Assert.Equal(1, changes);
        profile = await ReopenAsync(profile);
        Assert.Equal(all, profile.Settings.Values);

        _disk.Files["settings.json"] =
            """{"search":"Altavista","theme":"9","searchAddress":"file:///%s","downloadFolder":"..\\x","runsScripts":false,"new":[1],"zooms":{"a.example":99,"b.example":2}}"""u8.ToArray();
        BrowserSettings settings = Open().Settings;
        Assert.Equal(new SettingsValues { RunsScripts = false }, settings.Values);
        Assert.Equal((1, 2), (settings.ZoomOf("https://a.example/"), settings.ZoomOf("http://b.example:81/x")));
    }

    [Theory]
    [InlineData("https://find.example/?q=%s", true)]
    [InlineData("http://find.example/%s/a", true)]
    [InlineData("https://find.example/", false)]
    [InlineData("https://%s.example/", false)]
    [InlineData("https://find.example%s", false)]
    [InlineData("https://find.example/%s/%s", false)]
    [InlineData("https://me:pw@find.example/%s", false)]
    [InlineData("https://find.example/a b%s", false)]
    [InlineData("ftp://find.example/%s", false)]
    [InlineData("%s", false)]
    [InlineData("", false)]
    public void A_search_of_the_users_own_has_one_place_for_the_text(string text, bool isOne) =>
        Assert.Equal(isOne, BrowserSettings.IsSearchAddress(text));

    [Fact]
    public async Task Each_site_has_its_zoom()
    {
        BrowserProfile profile = Open();
        BrowserSettings settings = profile.Settings;
        settings.SetZoom("https://a.example/x", 1.5);
        settings.SetZoom(@"C:\a.html", 9);
        settings.SetZoom("https://b.example/", 2);
        settings.SetZoom("https://b.example/", 1);
        settings.SetZoom("https://c.example/", double.NaN);
        settings.SetZoom("about:blank", 2);
        profile = await ReopenAsync(profile);
        settings = profile.Settings;

        Assert.Equal(
            (1.5, 5, 1),
            (settings.ZoomOf("http://A.example/"), settings.ZoomOf(@"D:\b.html"), settings.ZoomOf("https://b.example/"))
        );
        Assert.DoesNotContain("b.example", TextOf("settings.json"));
        for (int i = 0; i < BrowserSettings.MaxZooms + 5; i++)
            settings.SetZoom($"https://{i}.example/", 2);
        Assert.Equal(2, settings.ZoomOf("https://1004.example/"));
        await profile.Writer.FlushAsync();
        Assert.Equal(
            1000,
            TextOf("settings.json").Split(".example\":").Length - 1 + TextOf("settings.json").Split("\"file\":").Length - 1
        );
    }

    [Fact]
    public async Task Cookies_are_kept_closed_and_only_those_that_outlive_the_session()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        WebCookie Cookie(string name, string value, DateTimeOffset? expires) =>
            new(name, value, "a.example", true, "/", expires, now, now, true, true, CookieSameSite.Strict);
        BrowserProfile profile = Open();
        Assert.Empty(profile.Cookies.Read());
        profile.Cookies.Save([Cookie("sid", "secret", now.AddDays(1)), Cookie("tab", "gone", null)]);
        profile = await ReopenAsync(profile);

        Assert.DoesNotContain("secret", TextOf("cookies.bin"));
        Assert.Equal([Cookie("sid", "secret", now.AddDays(1))], profile.Cookies.Read());

        // Another browser adds one, and this one then drops its own.
        profile.Cookies.Save([Cookie("sid", "secret", now.AddDays(1))]);
        await profile.Writer.FlushAsync();
        var writer = new ProfileWriter(_disk, _clock);
        var other = new CookieFile(_disk, writer, _disk, _clock);
        other.Read();
        other.Save([Cookie("sid", "secret", now.AddDays(1)), Cookie("b", "2", now.AddDays(1))]);
        profile.Cookies.Save([]);
        await Task.WhenAll(profile.Writer.FlushAsync(), writer.FlushAsync());
        Assert.Equal(["b"], new CookieFile(_disk, profile.Writer, _disk, _clock).Read().Select(cookie => cookie.Name));

        await profile.Cookies.ClearAsync();
        Assert.False(_disk.Files.ContainsKey("cookies.bin"));
        Assert.Empty(profile.Cookies.Read());
        _disk.Files["cookies.bin"] = [1, 2, 3];
        Assert.Empty(new CookieFile(_disk, profile.Writer, _disk, _clock).Read());
        Assert.Equal([1, 2, 3], _disk.Files["cookies.bin.bad"]);
    }

    [Fact]
    public async Task The_tabs_of_the_last_time_open_again_or_wait_to_be_reopened()
    {
        BrowserProfile profile = Open();
        var window = new BrowserWindowModel();
        foreach (
            string address in (string[])["https://a.example/", "https://b.example/", "https://c.example/", "https://old.example/"]
        )
            window.Open().Go(address);
        window.Close(window.Tabs[3]);
        window.Open(activate: false);
        window.Activate(window.Tabs[1]);
        profile.Session.Save(window.TakeSession());
        profile = await ReopenAsync(profile);

        Session session = profile.Session.Before;
        Assert.Equal((true, false, 1), (session.HasEnded, profile.Session.HasBrokenOff, session.Active));
        Assert.Equal(["https://a.example/", "https://b.example/", "https://c.example/"], session.Tabs);
        Assert.Equal(["https://old.example/"], session.Closed);

        var opened = new BrowserWindowModel();
        IReadOnlyList<(BrowserTab Tab, string Address)> tabs = opened.Restore(session, opensTabs: true);
        Assert.Equal(session.Tabs, tabs.Select(tab => tab.Address));
        Assert.Same(tabs[1].Tab, opened.ActiveTab);
        Assert.True(opened.TryReopen(out _, out string? closed));
        Assert.Equal("https://old.example/", closed);

        var fresh = new BrowserWindowModel();
        fresh.Open();
        Assert.Empty(fresh.Restore(session, opensTabs: false));
        var addresses = new List<string>();
        while (fresh.TryReopen(out BrowserTab? tab, out string? address))
        {
            tab.Go(address);
            addresses.Add(address);
        }
        Assert.Equal(["https://a.example/", "https://b.example/", "https://c.example/", "https://old.example/"], addresses);
        Assert.Equal(
            ["https://a.example/", "https://b.example/", "https://c.example/", "", "https://old.example/"],
            fresh.Tabs.Select(tab => tab.Address)
        );
    }

    [Fact]
    public async Task A_browser_that_broke_off_is_known_and_opens_nothing_strange()
    {
        BrowserProfile profile = Open();
        profile.Session.Save(new Session(["https://a.example/"], 0, []));
        await profile.Writer.FlushAsync();
        _disk.Locks.Clear();
        Assert.True(Open().Session.HasBrokenOff);

        _disk.Files["session.json"] =
            """{"tabs":["javascript:alert(1)",null,"https://a.example/","\\\\server\\a","file:///C:/a.html"],"active":99,"hasEnded":true}"""u8.ToArray();
        Session session = Open().Session.Before;
        Assert.Equal(["https://a.example/", @"C:\a.html"], session.Tabs);
        Assert.Equal((1, 0), (session.Active, session.Closed.Count));
    }

    [Fact]
    public async Task What_the_user_clears_is_gone_from_the_disk()
    {
        BrowserProfile profile = Open();
        Fill(profile);
        await profile.Writer.FlushAsync();
        Assert.Contains("history.json", _disk.Files.Keys);

        Assert.True(await profile.ClearAsync(BrowsingData.History));
        Assert.Equal(
            ["bookmarks.json", "cookies.bin", "https.bin", "settings.json"],
            _disk.Files.Keys.Order(StringComparer.Ordinal)
        );
        Assert.DoesNotContain("b.example", TextOf("settings.json"));
        await profile.ClearAsync(BrowsingData.All);
        Assert.Equal(["bookmarks.json", "settings.json"], _disk.Files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task What_is_cleared_on_a_disk_that_fails_is_emptied_later()
    {
        BrowserProfile profile = Open();
        Fill(profile);
        await profile.Writer.FlushAsync();
        var told = new List<string>();
        profile.Writer.Failed = (name, _) => told.Add(name);
        _disk.DeleteFailure = new IOException("held");

        await profile.History.ClearAsync();
        Assert.Contains("b.example", TextOf("history.json"));
        await profile.Writer.FlushAsync();

        Assert.Equal(["history.json"], told);
        Assert.Equal("[]", TextOf("history.json"));
    }

    [Fact]
    public async Task A_site_that_no_longer_wants_https_alone_does_not_come_back_from_another_browser()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        StrictHost bank = new("bank.example", now.AddDays(1), true);
        StrictHost shop = new("shop.example", now.AddDays(1), false);
        StrictHost wiki = new("wiki.example", now.AddDays(2), false);
        BrowserProfile profile = Open();
        profile.StrictHosts.Save([bank, shop]);
        profile = await ReopenAsync(profile);
        Assert.DoesNotContain("bank", TextOf("https.bin"));
        Assert.Equal([bank, shop], profile.StrictHosts.Read());
        var writer = new ProfileWriter(_disk, _clock);
        var other = new StrictHostFile(_disk, writer, _disk, _clock);
        other.Read();

        profile.StrictHosts.Save([shop]);
        await profile.Writer.FlushAsync();
        other.Save([bank, shop, wiki]);
        await writer.FlushAsync();

        Assert.Equal([shop, wiki], new StrictHostFile(_disk, writer, _disk, _clock).Read());
        Assert.True(await profile.ClearAsync(BrowsingData.Cookies));
        Assert.DoesNotContain("https.bin", _disk.Files.Keys);
        Assert.Empty(profile.StrictHosts.Read());
    }

    [Fact]
    public async Task What_ends_in_one_browser_stays_where_another_has_renewed_it()
    {
        DateTimeOffset now = _clock.GetUtcNow();
        StrictHost bank = new("bank.example", now.AddDays(1), false);
        StrictHost shop = new("shop.example", now.AddDays(1), false);
        StrictHost renewed = bank with { Ends = now.AddDays(2) };
        BrowserProfile profile = Open();
        profile.StrictHosts.Save([bank, shop]);
        await profile.Writer.FlushAsync();
        var writer = new ProfileWriter(_disk, _clock);
        var other = new StrictHostFile(_disk, writer, _disk, _clock);
        other.Read();
        other.Save([renewed, shop]);
        await writer.FlushAsync();

        _clock.Advance(TimeSpan.FromDays(1));
        profile.StrictHosts.Save([]);
        await profile.Writer.FlushAsync();

        Assert.Equal([renewed], new StrictHostFile(_disk, writer, _disk, _clock).Read());
    }

    [Fact]
    public async Task What_could_not_be_cleared_is_told()
    {
        BrowserProfile profile = Open();
        Fill(profile);
        await profile.Writer.FlushAsync();
        _disk.DeleteFailure = new IOException("held");
        // Emptied is as good as gone.
        Assert.True(await profile.ClearAsync(BrowsingData.History));

        _disk.Files["history.json.bad"] = [1];
        Assert.False(await profile.ClearAsync(BrowsingData.History));
        _disk.WriteFailure = new UnauthorizedAccessException();
        Assert.False(await profile.ClearAsync(BrowsingData.Cookies));
        (_disk.DeleteFailure, _disk.WriteFailure) = (null, null);
        Assert.True(await profile.ClearAsync(BrowsingData.All));
        Assert.Equal(["bookmarks.json", "settings.json"], _disk.Files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Clearing_leaves_no_copy_of_a_file_that_is_only_emptied()
    {
        BrowserProfile profile = Open();
        foreach (string copy in (string[])["settings.json.bad", "downloads.json.bad", "downloads.json.tmp"])
            _disk.Files[copy] = [1];

        Assert.True(await profile.ClearAsync(BrowsingData.Downloads));
        Assert.Equal(["settings.json.bad"], _disk.Files.Keys);
        Assert.True(await profile.ClearAsync(BrowsingData.History));
        Assert.DoesNotContain("settings.json.bad", _disk.Files.Keys);
    }

    [Fact]
    public async Task Tabs_that_the_user_has_not_answered_for_are_offered_again()
    {
        BrowserProfile profile = Open();
        string[] tabs = [.. Enumerable.Range(0, 40).Select(i => $"https://{i}.example/")];
        profile.Session.Save(new Session(tabs, 0, []));
        await profile.Writer.FlushAsync();
        _disk.Locks.Clear();

        profile = Open();
        Assert.True(profile.Session.HasBrokenOff);
        profile.Session.KeepOffered(profile.Session.Before with { Closed = ["https://later.example/"] });
        await profile.CloseAsync();
        profile = Open();
        Assert.True(profile.Session.HasBrokenOff);
        Assert.Equal(tabs, profile.Session.Before.Tabs);

        // "Not now" keeps every one of them, also for the day after.
        var window = new BrowserWindowModel();
        window.Open();
        window.Restore(profile.Session.Before, opensTabs: false);
        profile.Session.Save(window.TakeSession());
        await profile.CloseAsync();
        profile = Open();
        Assert.False(profile.Session.HasBrokenOff);
        window = new BrowserWindowModel();
        window.Restore(profile.Session.Before, opensTabs: false);
        foreach (string tab in tabs)
        {
            Assert.True(window.TryReopen(out _, out string? address));
            Assert.Equal(tab, address);
        }
        Assert.True(window.TryReopen(out _, out string? later));
        Assert.Equal("https://later.example/", later);
    }

    [Fact]
    public async Task A_second_browser_leaves_the_tabs_of_the_first_alone()
    {
        BrowserProfile first = Open();
        first.Session.Save(new Session(["https://a.example/", "https://b.example/"], 1, []));
        await first.Writer.FlushAsync();
        BrowserProfile second = Open();
        Assert.True(second.IsShared);
        second.Session.Save(new Session(["https://other.example/"], 0, []));
        await second.CloseAsync();

        _disk.Locks.Clear();
        LastSession next = Open().Session;
        Assert.True(next.HasBrokenOff);
        Assert.Equal(["https://a.example/", "https://b.example/"], next.Before.Tabs);
    }

    [Fact]
    public async Task Windows_that_shuts_down_during_the_end_loses_nothing()
    {
        BrowserProfile profile = Open();
        Fill(profile);
        using var hold = new ManualResetEventSlim();
        profile.Writer.Save("slow.json", () => hold.Wait());
        Task end = profile.CloseAsync();
        Assert.False(end.IsCompleted);
        Task.Run(hold.Set).Wait();
        Assert.True(profile.WriteLast(TimeSpan.FromSeconds(20)));

        Assert.Equal((true, false), (_disk.Files.ContainsKey("cookies.bin"), Open().Session.HasBrokenOff));
        await end;
    }

    [Fact]
    public async Task A_browser_that_clears_on_exit_keeps_nothing()
    {
        BrowserProfile profile = Open();
        profile.Settings.Change(now => now with { ClearsOnExit = true, OpensLastTabs = true });
        Fill(profile);
        await profile.CloseAsync();
        Assert.Equal(["bookmarks.json", "settings.json"], _disk.Files.Keys.Order(StringComparer.Ordinal));

        // One that broke off is cleared when the next one starts.
        profile = Open();
        Fill(profile);
        await profile.Writer.FlushAsync();
        _disk.Locks.Clear();
        profile = Open();
        Assert.Empty(profile.History.Items);
        Assert.Empty(profile.Cookies.Read());
        Assert.Empty(profile.StrictHosts.Read());
        Assert.Empty(profile.Session.Before.Tabs);
        await profile.CloseAsync();
        Assert.Equal(["bookmarks.json", "settings.json"], _disk.Files.Keys.Order(StringComparer.Ordinal));
    }

    private void Fill(BrowserProfile profile)
    {
        DateTimeOffset now = _clock.GetUtcNow();
        profile.Bookmarks.Add("https://a.example/", "A");
        profile.History.Add("https://b.example/", "B");
        profile.Recent.Add(@"C:\a.html");
        profile.Settings.SetZoom("https://b.example/", 2);
        profile.Session.Save(new Session(["https://b.example/"], 0, []));
        profile.Cookies.Save([new WebCookie("a", "b", "b.example", true, "/", now.AddDays(1), now, now, true, true, default)]);
        profile.StrictHosts.Save([new StrictHost("b.example", now.AddDays(1), false)]);
    }
}
