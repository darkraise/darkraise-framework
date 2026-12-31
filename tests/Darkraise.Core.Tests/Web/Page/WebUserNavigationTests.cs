using System.Text;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// What the user began goes before what a page does by itself: loads, the way back, and the files of a page that is shown.
[Trait("Category", "Webview")]
public sealed class WebUserNavigationTests
{
    private const string Site = "https://site.test";
    private const string Goal = "https://goal.test/";

    private static WebNavigation To(string path) => new() { Address = Site + path };

    // The host goes wherever the page asks to, as a browser does.
    private static void Obey(NetworkPage page) => page.View.NavigationRequested += (_, e) => page.View.LoadAsync(e.Navigation!);

    [Theory]
    [InlineData("<script>setInterval(() => location.href = '/trap' + Math.random(), 100)</script>")]
    [InlineData("<script>setInterval(() => location.reload(), 100)</script>")]
    [InlineData("<form action=/trap><input name=a></form><script>setInterval(() => document.forms[0].submit(), 100)</script>")]
    [InlineData("<script>setInterval(() => history.back(), 100)</script>")]
    [InlineData("<meta http-equiv=refresh content='1;url=/trap'><script>0</script>")]
    public void A_page_does_not_stop_a_load_that_the_user_began(string markup)
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Site + "/first", "<title>First</title>")
            .Html(Site + "/page", $"<title>Page</title><a href='{Goal}'>go there</a>{markup}")
            .Html(Goal, "<title>Goal</title>")
            .Hold(Goal);
        foreach (bool isClicked in (bool[])[false, true])
        {
            using NetworkPage page = network.Page();
            page.Load(To("/first"));
            page.Load(To("/page"));
            Obey(page);

            if (isClicked)
                WebInteraction.Click(page.View, "a");
            else
                _ = page.View.LoadAsync(new WebNavigation { Address = Goal });
            page.Advance(1500);
            page.Advance(1500);
            Assert.Equal(isClicked ? [Goal] : [], page.Asked.Select(e => e.Location));
            network.LetGo(Goal);
            page.Settle();

            Assert.Equal("Goal", page.View.Title);
            network.Hold(Goal);
        }
    }

    [Theory]
    [InlineData("<a href=/b><b>go</b></a>", "https://site.test/b")]
    [InlineData("<a href='mailto:a@b.test'>go</a>", "mailto:a@b.test")]
    [InlineData("<a href='javascript:x()'>go</a>", null)]
    [InlineData("<a href='file:///c:/x.html'>go</a>", null)]
    [InlineData("<b>go</b>", null)]
    [InlineData("<a href=/b>go</a><script>oncontextmenu = e => e.preventDefault()</script>", "cancelled")]
    public void A_menu_of_the_host_knows_its_link(string markup, string? expected)
    {
        using NetworkPage page = new FakeNetwork().Html(Site + "/page", markup).Page();
        page.Load(To("/page"));
        var asked = new List<WebContextMenuEventArgs>();
        page.View.ContextMenuRequested += (_, e) => asked.Add(e);
        (float X, float Y) at = WebInteraction.At(page.View, "go", 0);

        WebInteraction.Move(page.View, at);
        WebInteraction.Down(page.View, at, button: WebPointerButton.Secondary);
        WebInteraction.Up(page.View, at, button: WebPointerButton.Secondary);

        Assert.Equal(expected == "cancelled" ? [] : [expected], asked.Select(e => e.Link));
        if (expected != "cancelled")
            Assert.Equal(expected, page.View.HoveredLink);
        asked.ForEach(e => e.OpenLink());
        Assert.Equal(asked.Count(e => e.Link is not null), page.Asked.Count);
    }

    [Fact]
    public void A_menu_opens_the_link_as_it_was_when_the_user_saw_it()
    {
        using NetworkPage page = new FakeNetwork()
            .Html(Site + "/page", "<a href=/shown>go</a><script>0</script>")
            .Html(Site + "/other", "<title>Other</title>")
            .Page();
        page.Load(To("/page"));
        WebContextMenuEventArgs? asked = null;
        page.View.ContextMenuRequested += (_, e) => asked = e;
        (float X, float Y) at = WebInteraction.At(page.View, "go", 0);
        WebInteraction.Move(page.View, at);
        WebInteraction.Down(page.View, at, button: WebPointerButton.Secondary);
        WebInteraction.Up(page.View, at, button: WebPointerButton.Secondary);

        page.Run("document.querySelector('a').href = 'https://other.test/'; document.querySelector('a').rel = 'noreferrer'");
        asked!.OpenLink();

        WebNavigationEventArgs to = Assert.Single(page.Asked);
        Assert.Equal((Site + "/shown", Site + "/shown", true), (asked.Link, to.Location, to.InBackground));
        Assert.Equal((Site + "/page", true), (to.Navigation!.Referrer, to.Navigation.IsUsers));

        page.Load(To("/other"));
        asked.OpenLink();
        Assert.Single(page.Asked);
    }

    [Fact]
    public void A_later_click_or_a_load_of_the_page_itself_does_give_way()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Site + "/page", "<p>press</p><script>onclick = () => location.href = '/other'</script>")
            .Html(Site + "/other", "<title>Other</title><script>0</script>")
            .Html(Goal, "<title>Goal</title>")
            .Hold(Goal);
        using NetworkPage page = network.Open(Site + "/page");
        Obey(page);
        _ = page.View.LoadAsync(new WebNavigation { Address = Goal });
        page.Advance(100);
        WebInteraction.Click(page.View, "p");
        page.Settle();
        Assert.Equal("Other", page.View.Title);

        page.Run($"location.href = '{Goal}'");
        page.Settle();
        page.Run("location.href = '/page'");
        page.Settle();
        Assert.Equal(Site + "/page", page.View.Address);
    }

    [Fact]
    public void A_page_cannot_hold_the_way_back()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Site + "/good", "<title>Good</title>")
            .Html(
                Site + "/trap",
                "<p>press</p><script>history.pushState(1, '', '#1'); onpopstate = () => history.pushState(1, '', '#1')</script>"
            )
            .Html(Site + "/hop", "<script>setTimeout(() => location.href = '/end', 50)</script>")
            .Html(Site + "/end", "<title>End</title>");
        using NetworkPage page = network.Open(Site + "/good");
        page.Load(To("/trap"));
        Assert.Equal(("/good /trap [/trap#1]", -2, 0), (page.Places, page.View.BackOffset, page.View.ForwardOffset));
        page.Go(page.View.BackOffset);
        Assert.Equal(("[/good] /trap /trap#1", 2), (page.Places, page.View.ForwardOffset));

        // Who chooses the entry itself gets it, and a page that the user did something on has its places.
        page.Go(1);
        Assert.Equal("/good /trap [/trap#1]", page.Places);
        int told = 0;
        page.View.HistoryChanged += (_, _) => told++;
        WebInteraction.Click(page.View, "p");
        Assert.Equal((-1, 1), (page.View.BackOffset, told));
        page.Run("history.pushState(2, '', '#2')");
        Assert.Equal(("/good /trap /trap#1 [/trap#2]", -1), (page.Places, page.View.BackOffset));

        page.Load(To("/hop"));
        page.Advance(60);
        page.Follow();
        Assert.Equal(
            ("/good /trap /trap#1 /trap#2 /hop [/end]", -2, true),
            (page.Places, page.View.BackOffset, page.View.CanGoBack)
        );
    }

    [Fact]
    public void Where_nothing_but_the_page_led_there_is_no_way_back()
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "/a", "<script>history.pushState(1, '', '#1')</script>");
        using NetworkPage page = network.Open(Site + "/a");

        Assert.Equal(("/a [/a#1]", false, 0), (page.Places, page.View.CanGoBack, page.View.BackOffset));
        Assert.Equal("2", page.Eval("history.length"));
    }

    [Fact]
    public void The_token_of_a_load_ends_with_it()
    {
        FakeNetwork network = new FakeNetwork()
            .Html(Site + "/page", "<title>Page</title><script>0</script>")
            .Give(Site + "/late.js", "text/javascript", "window.late = 'read'");
        using NetworkPage page = network.Page();
        using var source = new CancellationTokenSource();
        Task<WebLoadResult> load = page.View.LoadAsync(To("/page"), source.Token);
        page.Settle();
        Assert.True(load.Result.IsLoaded);

        source.Cancel();
        page.Run("const s = document.createElement('script'); s.src = '/late.js'; document.head.append(s)");
        page.Settle();
        Assert.Equal("read", page.Eval("window.late"));

        using var second = new CancellationTokenSource();
        load = page.View.LoadAsync(To("/page"), second.Token);
        second.Cancel();
        page.Settle();
        Assert.True(load.IsCanceled);
    }

    [Theory]
    [InlineData("C:calc.exe")]
    [InlineData("c:\\\\x\\\\y.exe")]
    public void A_web_page_does_not_name_a_drive(string address)
    {
        using NetworkPage page = new FakeNetwork().OpenHtml(
            $"<a href='{address.Replace("\\\\", "\\")}'>x</a><form action='{address.Replace("\\\\", "\\")}'></form><script>0</script>"
        );
        page.Run($"location.href = '{address}'");
        page.Settle();
        WebInteraction.Click(page.View, "a");
        page.Run("document.forms[0].submit()");
        page.Settle();

        Assert.Empty(page.Asked);
        Assert.Contains(
            page.Issues,
            issue =>
                issue.Kind == PageIssueKind.Html
                && issue.Message == "The form was not sent: a web page does not open a local file."
        );
        Assert.Contains(
            page.Issues,
            issue =>
                issue.Kind == PageIssueKind.File
                && issue.Message.EndsWith(ReportClassification.FileNotOpened, StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Markup_that_was_given_up_says_so_at_each_of_its_places()
    {
        using var folder = new TempFolder();
        FakeNetwork network = new FakeNetwork().Html(Site + "/a", "<title>a</title>");
        using NetworkPage page = network.Page(limits: new WebLimits { MaxResourceBytes = 1000 });
        _ = page.View.LoadHtml($"<p id=x>{new string('x', 600)}</p><script>0</script>", folder.Path);
        page.Settle();
        page.Run("location.hash = 'x'; location.hash = 'y'");
        page.Settle();
        page.Load(To("/a"));

        foreach (int by in (int[])[-1, -2, -3])
            Assert.StartsWith("The page cannot be shown again", page.Go(by)!.Reason);
    }

    [Fact]
    public void Markup_counts_once_for_all_its_places()
    {
        using var folder = new TempFolder();
        FakeNetwork network = new FakeNetwork().Html(Site + "/a", "<title>a</title>");
        using NetworkPage page = network.Page(limits: new WebLimits { MaxResourceBytes = 1000 });
        _ = page.View.LoadHtml($"<title>Markup</title><p>{new string('x', 300)}</p><script>0</script>", folder.Path);
        page.Settle();
        page.Run("location.hash = 'x'; location.hash = 'y'");
        page.Settle();
        page.Load(To("/a"));

        Assert.True(page.Go(-2)!.IsLoaded);
        Assert.Equal("Markup", page.View.Title);
    }
}
