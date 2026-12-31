using Darkraise.Scripting;
using Darkraise.Tests.Web.Images;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// A page of the web that appears before its files are there: when it does, the order of its scripts, what its late files
// change, and its end.
[Trait("Category", "Webview")]
public sealed class WebPageArrivalTests
{
    private const string Site = "https://site.test/";
    private const string Address = Site + "page";

    private static FakeNetwork Held(string html, params string[] held)
    {
        FakeNetwork network = new FakeNetwork().Html(Address, html);
        foreach (string file in held)
            network.Hold(Site + file);
        return network;
    }

    private static void Arrive(FakeNetwork network, NetworkPage page, string file)
    {
        network.LetGo(Site + file);
        page.Settle();
    }

    private static Task<WebLoadResult> Begin(NetworkPage page, string address = Address)
    {
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = address });
        page.Settle();
        return load;
    }

    [Fact]
    public void A_page_is_shown_once_the_sheets_of_its_head_and_their_imports_are_read()
    {
        FakeNetwork network = Held(
                "<link rel=stylesheet href=a.css><body><p>Text<link rel=stylesheet href=body.css><img src=i.png><script src=s.js></script>",
                "a.css",
                "b.css",
                "body.css",
                "i.png",
                "s.js"
            )
            .Give(Site + "a.css", "text/css", "@import 'b.css';")
            .Give(Site + "b.css", "text/css", "p { color: rgb(1, 2, 3) }")
            .Give(Site + "body.css", "text/css", "p { width: 100px }")
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 4))
            .Give(Site + "s.js", "text/javascript", "console.log('ran')");
        using NetworkPage page = network.Page();
        int completed = 0;
        page.View.Completed += (_, _) => completed++;
        Task<WebLoadResult> load = Begin(page);
        Assert.False(load.IsCompleted);
        Arrive(network, page, "a.css");
        Assert.False(load.IsCompleted);
        Arrive(network, page, "b.css");

        Assert.True(load.Result.IsLoaded);
        Assert.Equal((false, 0), (page.View.IsComplete, completed));
        Assert.Equal(new WebLoadProgress(WebLoadStage.LoadingFiles, Address, 121, null, 2, 5), page.View.Progress);
        Assert.Equal("rgb(1, 2, 3)", WebInteraction.Computed(page.View, "p", "color"));
        Assert.Null(page.View.NextWake);

        Arrive(network, page, "i.png");
        Arrive(network, page, "s.js");
        Assert.Empty(page.Log);
        Arrive(network, page, "body.css");
        Assert.Equal(["ran"], page.Log);
        Assert.Equal("100px", WebInteraction.Computed(page.View, "p", "width"));
        Assert.Equal(
            (true, 1, WebLoadProgress.None, null),
            (page.View.IsComplete, completed, page.View.Progress, page.View.NextWake)
        );
    }

    [Fact]
    public void A_page_does_not_wait_longer_than_its_time_for_a_sheet()
    {
        FakeNetwork network = Held("<link rel=stylesheet href=a.css><p>Text<script>console.log('ran')</script>", "a.css")
            .Give(Site + "a.css", "text/css", "p { color: rgb(1, 2, 3) }");
        using NetworkPage page = network.Page();
        Task<WebLoadResult> load = Begin(page);
        Assert.Equal(TimeSpan.FromSeconds(3), page.View.NextWake);
        page.Advance(2999);
        Assert.False(load.IsCompleted);
        page.Advance(1);
        Assert.True(load.Result.IsLoaded);
        Assert.Equal("rgb(0, 0, 0)", WebInteraction.Computed(page.View, "p", "color"));
        // The script stands behind the sheet.
        Assert.Empty(page.Log);
        Arrive(network, page, "a.css");
        Assert.Equal("rgb(1, 2, 3)", WebInteraction.Computed(page.View, "p", "color"));
        Assert.Equal(["ran"], page.Log);
        Assert.True(page.View.IsComplete);
    }

    [Fact]
    public void A_sheet_that_shows_nothing_or_that_a_script_put_there_holds_up_nothing()
    {
        FakeNetwork network = Held(
            "<link rel=preload as=style href=p.css><link rel=stylesheet media=print href=print.css>"
                + "<script>var l = document.createElement('link'); l.rel = 'stylesheet'; l.href = 's.css'; document.head.append(l)</script>"
                + "<script>console.log('ran')</script>",
            "p.css",
            "print.css",
            "s.css"
        );
        using NetworkPage page = network.Page();
        Assert.True(Begin(page).IsCompletedSuccessfully);
        Assert.Equal(["ran"], page.Log);
        Assert.False(page.View.IsComplete);
        Arrive(network, page, "p.css");
        Arrive(network, page, "s.css");
        Assert.True(page.View.IsComplete);
    }

    [Fact]
    public void Scripts_run_in_the_order_of_html_and_a_slow_one_holds_only_those_behind_it()
    {
        const string Tell = "tell(document.currentScript ? document.currentScript.id : 'module')";
        FakeNetwork network = Held(
            "<script>var tell = text => console.log(text + ' ' + document.readyState);"
                + "document.addEventListener('readystatechange', () => tell('state'));"
                + "document.addEventListener('DOMContentLoaded', () => tell('content'));"
                + "addEventListener('load', () => tell('load')); setTimeout(() => tell('timer'))</script>"
                + "<script id=deferred defer src=d.js></script>"
                + $"<script type=module>{Tell}</script>"
                + "<script id=async async src=a.js onload=\"tell('onload')\"></script>"
                + "<script id=slow src=s.js></script>"
                + $"<script id=last>{Tell}</script><img src=i.png onload=\"tell('image')\">",
            "s.js",
            "a.js",
            "d.js",
            "i.png"
        );
        foreach (string file in new[] { "s.js", "a.js", "d.js" })
            network.Give(Site + file, "text/javascript", Tell);
        network.Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 4));
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Equal(["timer loading"], page.Log);
        page.Log.Clear();
        Arrive(network, page, "a.js");
        Assert.Equal(["async loading", "onload loading"], page.Log);
        page.Log.Clear();
        Arrive(network, page, "s.js");
        Assert.Equal(["slow loading", "last loading", "state interactive"], page.Log);
        page.Log.Clear();
        Arrive(network, page, "d.js");
        Assert.Equal(["deferred interactive", "module interactive", "content interactive"], page.Log);
        page.Log.Clear();
        Arrive(network, page, "i.png");
        Assert.Equal(["image interactive", "state complete", "load complete"], page.Log);
        Assert.True(page.View.IsComplete);
    }

    [Fact]
    public void A_script_that_fails_is_told_of_once_and_the_next_one_runs()
    {
        FakeNetwork network = Held(
                "<script src=gone.js onerror=\"console.log('gone')\"></script><script src=C:/x.js onerror=\"console.log('refused')\"></script>"
                    + "<script src=bad.js></script><script>console.log('last')</script>",
                "gone.js"
            )
            .Give(Site + "bad.js", "text/javascript", "boom()");
        using NetworkPage page = network.Page();
        Begin(page);
        Arrive(network, page, "gone.js");
        Assert.Equal(["gone", "refused", "last"], page.Log);
        Assert.Equal(3, page.View.Report.Items.Sum(item => item.Count));
        Assert.Equal(3, page.View.IssueCount);
    }

    [Fact]
    public void A_script_may_take_out_put_in_and_lead_elsewhere_while_the_rest_waits()
    {
        FakeNetwork network = Held(
                "<body><script>document.getElementById('late').remove(); var s = document.createElement('script'); s.src = 'in.js';"
                    + "document.body.append(s); location.href = '/next'</script><script src=slow.js></script>"
                    + "<script id=late src=late.js></script>",
                "slow.js"
            )
            .Give(Site + "in.js", "text/javascript", "console.log('in ' + document.readyState)")
            .Give(Site + "slow.js", "text/javascript", "console.log('slow')")
            .Give(Site + "late.js", "text/javascript", "console.log('late')")
            .Html(Site + "next", "<title>Next</title>");
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Equal(["in loading"], page.Log);
        // Nobody has read the page that leads on by itself.
        Assert.True(page.Next.ReplacesEntry);
        Arrive(network, page, "slow.js");
        Assert.Equal(["in loading", "slow", "late"], page.Log);
        Assert.True(page.Follow().IsLoaded);
        Assert.Equal(("Next", "[/next]"), (page.View.Title, page.Places));
    }

    [Fact]
    public void Between_two_scripts_that_take_long_the_host_has_its_turn()
    {
        FakeNetwork network = new FakeNetwork().Html(
            Address,
            "<p>0</p><script>alert(1)</script><script>alert(2)</script><script>alert(3)</script><script>alert(4)</script>"
        );
        using NetworkPage page = network.Page();
        page.Host.AlertShown = _ => page.Host.Advance(TimeSpan.FromMilliseconds(5));
        var clock = page.Host;
        clock.AdvancePerCheck = TimeSpan.FromMilliseconds(3);
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address });
        clock.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);
        int first = clock.Alerts.Count;
        Assert.InRange(first, 1, 3);
        Assert.NotNull(page.View.Update());
        Assert.InRange(clock.Alerts.Count, first + 1, 4);
        page.Settle();
        Assert.Equal(["1", "2", "3", "4"], clock.Alerts);
    }

    [Fact]
    public void What_the_user_does_on_the_early_page_stays()
    {
        FakeNetwork network = Held(
                "<input id=name><p>Some words</p><div style='height: 5000px'></div><a href=/next>Next</a><img src=i.png>"
                    + "<link rel=stylesheet href=b.css><script src=s.js></script>",
                "i.png",
                "b.css",
                "s.js"
            )
            .Give(Site + "b.css", "text/css", "p { color: rgb(1, 2, 3) }")
            .Give(Site + "s.js", "text/javascript", "console.log(document.activeElement.id + ' ' + document.activeElement.value)")
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 4));
        using NetworkPage page = network.Page();
        Begin(page);
        WebInteraction.Click(page.View, "#name");
        page.View.DispatchTextInput("typed");
        page.View.ScrollBy(0, 300);
        foreach (string file in new[] { "b.css", "s.js", "i.png" })
            Arrive(network, page, file);
        Assert.Equal(["name typed"], page.Log);
        Assert.Equal((300f, "name"), (page.View.Update()?.ScrollY ?? 300, page.View.FocusedElement?.Id));
        Assert.Equal("typed", page.Eval("document.getElementById('name').value"));
        Assert.True(page.View.IsComplete);
    }

    [Theory]
    [InlineData(1000, 1100)]
    [InlineData(0, 0)]
    public void A_picture_that_gets_its_size_above_what_the_user_reads_does_not_move_it(int at, int then)
    {
        FakeNetwork network = Held(
                "<body style='margin: 0'><div><img src=i.png style='display: block'></div><p style='height: 700px; margin: 0'>a</p>"
                    + "<div><p style='height: 700px; margin: 0'>b</p><p style='height: 3000px; margin: 0'>c</p></div>",
                "i.png"
            )
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 100));
        using NetworkPage page = network.Page();
        Begin(page);
        page.View.ScrollBy(0, at);
        page.Settle();
        Arrive(network, page, "i.png");
        Assert.Equal(then, page.View.Frame!.ScrollY);
    }

    [Theory]
    [InlineData(false, 3000)]
    [InlineData(true, 10)]
    public void The_place_that_the_address_names_is_kept_until_the_user_scrolls(bool scrolls, int then)
    {
        FakeNetwork network = Held(
                "<body style='margin: 0'><div style='height: 100px'></div><img src=i.png style='display: block'>"
                    + "<p id=x style='height: 590px; margin: 0'>x</p><img src=j.png style='display: block'>",
                "i.png",
                "j.png"
            )
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 2900))
            .Give(Site + "j.png", "image/png", WebImageStoreTests.Png(8, 400));
        using NetworkPage page = network.Page();
        Begin(page, Address + "#x");
        // As far as the page is long.
        Assert.Equal(90, page.View.Frame!.ScrollY);
        if (scrolls)
            page.View.ScrollBy(0, -80);
        Arrive(network, page, "i.png");
        Arrive(network, page, "j.png");
        Assert.Equal(then, page.View.Frame!.ScrollY);
    }

    [Fact]
    public void Scripts_that_never_end_are_stopped_and_the_page_is_there()
    {
        FakeNetwork network = new FakeNetwork().Html(
            Address,
            "<p>Text</p>" + string.Concat(Enumerable.Repeat("<script>for (;;);</script>", 5))
        );
        using NetworkPage page = network.Page();
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(300);
        Task<WebLoadResult> load = page.View.LoadAsync(new WebNavigation { Address = Address });
        for (int turn = 0; turn < 10; turn++)
        {
            page.Host.RunUntilIdle();
            page.View.Update();
        }
        Assert.True(load.IsCompletedSuccessfully);
        Assert.NotNull(page.View.Dom!.Engine.StoppedBy);
        Assert.True(page.View.IsComplete);
    }

    [Fact]
    public void Back_scrolls_on_to_where_the_page_was_while_its_pictures_come()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Address, "<body style='margin: 0'><input name=n><img src=i.png style='display: block'>")
            .Html(Site + "next", "<p>Next")
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 3000));
        using NetworkPage page = network.Open(Address);
        page.Settle();
        WebInteraction.Click(page.View, "input");
        page.View.DispatchTextInput("typed");
        page.View.ScrollBy(0, 1200);
        page.Load(new WebNavigation { Address = Site + "next" });
        network.Hold(Site + "i.png");
        page.Go(-1);
        Assert.Equal(0, page.View.Frame!.ScrollY);
        Assert.Equal(WebLoadStage.LoadingFiles, page.View.Progress.Stage);
        Arrive(network, page, "i.png");
        page.View.Update();
        Assert.Equal(1200, page.View.Frame!.ScrollY);
        Assert.Equal("typed", page.View.FieldOf(WebInteraction.Element(page.View, "input"))!.Value);
    }

    [Fact]
    public void A_stop_ends_the_rest_and_keeps_the_page()
    {
        FakeNetwork network = Held(
            "<meta http-equiv=refresh content='0;url=/next'><p>Text<img src=i.png onerror=\"console.log('no image')\">"
                + "<script src=s.js></script><script>console.log('last'); onload = () => console.log('load')</script>",
            "i.png",
            "s.js"
        );
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Empty(page.Log);
        page.View.StopLoading();
        page.Settle();
        Assert.Equal(["no image", "last", "load"], page.Log);
        Assert.Equal((true, WebLoadProgress.None), (page.View.IsComplete, page.View.Progress));
        page.Advance(5000);
        Assert.Empty(page.Asked);
        page.Run("new Image().src = '/more.png'");
        page.Settle();
        Assert.Equal(Site + "more.png", network.Asked.Last());
    }

    [Fact]
    public void A_refresh_counts_from_when_the_page_is_there()
    {
        FakeNetwork network = Held("<meta http-equiv=refresh content='1;url=/next'><img src=i.png>", "i.png");
        using NetworkPage page = network.Page();
        Begin(page);
        page.Advance(5000);
        Assert.Empty(page.Asked);
        Arrive(network, page, "i.png");
        page.Advance(999);
        Assert.Empty(page.Asked);
        page.Advance(1);
        Assert.Equal(Site + "next", page.Next.Address);
    }

    [Fact]
    public void Another_load_that_begins_meanwhile_leaves_the_page_until_it_is_there()
    {
        FakeNetwork network = Held("<title>One</title><img src=i.png><script src=s.js></script>", "i.png", "s.js", "empty", "two")
            .Give(Site + "s.js", "text/javascript", "console.log('ran')")
            .Give(Site + "empty", null, "", status: 204)
            .Html(Site + "two", "<title>Two</title>");
        using NetworkPage page = network.Page();
        Begin(page);
        WebLoadProgress first = page.View.Progress;
        Task<WebLoadResult> empty = Begin(page, Site + "empty");
        Assert.Equal(WebLoadStage.Waiting, page.View.Progress.Stage);
        Arrive(network, page, "s.js");
        Assert.Equal(["ran"], page.Log);
        Arrive(network, page, "empty");
        Assert.False(empty.Result.IsLoaded);
        Assert.Equal(first with { FilesRead = 1 }, page.View.Progress);

        Task<WebLoadResult> two = Begin(page, Site + "two");
        Arrive(network, page, "two");
        Assert.True(two.Result.IsLoaded);
        Assert.Equal(("Two", true, WebLoadProgress.None), (page.View.Title, page.View.IsComplete, page.View.Progress));
        Assert.True(network.Tokens[1].IsCancellationRequested);
        network.LetGo(Site + "i.png");
        page.Settle();
        Assert.Equal(("Two", true), (page.View.Title, page.View.IsComplete));
    }

    [Fact]
    public void A_stop_of_another_load_ends_what_the_page_still_reads()
    {
        FakeNetwork network = Held("<title>One</title><img src=i.png>", "i.png", "two");
        using NetworkPage page = network.Page();
        Begin(page);
        Task<WebLoadResult> two = Begin(page, Site + "two");
        page.View.StopLoading();
        page.Settle();
        Assert.True(two.IsCanceled);
        Assert.Equal(("One", true, WebLoadProgress.None), (page.View.Title, page.View.IsComplete, page.View.Progress));
    }

    [Fact]
    public void What_arrives_while_a_message_is_shown_waits_for_the_script()
    {
        FakeNetwork network = Held(
                "<script>alert('wait'); console.log('first')</script><script src=s.js></script><img src=i.png>",
                "s.js",
                "i.png"
            )
            .Give(Site + "s.js", "text/javascript", "console.log('second')")
            .Give(Site + "i.png", "image/png", WebImageStoreTests.Png(8, 4));
        using NetworkPage page = network.Page();
        page.Host.AlertShown = _ =>
        {
            network.LetGo(Site + "s.js");
            network.LetGo(Site + "i.png");
            page.Host.RunUntilIdle();
            Assert.Null(page.View.Update());
            page.View.StopLoading();
            Assert.Empty(page.Log);
        };
        Begin(page);
        Assert.Equal(["first", "second"], page.Log);
        Assert.True(page.View.IsComplete);
    }

    [Theory]
    [InlineData("console.log('long')", "long", null)]
    [InlineData("\n\n  boom()", null, "s.js:3:3")]
    [InlineData("\n var 1", null, "s.js:2:6")]
    public void A_long_script_is_read_apart_and_ends_as_a_short_one(string code, string? logged, string? failed)
    {
        string text = code + "\n/*" + new string('x', 20_000) + "*/";
        FakeNetwork network = new FakeNetwork()
            .Html(Address, "<script src=s.js></script><script>console.log('after')</script>")
            .Give(Site + "s.js", "text/javascript", text);
        using NetworkPage page = network.Page();
        Begin(page);
        Assert.Equal(logged is null ? ["after"] : new[] { logged, "after" }, page.Log);
        Assert.Equal(failed, page.View.Report.Items.SingleOrDefault()?.Location);
        Assert.True(page.View.IsComplete);
    }

    // One that is slow to come holds a dozen long ones behind it.
    [Theory]
    [InlineData("console.log('slow')", 13)]
    [InlineData("held = []; for (;;) held.push('x'.repeat(15000) + held.length)", 0)]
    public void Code_that_waits_for_its_turn_has_a_limit_and_is_let_go(string slow, int ran)
    {
        const int Limit = 32 * 1024 * 1024;
        FakeNetwork network = Held(
                "<script src=slow.js></script>"
                    + string.Concat(Enumerable.Range(0, 12).Select(i => $"<script src=long.js?{i}></script>")),
                "slow.js"
            )
            .Give(Site + "slow.js", "text/javascript", slow);
        string code = string.Concat(Enumerable.Range(0, 1000).Select(i => $"function f{i}(a, b) {{ return a * b + {i} }}\n"));
        for (int i = 0; i < 12; i++)
            network.Give(Site + "long.js?" + i, "text/javascript", $"console.log('{i}');{code}");
        using NetworkPage page = network.Page(limits: new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = Limit } });
        Begin(page);

        (int scripts, long bytes) = page.View.Ahead;
        Assert.Equal(13, scripts);
        // The two that are read at once when the limit is passed come on top.
        Assert.InRange(bytes, Limit / 8, Limit / 8 * 3);
        Assert.Empty(page.Log);

        Arrive(network, page, "slow.js");
        page.Settle();

        Assert.Equal((0, 0L), page.View.Ahead);
        Assert.Equal(new[] { "slow" }.Concat(Enumerable.Range(0, 12).Select(i => $"{i}")).Take(ran), page.Log);
    }

    [Fact]
    public void A_script_that_was_written_and_has_run_is_let_go()
    {
        using NetworkPage page = Held(
                "<script>n = 0; function next() { n++; if (n < 300) document.write('<script>next()</scr' + 'ipt>');"
                    + "document.currentScript.remove() }</script><script>next()</script><script src=late.js></script>",
                "late.js"
            )
            .Page();
        Begin(page);
        for (int i = 0; i < 100 && page.Eval("n") != "300"; i++)
            page.Settle();

        Assert.Equal("300", page.Eval("n"));
        Assert.Equal(1, page.View.Ahead.Scripts);
        Assert.True(page.View.Dom!.Engine.Realm.Heap.LiveBytes() < 4 * 1024 * 1024);
    }

    [Fact]
    public void A_sheet_that_a_script_made_up_holds_no_script_however_many_there_were()
    {
        FakeNetwork network = Held(
                "<body><script>s = document.head.appendChild(document.createElement('style'));"
                    + "function name(round) { s.textContent = Array.from({ length: 300 }, (_, i) => `@import '${round}-${i}.css';`).join('');"
                    + "getComputedStyle(document.body).color; if (round < 5) setTimeout(name, 0, round + 1);"
                    + "else { s.textContent = '@import \"held.css\";'; getComputedStyle(document.body).color; console.log('named') } }"
                    + "name(0)</script><script src=late.js></script>",
                "late.js",
                "held.css"
            )
            .Give(Site + "late.js", "text/javascript", "console.log('late')");
        using NetworkPage page = network.Page();
        Begin(page);
        for (int i = 0; i < 100 && page.Log.Count == 0; i++)
            page.Advance(10);
        Assert.Equal(["named"], page.Log);
        Assert.Contains(Site + "held.css", network.Asked);

        Arrive(network, page, "late.js");

        Assert.Equal(["named", "late"], page.Log);
    }

    [Fact]
    public void Many_scripts_that_each_write_one_run_in_their_order()
    {
        const int Count = 1000;
        FakeNetwork network = Held(
            "<script>ran = 0; seen = 0; function turn(i) { if (ran++ === 2 * i) seen++; document.write(`<script>if (ran++ === 2 * ${i} + 1) seen++</scr` + `ipt>`) }</script>"
                + string.Concat(Enumerable.Range(0, Count).Select(i => $"<script>turn({i})</script>")),
            "never.js"
        );
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Address });
        page.Settle();

        Assert.Equal("2000", page.Eval("seen"));
    }

    // Each layout takes a good part of the time, on a clock that goes on whenever it is read.
    [Theory]
    [InlineData("setInterval(turn, 10)", "", true)]
    [InlineData("setInterval(turn, 10)", "<script src=never.js></script>", true)]
    [InlineData("function next() { turn(); document.write('<script>next()</scr' + 'ipt>') } next()", "", true)]
    [InlineData("turn()", "<script>turn()</script><script>turn()</script><script src=never.js></script>", false)]
    public void The_layouts_that_scripts_bring_are_their_time_but_for_the_first_ones(string script, string rest, bool isTooMuch)
    {
        FakeNetwork network = Held(
            "<body>"
                + string.Concat(Enumerable.Repeat("<p>Text of more words than one line of the body holds</p>", 2000))
                + $"<script>n = 0; function turn() {{ document.body.style.width = 200 + ++n % 50 + 'px' }}</script><script>{script}</script>{rest}",
            "never.js"
        );
        using NetworkPage page = network.Page();
        page.View.LoadAsync(new WebNavigation { Address = Address });
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(4);
        TimeSpan end = page.Host.Now + TimeSpan.FromSeconds(60);
        while (page.Host.Now < end)
        {
            page.Host.RunUntilIdle();
            page.Advance(10);
        }

        Assert.Equal(
            isTooMuch,
            page.Issues.Any(issue => issue.Message.Contains("more than half of the time", StringComparison.Ordinal))
        );
    }
}
