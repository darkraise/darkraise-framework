using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Promises no script takes: what the window and the report hear of them.
[Trait("Category", "Webview")]
public sealed class WebPageRejectionTests
{
    private const string Site = "https://site.test/";
    private const string Library = "https://cdn.test/s.js";

    private const string Heard =
        "<script>addEventListener('unhandledrejection', e => console.log('unhandled ' + String(e.reason)));"
        + "addEventListener('rejectionhandled', e => console.log('handled ' + String(e.reason)));</script>";

    private static NetworkPage Open(string html, string? library = null, WebLimits? limits = null)
    {
        FakeNetwork network = new FakeNetwork().Html(Site, "<!doctype html>" + html);
        if (library is not null)
            network.Give(Library, "text/javascript", library);
        NetworkPage page = network.Page(limits: limits);
        page.Load(new WebNavigation { Address = Site });
        page.Settle();
        return page;
    }

    [Theory]
    [InlineData("revoked()")]
    [InlineData("trapped()")]
    public void A_hostile_value_ends_nothing_wherever_it_is_thrown(string value)
    {
        const string Setup = """
            <script>
            function revoked() { const { proxy, revoke } = Proxy.revocable({}, {}); revoke(); return proxy; }
            function trapped() { return new Proxy({}, new Proxy({}, { get(_, trap) { console.log('asked ' + trap); throw 1; } })); }
            </script>
            """;
        using NetworkPage page = Open(
            Setup
                + $"<script>addEventListener('go', () => {{ throw {value} }}); setTimeout(() => {{ throw {value} }}, 1);"
                + $"Promise.reject({value}); queueMicrotask(() => {{ throw {value} }}); console.log({value}, [{value}].length)</script>"
                + $"<script>dispatchEvent(new Event('go')); throw {value}</script>"
                + $"<script type=module>throw {value}</script><script type=module>await 0; throw {value}</script>"
                + $"<p id=p onclick=\"throw {value}\"></p><script>p.click(); console.log('still')</script>"
        );
        page.Advance(10);
        page.Settle();
        Assert.Equal(["#<Object> 1", "still"], page.Log);
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.Equal(8, page.View.Report.Items.Where(item => item.Message.Contains("#<Object>")).Sum(item => item.Count));
    }

    [Fact]
    public void What_a_script_of_another_origin_rejects_is_not_told_then_or_later()
    {
        using NetworkPage page = Open(
            Heard + $"<script src='{Library}'></script>",
            """
            var first = Promise.reject('secret 1');
            var second = Promise.reject(new Error('secret 2'));
            var third = (async () => { await 0; throw 'secret 3'; })();
            var fourth = Promise.resolve().then(() => { throw 'secret 4'; });
            var fifth = Promise.reject('secret 5').then(() => {});
            """
        );
        page.Run("for (const promise of [first, second, third, fourth, fifth]) promise.catch(() => {})");
        page.Settle();
        Assert.Empty(page.Log);
        Assert.Equal(5, page.Issues.Count(issue => issue.Message.Contains("secret")));
    }

    [Fact]
    public void The_script_that_rejects_decides_whether_the_page_is_told()
    {
        using NetworkPage page = Open(
            Heard + $"<script src='{Library}'></script><script>(async () => {{ await fail() }})()</script>",
            "async function fail() { throw 'reason'; }"
        );
        Assert.Equal(["unhandled reason"], page.Log);
    }

    [Fact]
    public void More_rejections_than_may_wait_go_to_the_report()
    {
        using NetworkPage page = Open(
            Heard
                + string.Concat(Enumerable.Repeat("<script>for (let i = 0; i < 1000; i++) Promise.reject(i)</script>", 4))
                + "<script>for (let i = 0; i < 96; i++) Promise.reject(i)</script>"
                + "<script>Promise.reject('late')</script>"
        );
        Assert.Equal(4096, page.Log.Count);
        Assert.Equal("unhandled 95", page.Log[^1]);
        Assert.Contains(page.Issues, issue => issue.Message.Contains("late"));
    }

    [Fact]
    public void A_waiting_rejection_counts_to_the_heap()
    {
        using NetworkPage page = Open(Heard);
        long before = page.View.Dom!.Engine.Realm.Heap.LiveBytes();
        page.Run("Promise.reject('x'.repeat(100001))");
        page.View.Dom.Checkpoint();
        Assert.True(page.View.Dom.Engine.Realm.Heap.LiveBytes() - before > 400_000);
        page.Settle();
        Assert.StartsWith("unhandled x", Assert.Single(page.Log));
    }
}
