using Darkraise.Web;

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
        Assert.False(storage.AreaOf(areas[0].Key).Set("l", big));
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
