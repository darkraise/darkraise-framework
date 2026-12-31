using System.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// What a page's scripts and its requests go through when the page goes or its loading is stopped.
[Trait("Category", "Webview")]
public sealed class WebPageLeavingTests
{
    private const string Site = "https://site.test/";

    private const string Telling = """
        <script>
        const tell = (what) => console.log(what + ' ' + document.visibilityState);
        addEventListener('pageshow', (e) => tell('pageshow ' + e.persisted));
        addEventListener('pagehide', (e) => { tell('pagehide ' + e.persisted); navigator.sendBeacon('/beacon', 'last'); fetch('/lost').catch(() => tell('never')); });
        document.addEventListener('visibilitychange', () => tell('visibilitychange'));
        addEventListener('unload', () => tell('unload'));
        </script>
        """;

    private static readonly string[] Told =
    [
        "pageshow false visible",
        "pagehide false visible",
        "visibilitychange hidden",
        "unload hidden",
    ];

    private static WebNavigation To(string path) => new() { Address = Site + path };

    [Fact]
    public void A_page_that_goes_tells_its_scripts_whose_beacon_outlives_it()
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "a", Telling).Html(Site + "b", "<p>b").Hold(Site + "beacon");
        using NetworkPage page = network.Page();
        page.Load(To("a"));
        page.Settle();
        page.Load(To("b"));
        page.Settle();

        Assert.Equal(Told, page.Log);
        int beacon = network.Asked.ToList().IndexOf(Site + "beacon");
        Assert.Equal("last", Encoding.UTF8.GetString(network.Requests[beacon].Body!.Value.Span));
        Assert.False(network.Tokens[beacon].IsCancellationRequested);
        int lost = network.Asked.ToList().IndexOf(Site + "lost");
        Assert.True(lost < 0 || network.Tokens[lost].IsCancellationRequested);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_page_taken_away_tells_its_scripts(bool isDisposed)
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "a", Telling);
        using NetworkPage page = network.Page();
        page.Load(To("a"));
        page.Settle();
        if (isDisposed)
            page.View.Dispose();
        else
            page.View.Unload();

        Assert.Equal(Told, page.Log);
    }

    // Neither a message nor another page comes of a page that goes, and one that takes its time is not asked again.
    [Fact]
    public void The_scripts_of_a_page_that_goes_hold_nothing_up()
    {
        const string Script = """
            <script>addEventListener('pagehide', () => { alert('stay'); location.href = '/c'; open('/d'); history.back(); for (;;); });
            addEventListener('unload', () => console.log('unload'));</script>
            """;
        FakeNetwork network = new FakeNetwork().Html(Site + "a", Script).Html(Site + "b", "<p>b");
        using NetworkPage page = network.Page();
        page.Load(To("a"));
        page.Settle();
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        WebLoadResult result = page.Load(To("b"));
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        page.Settle();

        Assert.True(result.IsLoaded);
        Assert.Empty(page.Host.Alerts);
        Assert.Empty(page.Asked);
        Assert.Empty(page.Log);
        Assert.Equal(Site + "b", page.View.History[page.View.HistoryIndex].Address);
    }

    private const string Requests = """
        <img src=i.png><script>
        fetch('/f').catch((e) => console.log('fetch ' + e.message));
        const x = new XMLHttpRequest(); x.open('GET', '/x'); x.onerror = () => console.log('xhr error'); x.send();
        fetch('/s').then(async (r) => { const s = r.body.getReader(); await s.read(); await s.read(); }).catch((e) => console.log('stream ' + e.message));
        fetch('/k', { keepalive: true }).then(() => console.log('kept'));
        addEventListener('load', () => console.log('load'));
        </script>
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stop_ends_the_requests_of_scripts_too(bool byScript)
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Site + "a", Requests)
            .Give(Site + "s", address => new NetworkResponse(address, 200, new Bindings.HeldStream("part")))
            .Hold(Site + "f")
            .Hold(Site + "x")
            .Hold(Site + "k")
            .Hold(Site + "i.png");
        using NetworkPage page = network.Page();
        page.Load(To("a"));
        page.Settle();
        Assert.Empty(page.Log);
        Assert.False(page.View.IsComplete);

        if (byScript)
            page.Run("stop()");
        else
            page.View.StopLoading();
        page.Settle();
        page.Settle();
        network.LetGo(Site + "k");
        page.Settle();

        Assert.Equal(
            ["fetch Failed to fetch", "kept", "load", "stream network error", "xhr error"],
            page.Log.Order(StringComparer.Ordinal)
        );
        Assert.True(page.View.IsComplete);
        // The page may ask again.
        page.Run("fetch('/again').then((r) => console.log(r.status))");
        page.Settle();
        Assert.Equal("404", page.Log[^1]);
    }
}
