using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// history, its events and its errors, as Chrome 150 has them for a file.
[Trait("Category", "Webview")]
public sealed class HistoryTests : IDisposable
{
    private const string Script = """
        const log = [];
        const text = () => log.splice(0).join('; ');
        for (const type of ['popstate', 'hashchange'])
            addEventListener(type, e => log.push(type + ' ' + JSON.stringify(e.state) + ' ' + location.hash
                + (type === 'hashchange' ? ' ' + e.oldURL.replace(/.*\//, '') + '>' + e.newURL.replace(/.*\//, '') : ' ' + (e.state === history.state))));
        """;

    private readonly TempFolder _folder = new();
    private readonly ManualWebHost _host = new();

    public void Dispose() => _folder.Dispose();

    private Scripted.Page Open(string body = "")
    {
        string file = _folder.Write("page.html", $"<!doctype html><body>{body}<script>{Script}</script>");
        var page = new Scripted.Page(WebPage.Create(Scripted.Options([]), _host), _host, []);
        _ = page.View.LoadAsync(file);
        _host.RunUntilIdle();
        page.Settle();
        return page;
    }

    private static void Run(Scripted.Page page, string script)
    {
        Assert.Null(page.View.Dom!.Engine.Evaluate(script).Error);
        page.Settle();
    }

    [Fact]
    public void A_pushed_state_is_a_copy_and_gives_the_address_another_fragment_or_query()
    {
        using Scripted.Page page = Open();
        Assert.Equal(
            "1 null auto [object History]",
            page.Eval("[history.length, String(history.state), history.scrollRestoration, history].join(' ')")
        );
        Run(page, "var s = { a: 1 }; history.pushState(s, '', '#p1'); s.a = 2;");
        Assert.Equal(
            "1 true #p1 2",
            page.Eval("[history.state.a, history.state === history.state, location.hash, history.length].join(' ')")
        );
        Run(page, "history.pushState(2, ''); history.pushState(3, '', null)");
        Assert.Equal("3 #p1 4", page.Eval("[history.state, location.hash, history.length].join(' ')"));
        Run(page, "history.replaceState(4, '', '?tab=2')");
        Assert.Equal(
            "4 ?tab=2 true 4",
            page.Eval("[history.state, location.search, location.href.endsWith('page.html?tab=2'), history.length].join(' ')")
        );
        Run(page, "history.pushState(5, '', '#p2')");
        Assert.Equal("?tab=2#p2", page.Eval("location.search + location.hash"));
        Assert.Equal("", page.Eval("text()"));
    }

    [Fact]
    public void Going_back_and_forward_shows_an_entry_in_a_task_of_its_own()
    {
        using Scripted.Page page = Open();
        Run(page, "history.pushState({ a: 1 }, '', '#p1'); history.pushState(2, ''); history.pushState(3, '')");
        Assert.Equal("3", page.Eval("(history.back(), history.state)"));
        page.Settle();
        Assert.Equal("popstate 2 #p1 true", page.Eval("text()"));
        Run(page, "history.back(); history.back()");
        Assert.Equal(
            "popstate {\"a\":1} #p1 true; popstate null  true; hashchange undefined  page.html#p1>page.html",
            page.Eval("text()")
        );
        Run(page, "history.go(99); history.go(-1)");
        Assert.Equal("", page.Eval("text()"));
        Run(page, "history.go(3)");
        Assert.Equal("popstate 3 #p1 true; hashchange undefined #p1 page.html>page.html#p1", page.Eval("text()"));
        Run(
            page,
            "setTimeout(() => { history.go(-2); setTimeout(() => log.push('timeout'), 0); Promise.resolve().then(() => log.push('micro')); })"
        );
        Assert.Equal("micro; popstate {\"a\":1} #p1 true; timeout", page.Eval("text()"));
        Assert.Equal("4 3", page.Eval("history.length + ' ' + (history.pushState(9, ''), history.length)"));
    }

    [Fact]
    public void A_fragment_makes_an_entry_and_tells_of_it_at_once()
    {
        using Scripted.Page page = Open("<a id=l href='#t'>l</a><p id=t>t</p>");
        Assert.Equal("popstate null #x true 2", page.Eval("(location.hash = 'x', text() + ' ' + history.length)"));
        page.Settle();
        Assert.Equal("hashchange undefined #x page.html>page.html#x", page.Eval("text()"));
        Assert.Equal(" 2", page.Eval("(location.hash = 'x', text() + ' ' + history.length)"));
        Run(page, "history.replaceState('kept', ''); l.click()");
        Assert.Equal("popstate null #t true; hashchange undefined #t page.html#x>page.html#t", page.Eval("text()"));
        Run(page, "history.replaceState('kept', ''); l.click()");
        Assert.Equal("popstate null #t true 3 null", page.Eval("text() + ' ' + history.length + ' ' + history.state"));
        Run(page, "history.pushState(null, '', '#x')");
        Assert.Equal("t", page.Eval("document.querySelector(':target').id"));
        Run(page, "history.go(-2)");
        Assert.Equal("null", page.Eval("document.querySelector(':target')"));
        Run(page, "history.go(1)");
        Assert.Equal("t", page.Eval("document.querySelector(':target').id"));
    }

    [Fact]
    public void An_entry_is_scrolled_to_where_it_was_left_unless_its_script_scrolls_it()
    {
        using Scripted.Page page = Open("<div style='height:5000px'></div>");
        Run(page, "scrollTo(0, 300); history.pushState('q', '', '#q'); scrollTo(0, 1000); history.back()");
        Assert.Equal("300", page.Eval("scrollY"));
        Run(page, "history.forward()");
        Assert.Equal("1000", page.Eval("scrollY"));
        Run(page, "history.scrollRestoration = 'manual'; scrollTo(0, 50); history.back()");
        Assert.Equal("300 auto", page.Eval("scrollY + ' ' + history.scrollRestoration"));
        Run(page, "history.forward()");
        Assert.Equal("300 manual", page.Eval("scrollY + ' ' + history.scrollRestoration"));
        Assert.Equal("manual", page.Eval("(history.scrollRestoration = 'bogus', history.scrollRestoration)"));
    }

    [Fact]
    public void Refused_calls_throw_as_in_Chrome()
    {
        using Scripted.Page page = Open();
        Assert.Equal(
            "TypeError: Failed to execute 'pushState' on 'History': 2 arguments required, but only 1 present.",
            page.Throws("history.pushState(null)")
        );
        Assert.Equal(
            "DataCloneError: Failed to execute 'pushState' on 'History': ()=>{} could not be cloned.",
            page.Throws("history.pushState(()=>{}, '')")
        );
        string address = WebAddress.OfFile(Path.Combine(_folder.Path, "page.html"));
        Assert.Equal(
            "SecurityError: Failed to execute 'pushState' on 'History': A history state object with URL 'https://example.com/' "
                + $"cannot be created in a document with origin 'null' and URL '{address}'.",
            page.Throws("history.pushState(null, '', 'https://example.com')")
        );
        Assert.StartsWith("SecurityError:", page.Throws("history.replaceState(null, '', 'other.html')"));
        Assert.StartsWith("SecurityError:", page.Throws("history.replaceState(null, '', 'http://[')"));
        Assert.Equal("TypeError: Illegal invocation", page.Throws("history.go.call({})"));
        Assert.Equal("1", page.Eval("history.length"));
        Assert.Equal(
            "{\"q\":1} null",
            page.Eval("JSON.stringify(new PopStateEvent('a', { state: { q: 1 } }).state) + ' ' + new PopStateEvent('a').state")
        );
    }

    [Fact]
    public void The_address_changes_two_hundred_times_in_ten_seconds_at_most()
    {
        using Scripted.Page page = Open();
        Run(page, "for (let i = 0; i < 260; i++) history.replaceState(i, '', '#' + i); location.hash = 'late'");
        Assert.Equal("199 #199", page.Eval("history.state + ' ' + location.hash"));
        page.Advance(10_000);
        Run(page, "for (let i = 0; i < 70; i++) history.pushState(i, '', '#p' + i)");
        Assert.Equal("50 69 #p69", page.Eval("[history.length, history.state, location.hash].join(' ')"));
    }
}
