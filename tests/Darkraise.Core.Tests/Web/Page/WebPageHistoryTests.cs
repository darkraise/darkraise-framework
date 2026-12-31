using System.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// The history across documents: one list for the life of the page, with the states and places of each of its entries.
[Trait("Category", "Webview")]
public sealed class WebPageHistoryTests
{
    private const string Log = """
        <script>
        const log = [];
        for (const type of ['popstate', 'hashchange']) addEventListener(type, e => log.push(type + ' ' + JSON.stringify(e.state)));
        </script>
        """;

    private static FakeNetwork Site()
    {
        var network = new FakeNetwork();
        foreach (string name in (string[])["a", "b", "c"])
            network.Html($"https://site.test/{name}", $"<title>{name}</title><div style='height:5000px'></div>{Log}");
        return network;
    }

    private static WebNavigation To(string path) => new() { Address = "https://site.test" + path };

    [Fact]
    public void A_title_without_an_end_is_cut_for_the_host_and_the_history()
    {
        FakeNetwork network = new FakeNetwork().Html(
            "https://site.test/long",
            "<title>\n a \t b </title><script>const long = 'y'.repeat(4094) + '\\u{1F600}'.repeat(4e5);</script>"
        );
        using NetworkPage page = network.Open("https://site.test/long");
        Assert.Equal("a b", page.View.Title);

        page.Run("document.title = long");
        page.Settle();

        Assert.Equal(new string('y', 4094) + "\U0001F600", page.View.Title);
        Assert.Equal(page.View.Title, page.View.History[^1].Title);
        page.Run("document.title = 'y' + long");
        Assert.Equal(new string('y', 4095), page.View.Title);
        page.Run("document.title = ' '.repeat(1e6) + 'z'");
        Assert.Equal("", page.View.Title);
    }

    [Fact]
    public void Documents_and_the_entries_of_scripts_stand_in_one_list()
    {
        FakeNetwork network = Site();
        using NetworkPage page = network.Page();
        int told = 0;
        page.View.HistoryChanged += (_, _) => told++;
        Assert.Equal(("", -1, false, false), (page.Places, page.View.HistoryIndex, page.View.CanGoBack, page.View.CanGoForward));
        page.Load(To("/a"));
        Assert.Equal(1, told);
        page.Run("history.pushState({ n: 1 }, '', '/a/one'); history.pushState([2, new Date(5)], '', '#two')");
        Assert.Equal(("/a /a/one [/a/one#two]", 2), (page.Places, told));
        page.Load(To("/b"));
        Assert.Equal("/a /a/one /a/one#two [/b]", page.Places);
        Assert.Equal("4", page.Eval("history.length"));
        Assert.Equal(["a", "a", "a", "b"], page.View.History.Select(entry => entry.Title));
        Assert.Equal((true, false), (page.View.CanGoBack, page.View.CanGoForward));

        // The document is loaded once, and then its entries are places in it.
        network.Html("https://site.test/a/one", $"<title>one</title>{Log}");
        Assert.True(page.Go(-1)!.IsLoaded);
        Assert.Equal(NetworkCacheMode.PreferKept, network.Requests[^1].CacheMode);
        Assert.Equal("/a /a/one [/a/one#two] /b", page.Places);
        Assert.Equal(
            "[2,\"1970-01-01T00:00:00.005Z\"] true",
            page.Eval("JSON.stringify(history.state) + ' ' + (history.state[1] instanceof Date)")
        );
        int asked = network.Requests.Count;
        Assert.Null(page.Go(-1));
        Assert.Equal("/a [/a/one] /a/one#two /b", page.Places);
        Assert.Equal("popstate {\"n\":1},hashchange undefined", page.Eval("log.join()"));
        Assert.Equal(asked, network.Requests.Count);
        Assert.Null(page.View.GoAsync(-2));
        Assert.Null(page.View.GoAsync(3));

        page.Load(To("/c"));
        Assert.Equal("/a /a/one [/c]", page.Places);
    }

    [Fact]
    public void Scripts_go_to_other_documents_through_the_host()
    {
        using NetworkPage page = Site().Open("https://site.test/a");
        page.Load(To("/b"));
        page.Load(To("/c"));
        page.Eval("history.go(-2)");
        page.Settle();
        WebNavigationEventArgs e = Assert.Single(page.Asked);
        Assert.Equal(("https://site.test/a", "https://site.test/a", false), (e.Href, e.Location, e.NewWindow));
        page.Follow();
        Assert.Equal("[/a] /b /c", page.Places);
        page.Eval("(history.go(5), history.back())");
        page.Settle();
        Assert.Empty(page.Asked);
        page.Eval("history.forward()");
        page.Settle();
        page.Follow();
        Assert.Equal("/a [/b] /c", page.Places);
    }

    [Fact]
    public void Going_back_scrolls_to_where_the_page_was_left()
    {
        using NetworkPage page = Site().Open("https://site.test/a");
        page.Eval("scrollTo(0, 1200)");
        page.Load(To("/b"));
        Assert.Equal("0", page.Eval("scrollY"));
        page.Go(-1);
        Assert.Equal("1200", page.Eval("scrollY"));
        page.Eval("history.scrollRestoration = 'manual'");
        page.Go(1);
        page.Go(-1);
        Assert.Equal("0 manual", page.Eval("scrollY + ' ' + history.scrollRestoration"));
    }

    // As in Chrome, a page that scripts make longer is scrolled on until something else scrolls it.
    [Fact]
    public void A_page_that_grows_is_scrolled_on_until_it_has_loaded()
    {
        FakeNetwork network = Site()
            .Html("https://site.test/list", "<body><script src=list.js></script><img id=i><script>i.src = 'late.png'</script>")
            .Give("https://site.test/list.js", "text/javascript", "onload = () => 0")
            .Hold("https://site.test/late.png");
        using NetworkPage page = network.Open("https://site.test/list");
        page.Eval("document.body.style.height = '4000px'");
        page.View.Update();
        page.Eval("scrollTo(0, 900)");
        page.Load(To("/b"));
        page.Go(-1);
        Assert.Equal("0", page.Eval("scrollY"));
        page.Eval("document.body.style.height = '800px'");
        page.View.Update();
        Assert.NotEqual("0", page.Eval("scrollY"));
        page.Eval("document.body.style.height = '4000px'");
        page.View.Update();
        Assert.Equal("900", page.Eval("scrollY"));
    }

    [Theory]
    [InlineData(NetworkCacheMode.Revalidate)]
    [InlineData(NetworkCacheMode.Reload)]
    public void A_reload_keeps_the_entry(NetworkCacheMode mode)
    {
        FakeNetwork network = Site();
        using NetworkPage page = network.Open("https://site.test/a");
        page.Load(To("/b"));
        page.Run("history.replaceState({ n: 1 }, ''); scrollTo(0, 700)");
        page.Load(To("/b") with { CacheMode = mode });
        Assert.Equal(("/a [/b]", mode), (page.Places, network.Requests[^1].CacheMode));
        Assert.Equal("1 700", page.Eval("history.state.n + ' ' + scrollY"));

        page.Eval("location.reload()");
        page.Follow();
        Assert.Equal(NetworkCacheMode.Revalidate, network.Requests[^1].CacheMode);
        Assert.Equal("1", page.Eval("history.state.n"));
        Assert.True(page.Go(0)!.IsLoaded);
        Assert.Equal(("/a [/b]", "1"), (page.Places, page.Eval("history.state.n")));

        // The same address again takes its place too, without what a script had put there.
        page.Load(To("/b"));
        Assert.Equal(("/a [/b]", "null"), (page.Places, page.Eval("history.state")));
    }

    [Fact]
    public void An_entry_can_take_the_place_of_another()
    {
        using NetworkPage page = Site().Open("https://site.test/a");
        page.Eval("location.replace('/b')");
        page.Follow();
        Assert.Equal("[/b]", page.Places);
        page.Load(To("/b#x"));
        page.Load(To("/b#y"));
        Assert.Equal("/b /b#x [/b#y]", page.Places);
        page.Eval("location.replace('#z')");
        Assert.Equal("/b /b#x [/b#z]", page.Places);
    }

    [Fact]
    public void A_form_is_sent_again_only_when_the_host_agrees()
    {
        FakeNetwork network = Site().Html("https://site.test/form", "<title>Sent</title><script>0</script>");
        using NetworkPage page = network.Page();
        page.Load(To("/form") with { Method = "POST", Body = "a=1"u8.ToArray(), ContentType = "text/plain" });
        Assert.Equal("Sent", page.View.Title);
        page.Load(To("/a"));

        Assert.True(page.View.GoAsync(-1)!.IsCanceled);
        Assert.Equal(["https://site.test/form"], page.Host.Resends);
        Assert.Equal("/form [/a]", page.Places);
        Assert.Equal(2, network.Requests.Count);

        page.Host.AllowsResend = true;
        Assert.True(page.Go(-1)!.IsLoaded);
        page.Eval("location.reload()");
        page.Follow();
        foreach (NetworkRequest sent in network.Requests.Skip(2))
        {
            Assert.Equal("POST a=1", $"{sent.Method} {Encoding.ASCII.GetString(sent.Body!.Value.Span)}");
            Assert.Equal([new NetworkHeader("Content-Type", "text/plain")], sent.Headers);
        }
        Assert.Equal((3, 4), (page.Host.Resends.Count, network.Requests.Count));
    }

    // The host's question is a box over its window: a page may not hold the user there.
    [Theory]
    [InlineData("setInterval(() => location.reload(), 10)", 0)]
    [InlineData("location = '/resend'", -1)]
    public void A_page_asks_once_to_send_a_form_again_until_the_user_acts(string script, int by)
    {
        FakeNetwork network = Site()
            .Html("https://site.test/form", $"<script>setTimeout(() => {{ {script} }})</script>")
            .Html("https://site.test/resend", "<script>setInterval(() => history.back(), 10)</script>");
        using NetworkPage page = network.Page();
        page.View.NavigationRequested += (_, e) => page.View.LoadAsync(e.Navigation!);
        page.Load(To("/form") with { Method = "POST", Body = "a=1"u8.ToArray() });
        Wait();
        Assert.Single(page.Host.Resends);

        for (int i = 0; i < 3; i++)
        {
            page.View.DispatchKey(new WebKeyEvent("a") { IsRepeat = i > 0 });
            Wait();
        }
        Assert.Equal(2, page.Host.Resends.Count);

        // The user's own reload asks each time.
        int asked = page.Host.Resends.Count;
        Assert.True(page.View.GoAsync(by)!.IsCanceled);
        Assert.True(page.View.GoAsync(by)!.IsCanceled);
        Assert.Equal(asked + 2, page.Host.Resends.Count);

        void Wait()
        {
            for (int i = 0; i < 20; i++)
            {
                page.Advance(10);
                page.Settle();
            }
        }
    }

    [Fact]
    public void A_form_that_is_not_kept_any_more_is_not_asked_about()
    {
        using NetworkPage page = Site()
            .Html("https://site.test/form", "x")
            .Page(limits: new WebLimits { MaxResourceBytes = 2000 });
        page.Load(To("/form") with { Method = "POST", Body = new byte[3000] });
        page.Load(To("/a"));

        page.Host.AllowsResend = true;
        Assert.Null(page.View.NavigationTo(-1));
        Assert.False(page.View.History[0].CanLoad);
        Assert.False(page.View.CanGo(-1));
        Assert.Equal(ResourceFailure.Refused, page.View.GoAsync(-1)!.Result.Failure);
        // Nor by the page itself, which would lose what it shows.
        page.Eval("history.back()");
        page.Settle();
        Assert.Empty(page.Asked);
        Assert.Contains(page.View.Report.Items, item => item.Message.Contains("not kept any more", StringComparison.Ordinal));
        Assert.Equal(("/form [/a]", "a"), (page.Places, page.View.Title));
        Assert.Empty(page.Host.Resends);
    }

    [Theory]
    [InlineData("https://site.test/done", null)]
    [InlineData("https://site.test/form", "GET")]
    public void A_form_whose_server_sent_the_page_on_is_not_sent_again(string answered, string? method)
    {
        FakeNetwork network = Site()
            .Give(
                "https://site.test/form",
                _ => new NetworkResponse(answered, 200, new MemoryStream("<title>Done</title>"u8.ToArray()))
                {
                    MediaType = "text/html",
                    Method = method,
                }
            );
        using NetworkPage page = network.Page();
        page.Load(To("/form") with { Method = "POST", Body = "a=1"u8.ToArray() });
        page.Go(0);
        Assert.Empty(page.Host.Resends);
        Assert.Equal((answered, "GET"), (network.Requests[^1].Address, network.Requests[^1].Method));
    }

    [Fact]
    public void A_page_that_could_not_be_loaded_has_an_entry()
    {
        FakeNetwork network = Site()
            .Fail("https://site.test/gone", NetworkFailure.HostNotFound, "Not found.")
            .Give("https://site.test/none", null, "", 204)
            .Give("https://site.test/file", "application/zip", "zip");
        using NetworkPage page = network.Open("https://site.test/a");
        page.Load(To("/none"));
        page.Load(To("/file")).Download!.Dispose();
        Assert.Equal("[/a]", page.Places);
        page.Load(To("/gone#x"));
        Assert.Equal(("/a [/gone#x]", "a"), (page.Places, page.View.Title));

        // Its document is still there behind the failure: nothing is loaded.
        int asked = network.Requests.Count;
        Assert.Null(page.Go(-1));
        Assert.Equal(("[/a] /gone#x", asked), (page.Places, network.Requests.Count));
        Assert.Equal("", page.Eval("log.join()"));
        Assert.Equal(NetworkFailure.HostNotFound, page.Go(1)!.NetworkFailure);
        Assert.Equal("/a [/gone#x]", page.Places);
        network.Html("https://site.test/gone", "<title>Back</title>");
        Assert.True(page.Go(0)!.IsLoaded);
        Assert.Equal(("/a [/gone#x]", "Back"), (page.Places, page.View.Title));
    }

    [Fact]
    public void Files_markup_and_web_pages_share_the_history()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<title>File</title><p id=x>");
        using NetworkPage page = Site().Page();
        Task<WebLoadResult> load = page.View.LoadAsync(path);
        page.Host.RunUntilIdle();
        page.View.ScrollToFragment("x");
        _ = page.View.LoadHtml("<title>Markup</title>", folder.Path);
        page.Host.RunUntilIdle();
        page.Load(To("/a"));
        Assert.Equal(["File", "File", "Markup", "a"], page.View.History.Select(entry => entry.Title));
        page.Go(-1);
        Assert.Equal(("Markup", "about:blank"), (page.View.Title, page.View.Address));
        page.Go(-1);
        Assert.Equal("File", page.View.Title);
        Assert.EndsWith("page.html#x", page.View.Address, StringComparison.Ordinal);
        Assert.Null(page.Go(-1));
        Assert.EndsWith("page.html", page.View.Address, StringComparison.Ordinal);
        _ = load;
    }

    // Scripts of a page without a network see their own document's entries, as they always did; its host goes anywhere.
    [Fact]
    public void Scripts_without_a_network_stay_in_their_document()
    {
        using var folder = new TempFolder();
        var host = new ManualWebHost();
        using var page = WebPage.Create(WebPages.Options(), host);
        var asked = new List<WebNavigationEventArgs>();
        page.NavigationRequested += (_, e) => asked.Add(e);
        foreach (string name in (string[])["a.html", "b.html"])
        {
            page.LoadAsync(folder.Write(name, $"<title>{name}</title><script>history.pushState(1, '', '#{name[0]}')</script>"));
            host.RunUntilIdle();
        }
        Assert.Equal((4, 3), (page.History.Count, page.HistoryIndex));
        Assert.Equal("2", page.Dom!.Engine.Evaluate("history.go(-2), history.length").Value.ToString());
        page.Update();
        Assert.Empty(asked);
        Assert.NotNull(page.GoAsync(-2));
        host.RunUntilIdle();
        // Where its script made an entry again, in place of those there were.
        Assert.Equal(("a.html", 2, 3), (page.Title, page.HistoryIndex, page.History.Count));
    }

    [Fact]
    public void The_list_and_what_it_keeps_have_a_limit()
    {
        var history = new PageHistory(maxBytes: 1000);
        HistoryEntry? first = null;
        for (int i = 0; i < 60; i++)
        {
            var entry = new HistoryEntry(new HistoryDocument()) { Posted = (new byte[300], "text/plain") };
            first ??= entry;
            history.Push(entry);
        }
        Assert.Equal((PageHistory.MaxEntries, 49), (history.Entries.Count, history.Index));
        Assert.False(history.Contains(first!));
        Assert.Equal(3, history.Entries.Count(entry => !entry.IsSpent));
        Assert.False(history.Current!.IsSpent);
        Assert.True(history.Entries.Sum(entry => entry.Bytes) <= 1000);
    }

    private const string Fields = """
        <form><input name=t value=m><input name=t><textarea name=a>x</textarea><input type=password name=p>
        <input name=off autocomplete=off><input type=checkbox name=c checked><input type=radio name=r value=1 checked>
        <input type=radio name=r value=2><select name=s><option>1<option>2</select><select name=m multiple><option>1<option>2<option>3</select>
        </form>
        """;

    private const string ReadsFields = """
        <script>
        const read = () => [...document.querySelectorAll('input:not([type]), textarea, [type=password]')].map(f => f.value).join('|')
          + ' ' + [...document.querySelectorAll('[type=checkbox], [type=radio]')].map(f => +f.checked).join('')
          + ' ' + [...document.querySelectorAll('option')].map(o => +o.selected).join('');
        document.title = read();
        </script>
        """;

    [Theory]
    [InlineData(false, "m|two|typed|| 001 01101")]
    [InlineData(true, "m||x|| 110 10000")]
    public void Fields_come_back_as_they_were_left(bool isUnkept, string expected)
    {
        FakeNetwork network = Site()
            .Give(
                "https://site.test/form",
                "text/html",
                Fields + ReadsFields,
                headers: isUnkept ? [("Cache-Control", "private, no-store")] : []
            );
        using NetworkPage page = network.Open("https://site.test/form");
        Assert.Equal("m||x|| 110 10000", page.View.Title);
        page.View.SetFieldValue(page.View.FieldOf("input:nth-of-type(2)")!, "two");
        page.View.SetFieldValue(page.View.FieldOf("textarea")!, "typed");
        page.View.SetFieldValue(page.View.FieldOf("[type=password]")!, "secret");
        page.View.SetFieldValue(page.View.FieldOf("[name=off]")!, "off");
        WebInteraction.Click(page.View, "[type=checkbox]");
        WebInteraction.Click(page.View, "[value='2']");
        page.View.SetSelectedIndex(page.View.FieldOf("[name=s]")!, 1);
        page.Run(
            "document.querySelector('[name=m]').options[0].selected = true; document.querySelector('[name=m]').options[2].selected = true"
        );
        page.Load(To("/a"));

        page.Go(-1);

        // The page's scripts find them so.
        Assert.Equal(expected, page.View.Title);
        page.Run("document.querySelector('form').reset()");
        Assert.Equal("m||x|| 110 10000", page.Eval("read()"));
    }

    private const string Login = "https://site.test/login";

    private const string Told = """
        <input name=t><script>history.replaceState({ secret: 1 }, '', '?kept')</script>
        """;

    private const string Told2 =
        "<input name=t><script>document.title = document.querySelector('input').value + history.state</script>";

    [Fact]
    public void A_page_of_another_origin_is_not_shown_at_the_places_of_the_page_before()
    {
        FakeNetwork network = Site();
        using NetworkPage page = network.Page();
        page.Load(To("/a"));
        page.Run("history.pushState(1, '', '/a2')");
        page.Load(To("/b"));
        network.Give(
            "https://site.test/a",
            _ => FakeNetwork.Answer("https://bank.test/", "text/html", "<title>Bank</title>"u8.ToArray())
        );
        page.Go(-2);
        Assert.Equal(("Bank", "https://bank.test/"), (page.View.Title, page.View.Address));

        network.Html("https://site.test/a2", "<title>Second</title>");
        Assert.NotNull(page.Go(1));
        Assert.Equal(("Second", "https://site.test/a2"), (page.View.Title, page.View.Address));
    }

    [Theory]
    [InlineData("https://other.test/login?kept")]
    [InlineData("http://site.test/login?kept")]
    [InlineData("https://site.test:8443/login?kept")]
    public void Another_origin_is_not_told_what_was_left_at_an_address(string answered)
    {
        FakeNetwork network = Site().Html(Login, Told);
        using NetworkPage page = network.Open(Login);
        page.View.SetFieldValue(page.View.FieldOf("input")!, "typed");
        page.Run("history.pushState('two', '', '#two')");
        page.Load(To("/a"));
        network.Give(Login + "?kept", _ => FakeNetwork.Answer(answered, "text/html", Encoding.UTF8.GetBytes(Told2)));

        page.Go(-1);
        Assert.Equal((answered, "null"), (page.View.Address, page.View.Title));

        // Its entry is its own: the one before is still the first site's, and its page is loaded.
        network.Html(Login + "?kept", Told2);
        page.Eval("history.back()");
        page.Settle();
        page.Follow();
        Assert.Equal(Login + "?kept", page.View.Address);
        Assert.Equal((0, 3), (page.View.HistoryIndex, page.View.History.Count));
        Assert.Equal("typed[object Object]", page.View.Title);
    }

    [Fact]
    public void Fields_come_back_at_another_address_of_the_origin()
    {
        FakeNetwork network = Site().Html(Login, Told2);
        using NetworkPage page = network.Open(Login);
        page.View.SetFieldValue(page.View.FieldOf("input")!, "typed");
        page.Load(To("/a"));
        network.Give(Login, _ => FakeNetwork.Answer("https://site.test/new", "text/html", Encoding.UTF8.GetBytes(Told2)));

        page.Go(-1);

        Assert.Equal(("https://site.test/new", "typednull"), (page.View.Address, page.View.Title));
    }

    [Theory]
    [InlineData("p.type = 'text'")]
    [InlineData("p.removeAttribute('type')")]
    [InlineData("p.setAttribute('TYPE', 'search')")]
    [InlineData("p.type = 'checkbox'; p.type = 'text'; p.value = 'secret'")]
    [InlineData("const c = p.cloneNode(true); c.type = 'text'; p.replaceWith(c)")]
    [InlineData("p.type = 'text'; p.replaceWith(p.cloneNode())")]
    [InlineData("p.type = 'text'; const d = document.importNode(p.parentNode, true); p.parentNode.replaceWith(d)")]
    [InlineData(
        "const i = document.createElement('input'); i.type = 'password'; i.name = 'p'; i.type = 'text'; i.value = 'secret'; p.replaceWith(i)"
    )]
    [InlineData("p.value = ''; p.type = 'text'; p.value = 'secret'")]
    public void What_was_a_password_once_is_not_kept(string script)
    {
        FakeNetwork network = Site()
            .Html(Login, "<title>x</title><form><input id=p name=p type=password></form><script>0</script>");
        using NetworkPage page = network.Open(Login);
        page.View.SetFieldValue(page.View.FieldOf("#p")!, "secret");
        page.Run(script);
        Assert.Equal("secret", page.Eval("document.querySelector('input').value"));
        page.Load(To("/a"));
        network.Html(Login, "<title>x</title><form><input name=p></form><input name=p type=search><script>0</script>");

        page.Go(-1);

        Assert.Equal("|", page.Eval("[...document.querySelectorAll('input')].map(i => i.value).join('|')"));
    }

    [Theory]
    [InlineData("p.type = 'password'")]
    [InlineData("p.type = 'password'; p.type = 'text'")]
    [InlineData("p.setAttribute('autocomplete', 'off')")]
    [InlineData("p.autocomplete = 'off'")]
    [InlineData("p.type = 'file'")]
    public void A_field_that_is_not_kept_does_not_move_the_others(string script)
    {
        FakeNetwork network = Site().Html("https://site.test/form", "<input name=x id=p><input name=x id=q><script>0</script>");
        using NetworkPage page = network.Open("https://site.test/form");
        page.View.SetFieldValue(page.View.FieldOf("#p")!, "secret");
        page.View.SetFieldValue(page.View.FieldOf("#q")!, "card");
        page.Run(script);
        page.Load(To("/a"));
        page.Go(-1);
        Assert.Equal("|card", page.Eval("p.value + '|' + q.value"));
    }

    [Fact]
    public void Every_cache_control_header_can_forbid_to_keep_fields()
    {
        foreach (
            (string Header, bool IsKept)[] headers in ((string, bool)[][])
                [
                    [("private", true), ("max-age=0, No-Store", false)],
                    [("private", true), ("x=\"no-store, y\"", true), ("no-store-x", true)],
                ]
        )
        {
            FakeNetwork network = Site()
                .Give(Login, "text/html", Told2, headers: [.. headers.Select(header => ("cache-control", header.Header))]);
            using NetworkPage page = network.Open(Login);
            page.View.SetFieldValue(page.View.FieldOf("input")!, "typed");
            page.Load(To("/a"));

            page.Go(-1);

            Assert.Equal(headers.All(header => header.IsKept) ? "typednull" : "null", page.View.Title);
        }
    }

    [Fact]
    public void Another_page_goes_on_from_an_entry_as_it_was_left()
    {
        WebOrigin other = WebOrigin.Of("https://other.test");
        FakeNetwork network = Site().Html(Login, Told2 + "<div style='height:5000px'></div>").Html(Login + "?kept", Told2);
        using NetworkPage page = network.Open("https://site.test/a");
        page.Load(To("/login") with { Initiator = new NetworkInitiator(other, other, false), Referrer = "https://other.test/x" });
        page.Eval("history.replaceState('state', '')");
        page.View.SetFieldValue(page.View.FieldOf("input")!, "typed");
        page.View.ScrollTo(null, 0, 500);
        Assert.Null(page.View.NavigationTo(1));
        Assert.Null(page.View.NavigationTo(-2));

        WebNavigation here = page.View.NavigationTo(0)!;
        page.View.SetFieldValue(page.View.FieldOf("input")!, "later");
        page.Eval("history.replaceState('later', '')");
        foreach (int _ in (int[])[1, 2])
        {
            using NetworkPage next = network.Page();
            Assert.True(next.Load(here).IsLoaded);

            NetworkRequest asked = network.Requests[^1];
            Assert.Equal(
                (Login, other, "https://other.test/x", NetworkCacheMode.Revalidate),
                (asked.Address, asked.Initiator!.Origin, asked.Referrer, asked.CacheMode)
            );
            Assert.Equal(("typedstate", "[/login]", "500"), (next.View.Title, next.Places, next.Eval("scrollY")));
            next.Eval("history.replaceState('changed', '')");
        }
        Assert.Equal("later", page.Eval("history.state"));

        page.Load(To("/b"));
        WebNavigation back = page.View.NavigationTo(-1)!;
        Assert.Equal((Login, NetworkCacheMode.PreferKept), (back.Address, back.CacheMode));
        using NetworkPage last = network.Page();
        last.Load(back);
        Assert.Equal("laterlater", last.View.Title);
        last.Load(To("/c"));
        last.Go(-1);
        Assert.Equal(("laterlater", "[/login] /c"), (last.View.Title, last.Places));
    }

    [Fact]
    public void Another_page_sends_a_form_again_only_when_the_host_agreed()
    {
        FakeNetwork network = Site();
        using NetworkPage page = network.Page();
        page.Load(To("/a") with { Method = "POST", Body = "a=1"u8.ToArray(), ContentType = "text/plain" });
        Assert.Null(page.View.NavigationTo(0));
        page.Host.AllowsResend = true;

        WebNavigation again = page.View.NavigationTo(0)!;
        using NetworkPage next = network.Page();
        next.Load(again);

        Assert.Equal(
            ("POST", "a=1"),
            (network.Requests[^1].Method, Encoding.ASCII.GetString(network.Requests[^1].Body!.Value.Span))
        );
        Assert.Equal((2, 0), (page.Host.Resends.Count, next.Host.Resends.Count));
        // From then on that page asks its own host.
        Assert.True(next.View.GoAsync(0)!.IsCanceled);
        Assert.Single(next.Host.Resends);
    }

    // Asked for by itself the last address would be the user's own wish, which it is not until the user says so.
    [Fact]
    public void An_address_that_led_into_the_local_network_is_asked_for_again_from_its_start()
    {
        const string Short = "https://site.test/short#x";
        FakeNetwork network = Site()
            .Give(
                "https://site.test/short",
                _ => NetworkResponse.Failed("http://router.test/reboot", NetworkFailure.RefusedLocalNetwork, "No.")
            );
        using NetworkPage page = network.Open("https://site.test/a");

        WebLoadResult refused = page.Load(new WebNavigation { Address = Short });
        Assert.Equal("http://router.test/reboot", refused.Address);
        Assert.Equal(Short, page.View.History[^1].Address);
        WebNavigation elsewhere = page.View.NavigationTo(0)!;
        page.Go(0);
        page.Go(-1);
        page.Go(1);
        using NetworkPage other = network.Page();
        other.Load(elsewhere);

        Assert.Equal(4, network.Asked.Count(asked => asked.StartsWith("https://site.test/short", StringComparison.Ordinal)));
        Assert.DoesNotContain(network.Asked, asked => asked.Contains("router", StringComparison.Ordinal));
    }

    [Fact]
    public void Another_origins_page_is_told_nothing_in_another_page_either()
    {
        FakeNetwork network = Site().Html(Login, Told2);
        using NetworkPage page = network.Open(Login);
        page.View.SetFieldValue(page.View.FieldOf("input")!, "typed");
        page.Eval("history.replaceState('state', '')");
        WebNavigation here = page.View.NavigationTo(0)!;
        network.Give(Login, _ => FakeNetwork.Answer("https://other.test/", "text/html", Encoding.UTF8.GetBytes(Told2)));

        using NetworkPage next = network.Page();
        next.Load(here);

        Assert.Equal(("https://other.test/", "null"), (next.View.Address, next.View.Title));
        Assert.Single(next.View.History);
    }
}
