using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebStorageTests
{
    private const string Listening = """
        <!doctype html><p id=p></p><script>
        addEventListener('storage', e => p.textContent +=
            `${e.key}:${e.oldValue}>${e.newValue} ${e.url} ${e.storageArea === localStorage} ${e.isTrusted};`);
        </script>
        """;

    private static readonly string[] Sites =
    [
        "https://site.test/a.html",
        "https://site.test/b.html",
        "https://www.site.test/c.html",
        "http://site.test/d.html",
        "https://other.test/e.html",
    ];

    private readonly FakeNetwork _network = new();
    private readonly Keeper _keeper = new();
    private readonly WebStorage _storage;

    public WebStorageTests()
    {
        _storage = new WebStorage(_keeper);
        foreach (string address in Sites)
            _network.Html(address, Listening);
    }

    [Fact]
    public void Pages_of_an_origin_share_what_they_keep_and_no_other_page_sees_it()
    {
        using NetworkPage first = _network.Open(Sites[0], _storage);
        first.Run("localStorage.a = 1; sessionStorage.a = 2");
        string[] seen =
        [
            .. Sites.Select(address =>
            {
                using NetworkPage page = _network.Open(address, _storage);
                return page.Eval("localStorage.a + ' ' + sessionStorage.a");
            }),
        ];
        Assert.Equal(["1 undefined", "1 undefined", "undefined undefined", "undefined undefined", "undefined undefined"], seen);
        Assert.Equal("1 2", first.Eval("localStorage.a + ' ' + sessionStorage.a"));
    }

    [Fact]
    public void The_storage_of_a_session_lasts_with_the_tab_by_origin()
    {
        using NetworkPage page = _network.Open(Sites[0], _storage);
        page.Run("sessionStorage.a = 1");
        page.Load(new WebNavigation { Address = Sites[4] });
        Assert.Equal("0", page.Eval("sessionStorage.length"));
        page.Load(new WebNavigation { Address = Sites[1] });
        Assert.Equal("1", page.Eval("sessionStorage.a"));
    }

    [Fact]
    public void Another_page_of_the_origin_hears_of_each_change()
    {
        using NetworkPage hears = _network.Open(Sites[1], _storage);
        using NetworkPage other = _network.Open(Sites[2], _storage);
        using NetworkPage writes = _network.Open(Sites[0] + "#x", _storage);
        writes.Run(
            "localStorage.a = 1; localStorage.a = 1; localStorage.setItem('a', 2); delete localStorage.a; delete localStorage.b;"
                + "localStorage.c = 3; localStorage.clear(); localStorage.clear(); sessionStorage.d = 4"
        );
        foreach (NetworkPage page in (NetworkPage[])[hears, other, writes])
            page.Settle();
        const string From = "https://site.test/a.html#x true true;";
        Assert.Equal(
            $"a:null>1 {From}a:1>2 {From}a:2>null {From}c:null>3 {From}null:null>null {From}",
            hears.Eval("p.textContent")
        );
        Assert.Equal("|", other.Eval("p.textContent + '|'"));
        Assert.Equal("|", writes.Eval("p.textContent + '|'"));
    }

    [Fact]
    public void A_page_that_left_the_origin_or_was_closed_hears_nothing()
    {
        using NetworkPage left = _network.Open(Sites[1], _storage);
        left.Load(new WebNavigation { Address = Sites[4] });
        NetworkPage closed = _network.Open(Sites[1], _storage);
        closed.Dispose();
        using NetworkPage writes = _network.Open(Sites[0], _storage);
        writes.Run("localStorage.a = 1");
        left.Settle();
        Assert.Equal("|", left.Eval("p.textContent + '|'"));
    }

    [Theory]
    [InlineData(400, 10, 1000, 1000)]
    [InlineData(4, 1024 * 1024, 8, 7)]
    public void A_page_that_is_slow_to_hear_holds_no_more_than_so_many_changes(int writesEach, int length, int most, int then)
    {
        _network.Html(Sites[1], "<script>n = 0; addEventListener('storage', () => n++)</script>");
        using NetworkPage hears = _network.Open(Sites[1], _storage);
        using NetworkPage writes = _network.Open(Sites[0], _storage);
        void Write()
        {
            for (int round = 0; round < 5; round++)
            {
                writes.Run($"for (let i = 0; i < {writesEach}; i++) localStorage.a = ('{round}' + i).padEnd({length})");
                // The page is told, and does not come to its events.
                hears.Host.RunUntilIdle();
            }
        }

        Write();
        Assert.Equal("0", hears.Eval("n"));
        hears.Settle();
        Assert.Equal($"{most}", hears.Eval("n"));

        // What was heard counts no more.
        writes.Run("localStorage.a = 1");
        hears.Settle();
        Assert.Equal($"{most + 1}", hears.Eval("n"));

        // Nor what a page did not hear that is gone.
        Write();
        hears.Load(new WebNavigation { Address = Sites[1], CacheMode = NetworkCacheMode.Reload });
        Write();
        hears.Settle();
        Assert.Equal($"{then}", hears.Eval("n"));
    }

    [Fact]
    public void The_address_of_a_page_counts_with_each_change_it_tells_of()
    {
        _network.Html(Sites[1], "<script>n = 0; addEventListener('storage', () => n++)</script>");
        using NetworkPage hears = _network.Open(Sites[1], _storage);
        using NetworkPage writes = _network.Open(Sites[0], _storage);
        writes.Run(
            "history.replaceState(null, '', '#' + 'x'.repeat(2_000_000)); for (let i = 0; i < 100; i++) localStorage.a = i"
        );
        hears.Settle();
        Assert.Equal("8", hears.Eval("n"));
    }

    [Fact]
    public void An_event_of_a_script_has_what_it_is_given()
    {
        using NetworkPage page = _network.Open(Sites[0], _storage);
        Assert.Equal(
            ",,|k,u,true",
            page.Eval(
                "((a, b) => [a.key, a.url, a.newValue] + '|' + [b.key, b.url, b.storageArea === localStorage])"
                    + "(new StorageEvent('storage'), new StorageEvent('x', { key: 'k', url: 'u', storageArea: localStorage }))"
            )
        );
    }

    [Fact]
    public void The_keeper_is_asked_once_a_page_uses_its_storage_and_told_of_each_change()
    {
        _keeper.Kept[new("https://site.test", "https://www.site.test")] = [new("old", "1")];
        using NetworkPage page = _network.Open(Sites[2], _storage);
        Assert.Empty(_keeper.Log);
        Assert.Equal("1", page.Eval("localStorage.old"));
        page.Run("localStorage.a = 2; localStorage.a = 2; delete localStorage.old; localStorage.clear(); sessionStorage.a = 1");
        Assert.Equal(
            [
                "read https://site.test https://www.site.test",
                "a=2 of old=1,a=2",
                "old= of a=2",
                "clear https://site.test https://www.site.test",
            ],
            _keeper.Log
        );
    }

    [Fact]
    public void Clearing_empties_the_pages_that_are_shown_too()
    {
        using NetworkPage page = _network.Open(Sites[0], _storage);
        page.Run("localStorage.a = 1");
        _storage.Clear();
        Assert.Equal("0", page.Eval("localStorage.length"));
        page.Run("localStorage.b = 1");
        Assert.Equal("b", page.Eval("Object.keys(localStorage).join()"));
    }

    [Fact]
    public void The_area_unused_for_longest_makes_room_but_not_one_that_a_page_uses()
    {
        var storage = new WebStorage();
        string big = new('x', 2_600_000);
        StorageArea[] areas = [.. Enumerable.Range(0, 10).Select(i => storage.AreaOf(new($"s{i}", "o")))];
        foreach (StorageArea area in areas)
            Assert.True(area.Set("k", big));
        // Ten of them are 52 MB of the 52.4 MB.
        storage.AreaOf(areas[0].Key);
        Assert.True(storage.AreaOf(new("s10", "o")).Set("k", big));
        Assert.Equal(1, storage.AreaOf(areas[0].Key).Count);
        Assert.Equal(1, storage.AreaOf(areas[2].Key).Count);
        Assert.Equal(0, storage.AreaOf(areas[1].Key).Count);
        Assert.False(storage.AreaOf(areas[0].Key).Set("l", big + big));
    }

    [Fact]
    public void An_origin_keeps_as_many_characters_as_in_Chrome()
    {
        using NetworkPage page = _network.Open(Sites[0], _storage);
        page.Run("localStorage.k = 'x'.repeat(5 * 1024 * 1024 - 1)");
        Assert.Equal("5242879", page.Eval("localStorage.k.length"));
        Assert.Equal("QuotaExceededError", page.Eval("(() => { try { localStorage.l = 1 } catch (e) { return e.name } })()"));
    }

    [Fact]
    public void A_site_pushes_out_its_own_items_and_not_those_of_another()
    {
        var storage = new WebStorage();
        storage.AreaOf(new("https://bank.test", "https://bank.test")).Set("token", "secret");
        for (int site = 0; site < 3; site++)
        for (int i = 0; i < 22; i++)
            Assert.True(storage.AreaOf(new($"https://evil{site}.test", $"https://{i}.evil.test")).Set("k", new('x', 2_600_000)));

        Assert.Equal("secret", storage.AreaOf(new("https://bank.test", "https://bank.test")).Get("token"));
        Assert.Equal(1, storage.AreaOf(new("https://evil2.test", "https://21.evil.test")).Count);
        Assert.Equal(0, storage.AreaOf(new("https://evil2.test", "https://0.evil.test")).Count);
    }

    [Fact]
    public void Frames_share_the_storage_of_the_session_and_hear_of_each_change()
    {
        const string Frame = "https://site.test/frame.html";
        _network
            .Html(Frame, Listening + "<script>seen = sessionStorage.s; sessionStorage.f = 1</script>")
            .Html("https://other.test/frame.html", "<script>seen = sessionStorage.s</script>");
        using NetworkPage page = _network.OpenTop(
            $"<script>sessionStorage.s = 'top'</script><iframe src='{Frame}'></iframe><iframe src='https://other.test/frame.html'></iframe>"
        );
        Assert.Equal("top", page.Frame().Eval("seen"));
        Assert.Equal("undefined", page.Frame(1).Eval("seen"));
        Assert.Equal("1", page.Eval("sessionStorage.f"));

        page.Run("sessionStorage.s = 2");
        page.Rest();
        Assert.Equal("s:top>2 https://site.test/page.html false true;", page.Frame().Eval("p.textContent"));
    }

    [Fact]
    public void A_page_without_an_origin_is_refused_what_it_would_keep()
    {
        using NetworkPage page = _network.OpenTop(
            FrameSites.Srcdoc("<script></script>", "sandbox=allow-scripts")
                + "<iframe src='data:text/html,<script></script>'></iframe>"
        );
        foreach (int frame in (int[])[0, 1])
        foreach (string use in (string[])["localStorage", "sessionStorage", "document.cookie", "document.cookie = 'a=1'"])
            Assert.Equal("SecurityError", page.Frame(frame).Throws(use));
        Assert.Equal("[object Storage]", page.Eval("localStorage"));
    }

    // Keeps the items as they are told, and what it was asked.
    private sealed class Keeper : IWebStorageKeeper
    {
        public List<string> Log { get; } = [];

        public Dictionary<WebStorageKey, KeyValuePair<string, string>[]> Kept { get; } = [];

        public IReadOnlyCollection<KeyValuePair<string, string>> Read(WebStorageKey key)
        {
            Log.Add($"read {key.Site} {key.Origin}");
            return Kept.GetValueOrDefault(key) ?? [];
        }

        public void Change(WebStorageKey key, string name, string? value, Func<KeyValuePair<string, string>[]> all) =>
            Log.Add($"{name}={value} of {string.Join(',', all().Select(item => $"{item.Key}={item.Value}"))}");

        public void Clear(WebStorageKey key) => Log.Add($"clear {key.Site} {key.Origin}");
    }
}
