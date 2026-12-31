using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// confirm, prompt, open and print: what reaches the host, when, and what is refused.
[Trait("Category", "Webview")]
public class WindowDialogTests
{
    private const string Click = "addEventListener('click', () => { log.push(run()); }); var log = [];";

    private static void ClickAt(WebPage page, float x = 5, float y = 5)
    {
        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, x, y, WebPointerButton.Primary));
        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, x, y, WebPointerButton.Primary));
    }

    [Fact]
    public void A_host_that_does_not_ask_cancels()
    {
        IWebHost host = new SteppedHost();
        Assert.False(host.ShowConfirm("a"));
        Assert.Null(host.ShowPrompt("a", "b"));
    }

    [Fact]
    public void Confirm_and_prompt_give_the_answer()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal("false,null", page.Eval("[confirm('a'), String(prompt('b', 'c'))]"));
        page.Host.ConfirmAnswer = message => message == "yes?";
        page.Host.PromptAnswer = (message, text) => message + text + "!";
        Assert.Equal(
            "true|false|q7!|undefined!",
            page.Eval("[confirm('yes?'), confirm(), prompt('q', 7), prompt(undefined, 'undefined')].join('|')")
        );
        Assert.Equal(["a", "yes?", ""], page.Host.Confirms);
        Assert.Equal([("b", "c"), ("q", "7"), ("", "undefined")], page.Host.Prompts);
    }

    [Fact]
    public void What_a_prompt_shows_and_gives_is_bounded()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Host.PromptAnswer = (_, _) => new string('y', 65_535) + "\U0001F600";
        Assert.Equal("65535", page.Eval("prompt('x'.repeat(10000), 'z'.repeat(100000)).length"));
        (string message, string text) = Assert.Single(page.Host.Prompts);
        Assert.Equal((4097, 65_536), (message.Length, text.Length));
    }

    [Fact]
    public void Questions_and_messages_share_their_limit()
    {
        using Scripted.Page page = Scripted.Open("");
        page.Host.ConfirmAnswer = _ => true;
        page.Host.PromptAnswer = (_, _) => "x";
        page.Eval("(() => { for (let i = 0; i < 4; i++) { alert(1); confirm(2); prompt(3); } })()");
        Assert.Equal((4, 3, 3), (page.Host.Alerts.Count, page.Host.Confirms.Count, page.Host.Prompts.Count));
        Assert.Equal("false,null", page.Eval("[confirm(), String(prompt())]"));
        Assert.Contains(
            page.ScriptIssues,
            item => item.Message.StartsWith("The page showed 10 messages in a row", StringComparison.Ordinal)
        );
        page.View.DispatchKey(new WebKeyEvent("a"));
        Assert.Equal("true", page.Eval("confirm()"));
    }

    [Fact]
    public void Time_and_input_in_a_question_wait_as_in_a_message()
    {
        using Scripted.Page page = Scripted.Open("<p>text", "var log = []; addEventListener('keydown', () => log.push('key'));");
        page.Host.ConfirmAnswer = _ =>
        {
            page.Host.Advance(TimeSpan.FromMinutes(5));
            page.View.DispatchKey(new WebKeyEvent("a"));
            Assert.Null(page.View.Update());
            return true;
        };
        Assert.Equal("true,after", page.Eval("[confirm('?'), log.push('after') && log.join()]"));
        page.Settle();
        Assert.Equal("after,key", page.Eval("log.join()"));
    }

    [Fact]
    public void A_page_that_is_gone_asks_nothing()
    {
        using Scripted.Page page = Scripted.Open("");
        var engine = page.View.Dom!.Engine;
        page.Host.AlertShown = _ => page.View.Unload();
        Assert.Equal("false null", engine.Evaluate("alert(1); confirm(2) + ' ' + prompt(3)").Value.ToString());
        Assert.Empty(page.Host.Confirms);
        Assert.Empty(page.Host.Prompts);
    }

    [Fact]
    public void Open_asks_the_host_once_for_a_click()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Click + "var run = () => [open('https://a.test/x y'), open('https://b.test/')].join('|');"
        );
        var asked = new List<(string, bool)>();
        page.View.NavigationRequested += (_, e) =>
        {
            Assert.False(page.View.Dom!.Engine.IsBusy);
            asked.Add((e.Location, e.NewWindow));
        };
        ClickAt(page.View);
        Assert.Equal("|", page.Eval("log.join()"));
        Assert.Equal([("https://a.test/x%20y", true)], asked);
        Assert.Contains(
            page.ScriptIssues,
            item => item.Message == "window.open('https://b.test/') was refused: no click or key press led to it."
        );
    }

    [Fact]
    public void Open_leads_where_a_link_for_a_new_window_does()
    {
        using var folder = new TempFolder();
        string path = folder.Write("a.html", "<script></script>");
        (WebPage page, _) = WebPages.Load(new ManualWebHost(), path);
        using (page)
        {
            var asked = new List<(string, bool)>();
            page.NavigationRequested += (_, e) => asked.Add((e.Location, e.NewWindow));
            foreach (string address in new[] { "b.html#x", "#y", "mailto:a@b.c" })
            {
                page.DispatchKey(new WebKeyEvent("a"));
                Assert.Null(page.Dom!.Engine.Evaluate($"open('{address}', 'name', 'width=100')").Error);
                page.Update();
            }
            Assert.Equal(
                [(Path.Combine(folder.Path, "b.html") + "#x", true), (path + "#y", true), ("mailto:a@b.c", true)],
                asked
            );
        }
    }

    [Theory]
    [InlineData("open()", "window.open('') was refused: it names no page to open.")]
    [InlineData("open('about:blank')", "window.open('about:blank') was refused: it names no page to open.")]
    [InlineData("open('javascript:log.push(1)')", "window.open('javascript:log.push(1)') was refused: it names no page to open.")]
    public void Open_without_a_page_is_refused(string source, string issue)
    {
        using Scripted.Page page = Scripted.Open("", "var log = [];");
        page.View.NavigationRequested += (_, _) => Assert.Fail("No page is named.");
        page.View.DispatchKey(new WebKeyEvent("a"));
        Assert.Equal("null", page.Eval(source));
        page.Settle();
        Assert.Equal("", page.Eval("log.join()"));
        Assert.Contains(page.ScriptIssues, item => item.Message == issue);
    }

    [Fact]
    public void Open_in_the_pages_own_window_leaves_it()
    {
        using Scripted.Page page = Scripted.Open("");
        var asked = new List<(string, bool)>();
        page.View.NavigationRequested += (_, e) => asked.Add((e.Location, e.NewWindow));
        page.View.DispatchKey(new WebKeyEvent("a"));
        Assert.Equal("true", page.Eval("open('https://a.test/', '_self') === window"));
        page.Settle();
        Assert.Equal([("https://a.test/", false)], asked);
        Assert.Equal(
            "SyntaxError: Failed to execute 'open' on 'Window': Unable to open a window with invalid URL 'http://['.",
            page.Throws("open('http://[')")
        );
    }

    [Fact]
    public void Print_asks_the_host_once_for_a_click()
    {
        using Scripted.Page page = Scripted.Open("", Click + "var run = () => { print(); print(); };");
        int asked = 0;
        page.View.PrintRequested += (_, _) => asked++;
        page.Eval("print()");
        page.Settle();
        Assert.Equal(0, asked);
        ClickAt(page.View);
        Assert.Equal(1, asked);
        ClickAt(page.View);
        Assert.Equal(2, asked);
        Assert.Contains(
            page.ScriptIssues,
            item => item.Message == "window.print() was refused: a click or a key press prints the page once."
        );
    }

    [Fact]
    public void A_page_shows_no_message_while_it_is_printed()
    {
        using Scripted.Page page = Scripted.Open("", Click + "var run = () => print();");
        page.View.PrintRequested += (_, _) => page.Eval("alert('a')");
        ClickAt(page.View);
        Assert.Empty(page.Host.Alerts);
        page.Eval("alert('b')");
        Assert.Equal(["b"], page.Host.Alerts);
    }

    [Fact]
    public void Print_without_a_listener_is_reported()
    {
        using Scripted.Page page = Scripted.Open("", Click + "var run = () => print();");
        ClickAt(page.View);
        Assert.Contains(page.ScriptIssues, item => item.Message == "window.print() did nothing: the page's host does not print.");
    }
}
