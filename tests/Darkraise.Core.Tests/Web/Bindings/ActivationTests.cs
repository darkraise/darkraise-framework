using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// D11: leaving the page and writing the clipboard need a click or a key press of the user in the last five seconds.
[Trait("Category", "Webview")]
public sealed class ActivationTests
{
    private const string Body =
        "<a id=away href='other.html'>away</a><a id=here href='#end'>here</a><button id=b>b</button><div style='height:3000px'></div><p id=end>end</p>";

    private static (Scripted.Page Page, List<string> Left) Open()
    {
        Scripted.Page page = Scripted.Open(Body);
        var left = new List<string>();
        page.View.NavigationRequested += (_, e) => left.Add(e.Href);
        return (page, left);
    }

    [Theory]
    [InlineData("location.href = 'other.html'")]
    [InlineData("location = 'other.html'")]
    [InlineData("window.location = 'https://example.com/'")]
    [InlineData("document.location = 'other.html'")]
    [InlineData("location.search = '?q'")]
    [InlineData("location.assign('other.html')")]
    [InlineData("location.replace('other.html')")]
    [InlineData("location.reload()")]
    [InlineData("document.getElementById('away').click()")]
    [InlineData("location.href = 'other.html#end'")]
    public void Leaving_the_page_needs_the_user(string source)
    {
        (Scripted.Page page, List<string> left) = Open();
        using (page)
        {
            page.Eval(source);
            Assert.Empty(left);
            Assert.Contains(
                page.ScriptIssues,
                item => item.Message.EndsWith("was refused: no click or key press led to it.", StringComparison.Ordinal)
            );
            Assert.True(
                page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, 700, 500, WebPointerButton.Primary))
            );
            page.Eval(source);
            Assert.Single(left);
        }
    }

    [Theory]
    [InlineData("location.hash = 'end'")]
    [InlineData("location.href = '#end'")]
    [InlineData("document.getElementById('here').click()")]
    public void A_fragment_of_the_page_needs_no_activation(string source)
    {
        (Scripted.Page page, List<string> left) = Open();
        using (page)
        {
            page.Eval(source);
            page.View.Update();
            Assert.Equal("#end true", page.Eval("[location.hash, scrollY > 2000].join(' ')"));
            Assert.Empty(left);
            Assert.Empty(page.ScriptIssues);
        }
    }

    [Fact]
    public void The_users_own_click_on_a_fragment_link_sets_the_hash()
    {
        (Scripted.Page page, _) = Open();
        using (page)
        {
            page.View.FocusElement("#here");
            page.View.DispatchKey(new WebKeyEvent("Enter"));
            Assert.Equal("#end", page.Eval("location.hash"));
        }
    }

    private const string Copy =
        "var said; navigator.clipboard.writeText('text').then(() => said = 'written', e => said = e.name + ' ' + e.code);";

    private static string Written(Scripted.Page page)
    {
        page.Eval(Copy.Replace("var said; ", "(said = '', ", StringComparison.Ordinal).TrimEnd(';') + ")");
        page.View.Dom!.Engine.RunMicrotasks();
        return page.Eval("said");
    }

    public static TheoryData<WebKeyEvent, bool> Keys =>
        new()
        {
            { new WebKeyEvent("a"), true },
            { new WebKeyEvent("Enter"), true },
            { new WebKeyEvent("Escape"), false },
            { new WebKeyEvent("Shift", WebModifiers.Shift), false },
            { new WebKeyEvent("Control", WebModifiers.Control), false },
        };

    [Theory]
    [MemberData(nameof(Keys))]
    public void Keys_grant_activation_but_escape_and_modifiers(WebKeyEvent key, bool granted)
    {
        using Scripted.Page page = Scripted.Open(Body, "var said;");
        page.View.DispatchKey(key);
        Assert.Equal(granted ? "written" : "NotAllowedError 0", Written(page));
        Assert.Equal(granted ? "text" : null, page.Host.ClipboardText);
    }

    [Theory]
    [InlineData(WebPointerAction.Down, true)]
    [InlineData(WebPointerAction.Up, true)]
    [InlineData(WebPointerAction.Move, false)]
    [InlineData(WebPointerAction.Wheel, false)]
    [InlineData(WebPointerAction.Leave, false)]
    public void Buttons_grant_activation_and_moves_do_not(WebPointerAction action, bool granted)
    {
        using Scripted.Page page = Scripted.Open(Body, "var said;");
        page.View.DispatchPointer(new WebPointerEvent(action, 5, 5) { DeltaY = 10 });
        Assert.Equal(granted ? "written" : "NotAllowedError 0", Written(page));
    }

    [Fact]
    public void Activation_ends_after_five_seconds_and_with_the_page()
    {
        using Scripted.Page page = Scripted.Open(Body, "var said;");
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.Host.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("written", Written(page));
        page.Host.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal("NotAllowedError 0", Written(page));

        page.View.DispatchKey(new WebKeyEvent("a"));
        page.View.LoadHtml("<script>var said;</script>", AppContext.BaseDirectory);
        page.Host.RunUntilIdle();
        Assert.Equal("NotAllowedError 0", Written(page));
    }

    [Fact]
    public void Exec_command_copies_the_fields_selection()
    {
        using Scripted.Page page = Scripted.Open("<input id=i value='some text'>", "var i = document.getElementById('i');");
        Assert.Equal("false", page.Eval("(i.focus(), i.setSelectionRange(5, 9), document.execCommand('copy'))"));
        page.View.DispatchKey(new WebKeyEvent("Shift"));
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, 700, 500));
        Assert.Equal("true", page.Eval("(i.focus(), i.setSelectionRange(5, 9), document.execCommand('copy'))"));
        Assert.Equal("text", page.Host.ClipboardText);
    }

    [Fact]
    public void Exec_command_copies_what_a_script_wrote_into_the_selection()
    {
        using Scripted.Page page = Scripted.Open("<p id=a>Alpha beta</p><p>Gamma</p>", "var a = document.getElementById('a');");
        page.View.DispatchKey(new WebKeyEvent("a", WebModifiers.Control));
        Assert.Equal("true", page.Eval("(a.textContent = 'new text', document.execCommand('copy'))"));
        Assert.Equal("new text\nGamma", page.Host.ClipboardText);
        Assert.Equal("true", page.Eval("(a.innerHTML = 'some <b>more</b>', document.execCommand('copy'))"));
        Assert.Equal("some more\nGamma", page.Host.ClipboardText);
    }

    // The rest of the script then runs on a page that is gone.
    [Fact]
    public void A_host_may_take_the_page_away_while_a_script_runs()
    {
        Scripted.Page page = Scripted.Open(Body, "var b = document.getElementById('b');");
        var engine = page.View.Dom!.Engine;
        page.Host.AlertShown = _ => page.View.Dispose();
        page.View.DispatchKey(new WebKeyEvent("a"));
        var result = engine.Evaluate(
            "alert(0); location.href = 'other.html'; b.focus(); b.click(); b.scrollIntoView(); b.style.color = 'red'; localStorage.a = 1; "
                + "alert(1); scrollTo(0, 9); location.hash = 'x'; new Image().src = 'a.png'; "
                + "[getComputedStyle(b).color, b.offsetWidth, b.matches(':focus'), document.execCommand('copy')].join('|')"
        );
        Assert.Null(result.Error);
        Assert.Equal("|0|false|false", result.Value.ToString());
        Assert.Equal(["0"], page.Host.Alerts);
    }

    // One tab goes to one address: the last one the script gave, and one gesture is good for one navigation.
    [Fact]
    public void A_script_leaves_the_page_once_a_gesture()
    {
        using Scripted.Page page = Scripted.Open(Body);
        var left = new List<string>();
        page.View.NavigationRequested += (_, request) => left.Add(request.Href);
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.Eval("(() => { for (let i = 0; i < 100; i++) location.href = i + '.html'; })()");
        Assert.Equal(["99.html"], left);
        page.Eval("location.href = 'again.html'");
        Assert.Equal(["99.html"], left);
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.View.NavigationRequested += (_, _) => page.View.Unload();
        page.Eval("location.href = 'last.html'");
        Assert.Equal(["99.html", "last.html"], left);
        Assert.Null(page.View.Document);
    }

    [Fact]
    public void Alert_reaches_the_host()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Eval("[alert('hi'), alert(), alert(null), alert('x'.repeat(10000))]");
        page.Host.RunUntilIdle();
        Assert.Equal(["hi", "", "null"], page.Host.Alerts.Take(3));
        Assert.Equal(4097, page.Host.Alerts[3].Length);
    }

    [Fact]
    public void Alerts_without_the_user_are_few_however_often_they_are_closed()
    {
        using Scripted.Page page = Scripted.Open("", "setInterval(() => alert('again'), 1);");
        for (int i = 0; i < 100; i++)
        {
            page.Advance(5);
            page.Host.RunUntilIdle();
        }
        Assert.Equal(10, page.Host.Alerts.Count);
        Assert.Contains(
            page.ScriptIssues,
            item => item.Message == "The page showed 10 messages in a row: the rest are left out."
        );
        page.View.DispatchKey(new WebKeyEvent("a"));
        page.Advance(5);
        page.Host.RunUntilIdle();
        Assert.Equal(11, page.Host.Alerts.Count);
    }

    [Fact]
    public void Alerts_of_a_page_that_is_gone_are_not_shown()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Host.AlertShown = _ => page.View.Unload();
        var engine = page.View.Dom!.Engine;
        Assert.Equal("done", engine.Evaluate("alert(1); alert(2); 'done'").Value.ToString());
        Assert.Equal(["1"], page.Host.Alerts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_press_on_a_row_whose_change_takes_the_page_away_ends(bool disposes)
    {
        using Scripted.Page page = Scripted.Open(
            "<select id=s size=4 onchange=\"alert('x')\"><option>first<option>second</select>"
        );
        page.Host.AlertShown = _ =>
        {
            if (disposes)
                page.View.Dispose();
            else
                page.View.Unload();
        };
        (float x, float y) = WebInteraction.At(page.View, "second", 1);

        Assert.True(page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, x, y, WebPointerButton.Primary)));

        Assert.Equal(["x"], page.Host.Alerts);
    }

    // A scroll the script asks for afterwards goes from there, and stays.
    [Theory]
    [InlineData("low.focus({ preventScroll: true })", "0")]
    [InlineData("low.focus()", "2710")]
    [InlineData("(low.focus(), scrollTo(0, 0))", "0")]
    [InlineData("(location.hash = 'end', scrollBy(0, -1000))", "2020")]
    [InlineData("location.hash = 'end'", "3020")]
    public void What_a_script_goes_to_is_in_view_when_its_call_returns(string source, string expected)
    {
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><style>body { margin: 0 } button { display: block; height: 20px; border: 0 }</style><div style='height:3000px'></div><button id=low>b</button><p id=end style='margin:0;height:3000px'>end</p>"
                + "<script>const low = document.getElementById('low');</script>"
        );
        page.Eval($"({source}, 0)");
        Assert.Equal(expected, page.Eval("Math.round(scrollY)"));
        page.View.Update();
        Assert.Equal(expected, page.Eval("Math.round(scrollY)"));
    }

    [Theory]
    [InlineData("<a id=j href=\" JavaScript:log('ran%20' + 1)\">j</a>", "ran 1")]
    [InlineData("<a id=j href='java\nscript:log(2)' onclick='log(1)'>j</a>", "1 2")]
    [InlineData("<a id=j href='javascript:void(0)' onclick='log(1)'>j</a>", "1")]
    [InlineData("<a id=j href='javascript:log(1)' onclick='return false'>j</a>", "")]
    [InlineData("<a id=j href='javascript:Promise.resolve().then(() => log(3))'>j</a>", "3")]
    public void A_javascript_link_runs_its_code_in_the_page(string link, string expected)
    {
        using Scripted.Page page = Scripted.Open(link, "const said = []; const log = x => said.push(x);");
        var left = new List<string>();
        page.View.NavigationRequested += (_, e) => left.Add(e.Href);
        WebInteraction.Click(page.View, "#j");
        Assert.Equal(expected, page.Eval("said.join(' ')"));
        WebInteraction.Click(page.View, WebInteraction.Centre(page.View, "#j"), button: WebPointerButton.Middle);
        Assert.Equal(expected, page.Eval("said.join(' ')"));
        Assert.Empty(left);
        Assert.Empty(page.ScriptIssues);
    }

    // Chrome replaces the navigation a listener asked for with the link's own; what does not leave the page takes nothing
    // from it.
    [Theory]
    [InlineData("<button id=x onclick=\"location = 'to.html'\">x</button>", "to.html")]
    [InlineData("<button id=x onclick=\"document.location = 'to.html'\">x</button>", "to.html")]
    [InlineData("<a id=x href=link.html onclick=\"location.href = 'to.html'\">x</a>", "link.html")]
    [InlineData("<a id=x href=link.html onmouseup=\"location.href = 'to.html'\">x</a>", "link.html")]
    [InlineData("<a id=x href=link.html onclick=\"location.href = 'to.html'; return false\">x</a>", "to.html")]
    [InlineData("<a id=x href='#y' onclick=\"location.href = 'to.html'\">x</a>", "to.html")]
    public void One_click_leaves_the_page_once(string body, string expected)
    {
        using Scripted.Page page = Scripted.Open(body);
        var left = new List<string>();
        page.View.NavigationRequested += (_, e) => left.Add(e.Href);
        WebInteraction.Click(page.View, "#x");
        page.Settle();
        Assert.Equal([expected], left);
        Assert.Empty(page.ScriptIssues);
    }

    [Theory]
    [InlineData("location.search = '?q#r'", "")]
    [InlineData("location.search = ''", "")]
    [InlineData("location.port = 81", "")]
    [InlineData("location.protocol = 'https:'", "")]
    [InlineData("location.href = ''", "")]
    [InlineData("location.href = location.pathname", "")]
    [InlineData("document.querySelector('a').click()", "")]
    [InlineData("location.pathname = '/x y'", "/x y")]
    [InlineData("location.pathname = 'x?a#b'", "/x?a#b")]
    [InlineData("location.host = 'h.invalid/y'", "file://h.invalid")]
    public void A_part_of_the_address_leads_where_it_does_in_browsers(string source, string expected)
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", "<a href=''>x</a><script></script>");
        (WebPage page, _) = WebPages.Load(new ManualWebHost(), path);
        using (page)
        {
            var left = new List<string>();
            page.NavigationRequested += (_, e) => left.Add(e.Location);
            page.DispatchKey(new WebKeyEvent("a"));
            Assert.Null(page.Dom!.Engine.Evaluate(source).Error);
            Assert.Equal(
                [
                    expected.Length == 0 ? path
                    : expected[0] == '/' ? Path.GetFullPath(expected, folder.Path)
                    : expected + WebAddress.OfFile(path)["file://".Length..],
                ],
                left
            );
        }
    }

    [Theory]
    [InlineData("location.reload()")]
    [InlineData("location.href = location.href")]
    [InlineData("location.href = location.pathname")]
    public void A_page_whose_name_holds_an_escape_leads_back_to_itself(string source)
    {
        using var folder = new TempFolder();
        string path = folder.Write("b\u00e1o%20c\u00e1o #1.html", "<script></script>");
        (WebPage page, _) = WebPages.Load(new ManualWebHost(), path);
        using (page)
        {
            var left = new List<string>();
            page.NavigationRequested += (_, e) => left.Add(e.Location);
            page.DispatchKey(new WebKeyEvent("a"));
            Assert.Null(page.Dom!.Engine.Evaluate(source).Error);
            Assert.Equal([path], left);
        }
    }

    // The code is a task after the script that asked for it, and needs no click of the user.
    [Theory]
    [InlineData("j.click()")]
    [InlineData("location.href = 'javascript:log(2)'")]
    public void A_script_s_javascript_address_runs_after_it(string source)
    {
        using Scripted.Page page = Scripted.Open(
            "<a id=j href='javascript:log(2)'>j</a>",
            "const j = document.getElementById('j'); const said = []; const log = x => said.push(x);"
        );
        page.Eval($"({source}, log(1))");
        page.Settle();
        Assert.Equal("1 2", page.Eval("said.join(' ')"));
        Assert.Empty(page.ScriptIssues);
    }

    [Theory]
    [InlineData(true, "ReferenceError: nothing is not defined")]
    [InlineData(false, "Scripts do not run (the host turned them off).")]
    public void A_javascript_link_needs_no_script_element_and_is_reported_where_it_stands(bool runs, string message)
    {
        (WebPage page, _) = WebInteraction.Open(
            "\n<a id=j href='javascript:nothing()'>j</a>",
            new WebPageOptions { TextMeasurer = WebInteraction.Options().TextMeasurer, RunsScripts = runs }
        );
        using (page)
        {
            page.NavigationRequested += (_, _) => Assert.Fail("The link leaves the page.");
            WebInteraction.Click(page, "#j");
            PageReportItem item = Assert.Single(page.Report.Items);
            Assert.Equal(message, item.Message);
            Assert.Equal("2:1", item.Location);
        }
    }

    // Each run is a task of the page's, between which it paints and hears its input.
    [Fact]
    public void A_javascript_link_that_clicks_itself_leaves_the_page_its_time()
    {
        using Scripted.Page page = Scripted.Open("<a id=j href='javascript:n++; j.click(); j.click()'>j</a>", "var n = 0;");
        WebInteraction.Click(page.View, "#j");
        Assert.Equal("1", page.Eval("n"));
        page.Host.RunUntilIdle();
        Assert.Equal(page.Host.Now, page.View.NextWake);
        page.View.Update();
        Assert.Equal("3", page.Eval("n"));
        page.View.Unload();
        Assert.Null(page.View.NextWake);
    }
}
