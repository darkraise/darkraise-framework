using Darkraise.Layout.Painting;
using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// D10 for the window's members: what cleared timers, reported errors and forced layouts cost is bounded.
[Trait("Category", "Webview")]
public sealed class WindowLimitTests
{
    [Fact]
    public void Cleared_timers_leave_nothing_behind()
    {
        using Scripted.Page page = Scripted.Open("", "var kept = 0; setTimeout(() => kept++, 50);");
        page.Eval("(() => { for (let i = 0; i < 20000; i++) clearTimeout(setTimeout(() => {}, 1e6, i)); })()");
        Assert.InRange(page.View.Dom!.QueuedTimers, 1, 200);
        page.Eval("(() => { for (let i = 0; i < 20000; i++) clearInterval(setInterval(() => {}, 1e6, i)); })()");
        Assert.InRange(page.View.Dom!.QueuedTimers, 1, 200);
        page.Advance(50);
        Assert.Equal("1", page.Eval("kept"));
        Assert.Null(page.View.NextWake);
    }

    [Theory]
    [InlineData("for (let i = 0; i < 5000; i++) addEventListener('x', () => {});", "addEventListener('x', Object);")]
    [InlineData("for (let i = 0; i < 5000; i++) addEventListener('x', () => {});", "removeEventListener('x', Object);")]
    [InlineData("var q = matchMedia('all'); for (let i = 0; i < 5000; i++) q.addListener(() => {});", "q.addListener(Object);")]
    [InlineData(
        "var q = matchMedia('all'); for (let i = 0; i < 5000; i++) q.addListener(() => {});",
        "q.removeListener(Object);"
    )]
    public void Searches_of_the_windows_lists_read_the_clock(string setup, string work)
    {
        using Scripted.Page page = Scripted.Open("", limits: new WebLimits { LoadingTaskTimeout = TimeSpan.FromSeconds(1) });
        ScriptEngine engine = page.View.Dom!.Engine;
        Assert.Null(engine.Evaluate(setup).Error);
        engine.Evaluate("var n = 0;");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate($"for (;;) {{ n++; {work} }}").Error?.Kind);
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(engine.Evaluate("n").Value.AsNumber(), 1, 25);
    }

    [Fact]
    public void Errors_without_end_fill_a_bounded_report()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            for (let i = 0; i < 1000; i++) setTimeout(() => { throw new Error(i + 'é'.repeat(5000)); }, 1);
            for (let i = 0; i < 3; i++) setTimeout(() => { throw new Error('same'); }, 0);
            setTimeout(() => { const e = new Error('m'); e.name = 'N'.repeat(100000); throw e; }, 0);
            """
        );
        page.Advance(1);
        PageReportItem[] issues = [.. page.ScriptIssues];
        Assert.InRange(issues.Length, 200, 300);
        Assert.All(issues, item => Assert.InRange(item.Message.Length, 1, 1100));
        Assert.Equal(3, Assert.Single(issues, item => item.Message == "Error: same").Count);
        Assert.Equal(1004, issues.Sum(item => item.Count));
        PageReportItem rest = issues[^1];
        Assert.Equal(
            (PageIssueKind.Limit, "The scripts ran into more different errors than the report keeps."),
            (rest.Kind, rest.Message)
        );
    }

    [Fact]
    public void A_forced_layout_checks_the_deadline_at_once()
    {
        using Scripted.Page page = Scripted.Open("<div style='height:5000px'></div>", "var n = 0;");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(400);
        ScriptResult result = page.View.Dom!.Engine.Evaluate("for (;;) { n++; document.body.append('x'); scrollTo(0, n); }");
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal(ScriptErrorKind.Timeout, result.Error?.Kind);
        Assert.InRange(page.View.Dom!.Engine.Evaluate("n").Value.AsNumber(), 1, 3);
    }

    private const string Quadratic =
        "<style>div:has(~ div > span.z) { color: red }</style><p id=t>kept</p><section id=s></section>";

    [Fact]
    public void A_restyle_that_takes_too_long_ends_and_leaves_the_last_layout()
    {
        using Scripted.Page page = Scripted.Open(Quadratic);
        page.Eval(
            "s.innerHTML = '<div></div>'.repeat(1000)".Replace("s.", "document.getElementById('s').", StringComparison.Ordinal)
        );
        object? layout = page.View.Layout;
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        TimeSpan start = page.Host.Now;
        Assert.Null(page.View.Update());
        Assert.InRange(page.Host.Now - start, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3));
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Same(layout, page.View.Layout);
        Assert.Equal("done", page.Eval("(document.body.append('later'), document.body.offsetWidth, 'done')"));
        Assert.Null(page.View.Update());
        Assert.Same(layout, page.View.Layout);
        PageReportItem row = Assert.Single(page.ScriptIssues);
        Assert.StartsWith("Layout took", row.Message, StringComparison.Ordinal);
        Assert.Equal(1, row.Count);
    }

    [Theory]
    [InlineData("getComputedStyle(t).color")]
    [InlineData("getComputedStyle(t, '::before').color")]
    [InlineData("t.offsetWidth")]
    public void A_restyle_a_script_forces_ends_with_its_task(string forces)
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(500) } };
        using Scripted.Page page = Scripted.Open(Quadratic, "var t = document.getElementById('t');", limits: limits);
        page.Eval("document.getElementById('s').innerHTML = '<div></div>'.repeat(1000)");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(50);
        ScriptResult result = page.View.Dom!.Engine.Evaluate(forces);
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal(ScriptErrorKind.Timeout, result.Error?.Kind);
        // The next one has the time it needs.
        Assert.Equal("rgb(0, 0, 0)", page.Eval("getComputedStyle(document.querySelector('div')).color"));
        Assert.NotNull(page.View.Update());
    }

    [Fact]
    public void A_page_whose_layout_stopped_is_painted_once_and_never_laid_out_again()
    {
        var limits = new WebLimits { LayoutTimeout = TimeSpan.FromMilliseconds(100) };
        using Scripted.Page page = Scripted.Open("<div style='height:5000px'>before</div>", limits: limits);
        page.Eval("document.body.prepend('after')");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(200);
        page.Eval("scrollTo(0, 10)");
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        DisplayList? frame = page.View.Update();
        Assert.NotNull(frame);
        Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Text == "after");
        object? layout = page.View.Layout;
        page.Eval("(document.body.append('later'), scrollTo(0, 20))");
        Assert.Same(layout, page.View.Layout);
        Assert.Null(page.View.Update());
        Assert.Contains(page.ScriptIssues, item => item.Message.StartsWith("Layout took 200 ms", StringComparison.Ordinal));
    }
}
