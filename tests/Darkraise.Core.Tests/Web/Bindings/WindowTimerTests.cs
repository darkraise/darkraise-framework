using Darkraise.Layout.Painting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Timers, animation frames and microtasks: run by the page's updates against the host's clock, in the browser's order,
// and never past what was due when an update began.
[Trait("Category", "Webview")]
public sealed class WindowTimerTests
{
    [Fact]
    public void Timeouts_run_by_due_time_then_by_order_with_their_arguments()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var log = [];
            setTimeout(() => log.push('b20'), 20);
            setTimeout(() => log.push('a10'), 10);
            setTimeout(() => log.push('c20'), 20);
            setTimeout((x, y) => log.push('args ' + x + y), 0, 1, 2);
            var cleared = setTimeout(() => log.push('cleared'), 5);
            clearTimeout(cleared);
            """
        );
        Assert.Equal("args 12", page.Eval("log"));
        Assert.Equal(TimeSpan.FromMilliseconds(10), page.View.NextWake);
        page.Advance(9);
        Assert.Equal("args 12", page.Eval("log"));
        page.Advance(1);
        Assert.Equal("args 12,a10", page.Eval("log"));
        Assert.Equal(TimeSpan.FromMilliseconds(20), page.View.NextWake);
        page.Advance(10);
        Assert.Equal("args 12,a10,b20,c20", page.Eval("log"));
        Assert.Null(page.View.NextWake);
        Assert.Equal(
            "true true",
            page.Eval("[typeof cleared === 'number' && cleared > 0, clearTimeout(12345) === undefined].join(' ')")
        );
    }

    [Fact]
    public void Intervals_repeat_and_nested_timers_are_held_to_four_milliseconds()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var n = 0, k = 0, ticks = 0;
            setInterval(() => n++, 0);
            function chain() { k++; setTimeout(chain, 0); }
            setTimeout(chain, 0);
            var every = setInterval(() => { if (++ticks === 3) clearInterval(every); }, 10);
            """
        );
        Assert.Equal("1 1", page.Eval("[n, k].join(' ')"));
        for (int i = 0; i < 4; i++)
            page.View.Update();
        Assert.Equal("5 5", page.Eval("[n, k].join(' ')"));
        page.View.Update();
        Assert.Equal("5 5", page.Eval("[n, k].join(' ')"));
        page.Advance(4);
        Assert.Equal("6 6", page.Eval("[n, k].join(' ')"));
        for (int i = 0; i < 6; i++)
            page.Advance(10);
        Assert.Equal("3", page.Eval("ticks"));
    }

    // As in Chrome: the ticks of the host's clock are coarse, and being late does not add up from one run to the next.
    [Fact]
    public void An_interval_keeps_its_rate_on_a_coarse_clock_and_makes_up_for_no_turn_it_missed()
    {
        using Scripted.Page page = Scripted.Open("", "var n = 0; setInterval(() => n++, 20);");
        for (int i = 0; i < 40; i++)
            page.Advance(15);
        Assert.Equal("30", page.Eval("n"));

        page.Advance(1000);
        Assert.Equal("31", page.Eval("n"));
        page.Advance(20);
        Assert.Equal("32", page.Eval("n"));
    }

    [Fact]
    public void Animation_frames_run_once_per_update_with_their_time()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var frames = [];
            requestAnimationFrame(t => { frames.push(t); requestAnimationFrame(t2 => frames.push(t2)); });
            cancelAnimationFrame(requestAnimationFrame(() => frames.push('cancelled')));
            """
        );
        Assert.Equal("0", page.Eval("frames"));
        Assert.Equal(page.Host.Now, page.View.NextWake);
        page.Advance(16.75);
        Assert.Equal("0,16.7", page.Eval("frames"));
        Assert.Null(page.View.NextWake);
        Assert.Equal(
            "TypeError: Failed to execute 'requestAnimationFrame' on 'Window': The callback provided as parameter 1 is not a function.",
            page.Throws("requestAnimationFrame(1)")
        );
    }

    [Fact]
    public void A_frame_cancelled_by_one_before_it_does_not_run()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "var log = []; requestAnimationFrame(() => { log.push('first'); cancelAnimationFrame(second); }); const second = requestAnimationFrame(() => log.push('second'));"
        );
        Assert.Equal("first", page.Eval("log"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void Microtasks_run_after_each_script_and_before_timers()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var seq = [];
            setTimeout(() => seq.push('timeout'), 0);
            queueMicrotask(() => seq.push('micro'));
            queueMicrotask(() => { throw new Error('in a job'); });
            Promise.resolve().then(() => seq.push('promise'));
            queueMicrotask(() => seq.push('after the error'));
            seq.push('script');
            """
        );
        Assert.Equal("script,micro,promise,after the error,timeout", page.Eval("seq"));
        Assert.Contains(page.ScriptIssues, item => item.Message == "Error: in a job");
    }

    [Fact]
    public void Timer_errors_and_code_strings_are_reported_and_changes_painted()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><html><body>
            <script>
            setTimeout('alert(1)', 0);
            setTimeout(() => { document.body.append('later'); null.x; }, 5);
            </script></body></html>
            """
        );
        Assert.Equal(
            [(PageIssueKind.Script, "Timer code given as a string does not run (eval is not supported).", (string?)null)],
            page.ScriptIssues.Select(item => (item.Kind, item.Message, item.Location))
        );
        page.Host.Advance(TimeSpan.FromMilliseconds(5));
        DisplayList? frame = page.View.Update();
        Assert.NotNull(frame);
        Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Text == "later");
        PageReportItem error = page.ScriptIssues.Last();
        Assert.Equal("TypeError: Cannot read properties of null (reading 'x')", error.Message);
        Assert.StartsWith("4:", error.Location, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_runs_once_the_page_is_unloaded()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "var ran = 0; setTimeout(() => ran++, 10); requestAnimationFrame(() => ran++);"
        );
        Assert.Equal("1", page.Eval("ran"));
        var engine = page.View.Dom!.Engine;
        page.View.Unload();
        Assert.Null(page.View.NextWake);
        page.Advance(20);
        Assert.Equal("1", engine.Evaluate("String(ran)").Value.ToString());
    }
}
