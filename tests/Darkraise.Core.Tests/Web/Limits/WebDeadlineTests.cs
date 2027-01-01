using System.Globalization;
using Darkraise.Layout.Text;
using Darkraise.Scripting;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Limits;

// D10: no script holds the page. A task ends at its deadline, a page whose scripts take most of the time is slowed and then
// stopped, and nothing reaches a script that waits in a message box. The clock moves by a fixed step at each reading, so
// every deadline falls at the same place on any machine.
[Trait("Category", "Webview")]
public sealed class WebDeadlineTests
{
    private const string Busy = "function busy(steps) { for (let i = 0; i < steps * 1024; i++) {} }\n";

    private static List<string> Limits(Scripted.Page page) =>
        [.. page.View.Report.Items.Where(item => item.Kind == PageIssueKind.Limit).Select(item => item.Message)];

    [Theory]
    [InlineData("for (;;) { a.style.width = ++n % 100 + 'px'; a.offsetWidth; }")]
    [InlineData("for (;;) { n++; a.dispatchEvent(new Event('x')); }")]
    [InlineData("for (;;) { n++; a.focus(); b.focus(); }")]
    [InlineData("for (;;) { n++; b.click(); }")]
    [InlineData("for (;;) { n++; d.showModal(); d.close(); }")]
    public void A_loop_over_the_page_ends_at_the_deadline(string script)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=a tabindex=0>a</div><button id=b>b</button><dialog id=d>d</dialog>",
            "var n = 0; for (const e of document.querySelectorAll('[id]')) window[e.id] = e; a.addEventListener('x', () => {});"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(20);
        ScriptEngine engine = page.View.Dom!.Engine;
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate(script).Error?.Kind);
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(double.Parse(page.Eval("n"), CultureInfo.InvariantCulture), 1, 200_000);
        page.View.Update();
        Assert.Equal("2", page.Eval("1 + 1"));
    }

    // A page may start with long tasks until somebody uses it: 3 seconds each, and the ones after a task that was ended have one.
    [Theory]
    [InlineData("<script>for (;;);</script><script>for (;;);</script>", "3000 1000")]
    [InlineData("<script>onload = () => { for (;;); }</script>", "3000")]
    [InlineData("<script>wait(2500)</script><script>onload = () => { wait(500); wait(700) }</script>", "")]
    [InlineData("<script>wait(2400)</script><script>wait(2400)</script><script>wait(2400)</script>", "")]
    [InlineData("<script>onload = () => setTimeout(() => wait(1500))</script>", "")]
    public void A_task_has_more_time_while_the_page_loads(string scripts, string ended)
    {
        var host = new ManualWebHost { AdvancePerCheck = TimeSpan.FromMilliseconds(10) };
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><script>function wait(ms) { for (const end = performance.now() + ms; performance.now() < end;) for (let i = 0; i < 4096; i++); }</script>"
                + scripts,
            host: host
        );
        page.Advance(1);
        host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal(
            ended,
            string.Join(
                " ",
                Limits(page)
                    .Where(message => message.StartsWith("The script ran longer than", StringComparison.Ordinal))
                    .Select(message => message.Split(' ')[5])
            )
        );
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
    }

    // The click may be used up by a window that it opened: the page was used all the same.
    [Theory]
    [InlineData("")]
    [InlineData("b.onclick = () => open('https://example.test/')")]
    public void A_task_has_no_more_time_once_somebody_used_the_page(string setup)
    {
        using Scripted.Page page = Scripted.Open(
            "<button id=b>b</button>",
            "function busy() { const end = performance.now() + 1500; while (performance.now() < end) for (let i = 0; i < 4096; i++); }"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(10);
        page.Do("setTimeout(busy)");
        page.Advance(1);
        Assert.Empty(Limits(page));
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal("false", page.Eval("navigator.userActivation.hasBeenActive"));
        page.Do("const b = document.getElementById('b'); " + setup);
        WebInteraction.Click(page.View, "#b");
        Assert.Equal("true", page.Eval("navigator.userActivation.hasBeenActive"));
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(10);
        page.Do("setTimeout(busy)");
        page.Advance(1);
        Assert.Equal("The script ran longer than 1000 ms", Assert.Single(Limits(page)));
    }

    // The shapes are read outside a pass of the page, by the first call that needs one.
    [Theory]
    [InlineData("s.getBBox()")]
    [InlineData("g.getBoundingClientRect()")]
    public void Reading_a_drawing_ends_at_the_deadline(string read)
    {
        using Scripted.Page page = Scripted.Open(
            $"<svg id=s width=100 height=100><g id=g transform='{string.Concat(Enumerable.Repeat("rotate(1) ", 60_000))}'><rect width=9 height=9 /></g></svg>",
            "const s = document.getElementById('s'), g = document.getElementById('g');"
        );
        page.View.Update();
        page.Host.AdvancePerCheck = TimeSpan.FromSeconds(3);
        Assert.Equal(ScriptErrorKind.Timeout, page.View.Dom!.Engine.Evaluate(read).Error?.Kind);
    }

    [Fact]
    public void A_pattern_that_backtracks_without_end_ends_at_the_deadline()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "setTimeout(() => /(a+)+$/.test('a'.repeat(40) + 'b'), 5);",
            limits: new WebLimits { Scripts = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(100) } }
        );
        page.Advance(5);
        Assert.Contains(Limits(page), message => message.StartsWith("The script ran longer than", StringComparison.Ordinal));
    }

    // One dispatch is one task, however many listeners it has.
    [Fact]
    public void The_listeners_of_an_event_share_its_deadline()
    {
        using Scripted.Page page = Scripted.Open(
            "<a id=a href='#z'>a</a><p id=z>z</p>",
            Busy + "var ran = 0; for (let i = 0; i < 50; i++) addEventListener('click', () => { ran++; busy(10); });"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(10);
        WebInteraction.Click(page.View, "#a");
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(int.Parse(page.Eval("ran"), CultureInfo.InvariantCulture), 2, 10);
        // The link still does what it is for.
        Assert.Equal("#z", page.Eval("location.hash"));
    }

    // Measuring text takes 0.9 s of the host's clock here, and nothing else takes any.
    private sealed class SlowMeasurer(ManualWebHost host) : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        public bool IsSlow { get; set; }

        // How many more times there is no memory.
        public int Shortages { get; set; }

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            if (IsSlow)
                host.Advance(TimeSpan.FromSeconds(0.9));
            if (Shortages > 0 && Shortages-- > 0)
                GC.KeepAlive(new byte[int.MaxValue]);
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Layouts_that_scripts_make_necessary_count_as_their_time(bool changes)
    {
        var host = new ManualWebHost();
        var measurer = new SlowMeasurer(host);
        using Scripted.Page page = Scripted.OpenHtml(
            "<p id=a>text</p><script>var n = 0, a = document.getElementById('a');"
                + $"setInterval(() => {{ n++; {(changes ? "a.style.width = 100 + n % 2 + 'px';" : "")} }}, 10)</script>",
            host: host,
            measurer: measurer
        );
        measurer.IsSlow = true;
        ScriptEngine engine = page.View.Dom!.Engine;
        for (int i = 0; i < 100 && engine.StoppedBy is null; i++)
        {
            if (!changes)
                page.View.SetViewport(500 + i % 2, 400);
            page.Advance(10);
        }
        Assert.Equal(changes, engine.StoppedBy is not null);
    }

    [Fact]
    public void A_layout_without_memory_stops_the_page_alone()
    {
        var host = new ManualWebHost();
        var measurer = new SlowMeasurer(host);
        using Scripted.Page page = Scripted.OpenHtml("<p id=a>text</p>", host: host, measurer: measurer);
        measurer.Shortages = 99;
        page.View.Document!.GetElementById("a")!.SetAttribute("style", "width: 10px; font-size: 30px");
        page.View.Update();
        Assert.True(page.View.HasStopped);
        Assert.Contains(
            page.View.Report.Items,
            item => item.Message == "The system has no more memory for the layout: the page stopped updating."
        );
    }

    [Fact]
    public void A_file_that_memory_lacks_for_is_one_that_could_not_be_read()
    {
        string? made = PageFiles.Make(
            file => file.Reason ?? new byte[int.MaxValue].ToString(),
            new PageFile { Location = "a.css", Content = new byte[1] }
        );
        Assert.Equal("The system has no more memory for it.", made);
    }

    [Fact]
    public void A_script_whose_layout_has_no_memory_is_the_last_one()
    {
        var host = new ManualWebHost();
        var measurer = new SlowMeasurer(host);
        using Scripted.Page page = Scripted.OpenHtml(
            "<p id=a>text</p><script>var a = document.getElementById('a'), ran = 0; setTimeout(() => { a.style.fontSize = '30px';\n"
                + "try { a.offsetHeight } catch { ran = 1 } finally { ran = 2 } }, 1000)</script>",
            host: host,
            measurer: measurer
        );
        ScriptEngine engine = page.View.Dom!.Engine;
        measurer.Shortages = 1;
        page.Advance(1000);
        ScriptError? stopped = engine.StoppedBy;
        Assert.Equal(
            (ScriptErrorKind.Limit, "The system has no more memory for the scripts", 2),
            (stopped!.Kind, stopped.Message, stopped.Line)
        );
        Assert.Equal(0, engine.Realm.GlobalObject.Get("ran").AsNumber());
        Assert.False(page.View.HasStopped);
    }

    // An interval whose every run takes 0.9 s: one run an update, then one a second, then none.
    [Fact]
    public void An_interval_that_takes_all_the_time_is_slowed_and_stopped()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            Busy + "var ran = 0, frames = 0; setInterval(() => { ran++; busy(36); }, 0);"
        );
        ScriptEngine engine = page.View.Dom!.Engine;
        // How often the clock is read in one run gives the step that makes it 0.9 s.
        page.Host.AdvancePerCheck = TimeSpan.FromTicks(1);
        TimeSpan before = page.Host.Now;
        engine.Evaluate("busy(36)");
        page.Host.AdvancePerCheck = TimeSpan.FromSeconds(0.9) / (page.Host.Now - before).Ticks;
        int Ran() => (int)engine.Realm.GlobalObject.Get("ran").AsNumber();
        TimeSpan start = page.Host.Now;
        int runs = Ran();
        TimeSpan? held = null;
        while (engine.StoppedBy is null && page.Host.Now - start < TimeSpan.FromSeconds(30))
        {
            page.Host.Advance(TimeSpan.FromMilliseconds(16));
            page.View.Update();
            Assert.InRange(Ran() - runs, 0, 1);
            runs = Ran();
            if (held is null && page.View.Dom!.Page.AreTimersHeld)
                held = page.Host.Now;
        }
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(held!.Value - start, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));
        Assert.InRange(page.Host.Now - start, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(16));
        Assert.Null(page.View.NextWake);
        Assert.Equal("The scripts take more than half of the time: their timers run once a second.", Limits(page)[0]);
        Assert.StartsWith("The scripts ran for 8.", Limits(page)[1], StringComparison.Ordinal);
        Assert.Equal(2, Limits(page).Count);
    }

    [Fact]
    public void A_page_that_needs_little_time_runs_all_that_is_due_at_once()
    {
        using Scripted.Page page = Scripted.Open("", "var ran = 0; for (let i = 0; i < 100; i++) setTimeout(() => ran++, 5);");
        page.Advance(5);
        Assert.Equal("100", page.Eval("ran"));
        Assert.Empty(page.View.Report.Items);
    }

    // The input after the third is not lost on the page: its own defaults go on without the scripts.
    [Fact]
    public void Three_tasks_past_their_deadline_stop_the_scripts()
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=c type=checkbox><div style='height:3000px'></div>",
            "var ran = 0; addEventListener('keydown', () => { ran++; for (;;); }); addEventListener('click', () => ran++);"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        for (int i = 0; i < 5; i++)
            Assert.True(page.View.DispatchKey(new WebKeyEvent("ArrowDown")));
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        page.View.Update();
        Assert.Equal(200, page.View.Frame!.ScrollY);
        page.View.ScrollTo(null, 0, 0);
        page.View.Update();
        WebInteraction.Click(page.View, "#c");
        Assert.True(page.View.FieldOf(WebInteraction.Element(page.View, "#c"))!.IsChecked);
        Assert.Equal(3, (int)page.View.Dom!.Engine.Realm.GlobalObject.Get("ran").AsNumber());
        Assert.Contains("The scripts ran past their time 3 times in 10 seconds: they were stopped.", Limits(page));
    }

    // A host whose message box runs a message loop: input, updates and a new page arrive while the script waits.
    [Fact]
    public void Nothing_reaches_a_script_that_waits_in_a_message_box()
    {
        using Scripted.Page page = Scripted.Open(
            "<button id=b>b</button><input id=t>",
            """
            var log = [];
            for (const t of ['pointermove', 'click', 'keydown', 'input']) addEventListener(t, e => log.push(t + ' ' + (e.key || e.clientX || '')));
            setTimeout(() => log.push('timer'), 10);
            document.getElementById('b').onclick = () => { log.push('before'); alert('wait'); log.push('after'); document.getElementById('t').focus(); };
            """
        );
        WebPage view = page.View;
        Task<WebLoadResult>? next = null;
        string during = "";
        page.Host.AlertShown = _ =>
        {
            page.Host.Advance(TimeSpan.FromSeconds(30));
            Assert.Null(view.Update());
            for (int i = 0; i < 100; i++)
                Assert.True(view.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 700 + i, 500)));
            Assert.True(view.DispatchKey(new WebKeyEvent("a")));
            Assert.True(view.DispatchTextInput("a"));
            next = view.LoadHtml("<title>Next</title><script>var log = ['next'];</script>", AppContext.BaseDirectory);
            page.Host.RunUntilIdle();
            Assert.False(next.IsCompleted);
            during = page.View.Dom!.Engine.Realm.GlobalObject.Get("log").AsObject.Get("length").ToString();
        };
        WebInteraction.Click(view, "#b");
        Assert.Equal("1", during);
        var old = view.Dom!.Engine;
        // The half minute in the box is not the script's.
        Assert.Empty(view.Report.Items);
        page.Host.RunUntilIdle();
        Assert.True(next!.IsCompletedSuccessfully);
        Assert.Equal("Next", view.Title);
        Assert.Equal(
            "before,after,click 20,pointermove 799,keydown a,input ",
            old.Evaluate("log.map(l => l.startsWith('click') ? 'click 20' : l).join()").Value.ToString()
        );
        Assert.Equal("next", page.Eval("log"));
    }

    private const string Copier =
        "var heard = 0, said = ''; addEventListener('keydown', () => heard++); const copy = () => navigator.clipboard.writeText('x').then(() => said = 'copied', e => said = e.name);";

    // Input that came while the script waited is for the page it was made on, and counts from when it was made.
    [Fact]
    public void Input_held_for_a_page_is_not_the_next_ones()
    {
        using Scripted.Page page = Scripted.Open("", "addEventListener('click', () => alert('wait'));");
        page.Host.AlertShown = _ =>
        {
            page.View.LoadHtml($"<script>{Copier}</script>", AppContext.BaseDirectory);
            page.Host.RunUntilIdle();
            page.View.DispatchKey(new WebKeyEvent("a"));
            page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, 5, 5, WebPointerButton.Primary));
        };
        WebInteraction.Click(page.View, (5, 5));
        page.Host.RunUntilIdle();
        page.View.Update();
        page.Eval("copy()");
        page.View.Dom!.Engine.RunMicrotasks();
        Assert.Equal("0 NotAllowedError", page.Eval("heard + ' ' + said"));
    }

    [Fact]
    public void Held_input_activates_the_page_from_when_it_was_made()
    {
        using Scripted.Page page = Scripted.Open("", Copier + "addEventListener('click', () => alert('wait'));");
        page.Host.AlertShown = _ =>
        {
            page.View.DispatchKey(new WebKeyEvent("a"));
            page.Host.Advance(TimeSpan.FromSeconds(6));
        };
        WebInteraction.Click(page.View, (5, 5));
        page.Host.RunUntilIdle();
        page.Eval("copy()");
        page.View.Dom!.Engine.RunMicrotasks();
        Assert.Equal("1 NotAllowedError", page.Eval("heard + ' ' + said"));
    }

    // A host may keep a field while the page changes, as a select's open list does: the old page's scripts, whose tasks
    // nothing would end any more, do not hear of it.
    [Fact]
    public void A_field_of_a_page_that_is_gone_tells_nobody()
    {
        using Scripted.Page page = Scripted.Open(
            "<select id=s><option>a<option>b</select><input id=t>",
            "var heard = 0; for (const t of ['input', 'change', 'focus']) addEventListener(t, () => heard++, true);"
        );
        ScriptEngine old = page.View.Dom!.Engine;
        FormFieldState select = page.View.FieldOf(WebInteraction.Element(page.View, "#s"))!;
        FormFieldState text = page.View.FieldOf(WebInteraction.Element(page.View, "#t"))!;
        page.View.LoadHtml(
            "<select id=s><option>a<option>b</select><script>var heard = 0; addEventListener('input', () => heard++, true);</script>",
            AppContext.BaseDirectory
        );
        page.Host.RunUntilIdle();
        page.View.Update();
        page.View.SetSelectedIndex(select, 1);
        page.View.SetFieldValue(text, "typed");
        Assert.Equal("0", old.Evaluate("String(heard)").Value.ToString());
        Assert.Equal("0", page.Eval("heard"));
        Assert.Equal(0, select.SelectedIndex);
        Assert.Equal("", text.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_page_taken_away_in_a_message_box_goes_once_its_script_ends(bool disposes)
    {
        Scripted.Page page = Scripted.Open("<p id=p>p</p>", "var said = [];");
        WebPage view = page.View;
        ScriptEngine engine = view.Dom!.Engine;
        page.Host.AlertShown = _ =>
        {
            if (disposes)
                view.Dispose();
            else
                view.Unload();
        };
        ScriptResult result = engine.Evaluate(
            "alert('gone'); said.push(document.getElementById('p').offsetWidth, getComputedStyle(document.body).color); document.body.innerHTML = '<b>x</b>'; said.join('|')"
        );
        Assert.Null(result.Error);
        Assert.Equal("0|", result.Value.ToString());
        if (disposes)
            Assert.Throws<ObjectDisposedException>(() => view.Update());
        else
            Assert.Null(view.Update());
        page.Host.RunUntilIdle();
    }

    // An exception that is no script's: a clipboard of the host that fails, here.
    [Fact]
    public void A_fault_of_the_program_stops_the_scripts_and_is_reported()
    {
        var host = new FaultyHost();
        var log = new List<string>();
        using WebPage view = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = Layout.WebUnitLayout.Measurer(),
                ContainsScriptFaults = true,
                ScriptConsole = (_, line) => log.Add(line),
            },
            host
        );
        view.LoadHtml(
            "<button>b</button>\n<script>var ran = 0;\naddEventListener('click', () => { ran++; try { alert('x'); } catch { ran += 10; } finally { ran += 100; } });</script>",
            AppContext.BaseDirectory
        );
        host.Inner.RunUntilIdle();
        view.Update();
        WebInteraction.Click(view, "button");
        WebInteraction.Click(view, "button");
        PageReportItem item = Assert.Single(view.Report.Items);
        Assert.Equal(
            (PageIssueKind.Script, "InternalError: InvalidOperationException: The message box failed.", 1),
            (item.Kind, item.Message, item.Count)
        );
        Assert.StartsWith("3:", item.Location, StringComparison.Ordinal);
        Assert.Contains(nameof(FaultyHost), Assert.Single(log), StringComparison.Ordinal);
        Assert.Equal(1, (int)view.Dom!.Engine.Realm.GlobalObject.Get("ran").AsNumber());
        Assert.Null(view.NextWake);
    }

    // Left alone, as in this process, it reaches whoever gave the page its input.
    [Fact]
    public void A_fault_surfaces_where_tests_run()
    {
        var host = new FaultyHost();
        using WebPage view = WebPage.Create(new WebPageOptions { TextMeasurer = Layout.WebUnitLayout.Measurer() }, host);
        view.LoadHtml("<script>addEventListener('keydown', () => alert('x'));</script>", AppContext.BaseDirectory);
        host.Inner.RunUntilIdle();
        view.Update();
        Assert.Throws<InvalidOperationException>(() => view.DispatchKey(new WebKeyEvent("a")));
        Assert.NotNull(view.Dom!.Engine.Evaluate("1").Value.ToString());
    }

    private sealed class FaultyHost : IWebHost
    {
        internal ManualWebHost Inner { get; } = new();

        public TimeSpan Now => Inner.Now;

        public void Post(Action callback) => Inner.Post(callback);

        public void RunBackground(Action work) => Inner.RunBackground(work);

        public bool SetClipboardText(string text) => Inner.SetClipboardText(text);

        public void ShowAlert(string message) => throw new InvalidOperationException("The message box failed.");
    }
}
