using Darkraise.Css;
using Darkraise.Css.Motion;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Animations and transitions on the page's clock. The events are those Chrome 150 fired for the same pages.
[Trait("Category", "Webview")]
public sealed class WebMotionTests
{
    private const string Log = """
        const log = [];
        for (const t of ['transitionrun', 'transitionstart', 'transitionend', 'transitioncancel', 'animationstart', 'animationiteration',
            'animationend', 'animationcancel'])
          document.addEventListener(t, e => log.push([e.target.id, t, e.propertyName || e.animationName, +e.elapsedTime.toFixed(3),
            e.pseudoElement].join(' ').trim()));
        const take = () => log.splice(0).join('|');
        const cs = (e, p, s) => getComputedStyle(e, s)[p];
        """;

    private static Scripted.Page Open(string css, string body) =>
        Scripted.Open($"<style>{css}</style>{body}", Log, animates: true);

    // More than a frame, so that each step is one.
    private const int Step = 25;

    // What changed is styled in one update and starts to move in the next.
    private static void Start(Scripted.Page page)
    {
        page.View.Update();
        page.View.Update();
    }

    private static void Run(Scripted.Page page, int milliseconds)
    {
        for (int i = 0; i < milliseconds; i += Step)
        {
            page.Host.Advance(TimeSpan.FromMilliseconds(Step));
            page.View.Update();
        }
    }

    // calc() can make what a sheet cannot write.
    [Theory]
    [InlineData("calc(-1s)", "0s", "1")]
    [InlineData("calc(-1s)", "calc(2s)", "infinite")]
    [InlineData("calc(NaN * 1s)", "calc(-1s)", "3")]
    [InlineData("calc(NaN * 1s)", "calc(NaN * 1s)", "calc(NaN)")]
    [InlineData("calc(infinity * 1s)", "calc(-infinity * 1s)", "calc(infinity)")]
    public void Odd_times_do_no_harm(string duration, string delay, string count)
    {
        using Scripted.Page page = Open(
            $"@keyframes k {{ to {{ width: 5px }} }} #a {{ animation: k; animation-duration: {duration}; animation-delay: {delay}; "
                + $"animation-iteration-count: {count} }} #b {{ width: 1px; transition: width; transition-duration: {duration}; "
                + $"transition-delay: {delay} }} #b.w {{ width: 9px }}",
            "<div id=a></div><div id=b></div>"
        );
        Start(page);
        page.Eval("b.className = 'w'");
        Run(page, 100);
        page.Eval("(a.style.animation = 'none', b.className = '')");
        Run(page, 100);
        Assert.Equal("1px", page.Eval("cs(b, 'width')"));
        Assert.Empty(page.ScriptIssues);
    }

    [Fact]
    public void Transitions_run_and_tell_of_it()
    {
        using Scripted.Page page = Open(
            """
            #a { width: 100px; transition: width .2s linear, opacity .1s .05s } #a.w { width: 200px; opacity: .5 }
            #c::after { content: "x"; transition: color .1s; color: rgb(0, 0, 0) } #c.w::after { color: rgb(255, 0, 0) }
            #m { transition: margin .1s; margin: 0 } #m.w { margin: 10px }
            #v { transition: visibility .1s linear } #v.w { visibility: hidden }
            #z { transition: width .1s; width: auto } #z.w { width: 50px }
            #n { transition: width .1s; width: 10px; display: none } #n.w { width: 20px; display: block }
            """,
            "<div id=a></div><div id=c></div><div id=m></div><div id=v></div><div id=z></div><div id=n></div>"
        );
        Assert.Null(page.View.NextWake);
        Assert.Equal("100px 1", page.Eval("(a.className = 'w', cs(a, 'width') + ' ' + cs(a, 'opacity'))"));
        page.View.Update();
        Assert.Equal("100px", page.Eval("cs(a, 'width')"));
        Run(page, 100);
        Assert.Equal("150px", page.Eval("cs(a, 'width')"));
        Run(page, 200);
        Assert.Equal(
            "a transitionrun opacity 0|a transitionrun width 0|a transitionstart width 0|a transitionstart opacity 0"
                + "|a transitionend opacity 0.1|a transitionend width 0.2",
            page.Eval("take()")
        );
        Assert.Equal("200px 0.5", page.Eval("cs(a, 'width') + ' ' + cs(a, 'opacity')"));
        Assert.Null(page.View.NextWake);

        Assert.Equal("rgb(0, 0, 0)", page.Eval("(c.className = 'w', cs(c, 'color', '::after'))"));
        Run(page, 200);
        Assert.Equal(
            "c transitionrun color 0 ::after|c transitionstart color 0 ::after|c transitionend color 0.1 ::after",
            page.Eval("take()")
        );
        page.Eval("m.className = 'w'");
        Run(page, 200);
        Assert.Equal(
            "m transitionrun margin-bottom 0|m transitionstart margin-bottom 0|m transitionrun margin-left 0"
                + "|m transitionstart margin-left 0|m transitionrun margin-right 0|m transitionstart margin-right 0"
                + "|m transitionrun margin-top 0|m transitionstart margin-top 0|m transitionend margin-bottom 0.1"
                + "|m transitionend margin-left 0.1|m transitionend margin-right 0.1|m transitionend margin-top 0.1",
            page.Eval("take()")
        );
        Assert.Equal("visible", page.Eval("(v.className = 'w', cs(v, 'visibility'))"));
        Run(page, 200);
        Assert.Equal(
            "v transitionrun visibility 0|v transitionstart visibility 0|v transitionend visibility 0.1",
            page.Eval("take()")
        );
        Assert.Equal("50px", page.Eval("(z.className = 'w', cs(z, 'width'))"));
        page.Eval("n.className = 'w'");
        Run(page, 200);
        Assert.Equal("", page.Eval("take()"));
        Assert.Equal(0, page.View.Styles!.Motion!.Count);
    }

    [Fact]
    public void A_transition_of_a_logical_property_moves_the_side_it_is()
    {
        using Scripted.Page page = Open(
            "p { margin: 0; transition: margin-inline-start 100ms linear } .w { margin-inline-start: 20px } "
                + "#d.w { transition-property: margin-left }",
            "<p id=a></p><p id=b dir=rtl></p><p id=d dir=rtl></p>"
        );
        Start(page);
        page.Eval("(a.className = b.className = d.className = 'w', cs(a, 'marginLeft'))");
        Run(page, 200);

        string events = (string)page.Eval("take()")!;
        Assert.Contains("a transitionend margin-left 0.1", events);
        Assert.Contains("b transitionend margin-right 0.1", events);
        Assert.DoesNotContain("d transition", events);
        Assert.Equal("0px 20px", page.Eval("cs(b, 'marginLeft') + ' ' + cs(b, 'marginRight')"));
    }

    [Fact]
    public void A_transition_turned_back_takes_the_time_it_ran()
    {
        using Scripted.Page page = Open(
            "#e { transition: left .2s linear; position: absolute; left: 0 } #e.w { left: 100px }",
            "<div id=e></div>"
        );
        page.Eval("e.className = 'w'");
        Start(page);
        Run(page, 100);
        Assert.Equal("50px 50px", page.Eval("[cs(e, 'left'), (e.className = '', cs(e, 'left'))].join(' ')"));
        Start(page);
        Run(page, 50);
        Assert.Equal("25px", page.Eval("cs(e, 'left')"));
        Run(page, 100);
        Assert.Equal(
            "e transitionrun left 0|e transitionstart left 0|e transitioncancel left 0.1|e transitionrun left 0"
                + "|e transitionstart left 0|e transitionend left 0.1",
            page.Eval("take()")
        );
        page.Eval("e.className = 'w'");
        Start(page);
        Run(page, 100);
        page.Eval("e.style.left = '300px'");
        Start(page);
        Run(page, 100);
        Assert.Equal("175px", page.Eval("cs(e, 'left')"));
        Run(page, 200);
        Assert.Equal(
            "e transitionrun left 0|e transitionstart left 0|e transitioncancel left 0.1|e transitionrun left 0"
                + "|e transitionstart left 0|e transitionend left 0.2",
            page.Eval("take()")
        );
        Assert.Equal("0px", page.Eval("(e.style.transition = 'none', e.style.left = '0px', cs(e, 'left'))"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void Hiding_an_element_cancels_what_runs()
    {
        using Scripted.Page page = Open(
            "#a { width: 100px; transition: width .2s } #a.w { width: 200px } #k { animation: k 1s } @keyframes k { to { opacity: 0 } }",
            "<div id=o><div id=a></div><div id=k></div></div>"
        );
        page.Eval("a.className = 'w'");
        Start(page);
        Run(page, 50);
        page.Eval("o.style.display = 'none'");
        Start(page);
        Assert.Equal(
            "k animationstart k 0|a transitionrun width 0|a transitionstart width 0|a transitioncancel width 0.05"
                + "|k animationcancel k 0.05",
            page.Eval("take()")
        );
        Assert.Null(page.View.NextWake);
        page.Eval("o.style.display = ''");
        Start(page);
        Assert.Equal("k animationstart k 0", page.Eval("take()"));
        page.Eval("o.remove()");
        Start(page);
        Assert.Equal(0, page.View.Styles!.Motion!.Count);
    }

    [Fact]
    public void Animations_run_repeat_pause_and_end()
    {
        using Scripted.Page page = Open(
            """
            @keyframes k { to { opacity: 0 } } #b { animation: k .1s 3 linear } #f { animation: k .3s -.1s }
            #g { animation: k 0s forwards } #h { animation: k .1s .05s paused } #i { animation: k 1s infinite linear }
            """,
            "<div id=b></div><div id=f></div><div id=g></div><div id=h></div>"
        );
        Run(page, 50);
        Assert.Equal("0", page.Eval("cs(g, 'opacity')"));
        Run(page, 400);
        Assert.Equal(
            "b animationstart k 0|f animationstart k 0.1|g animationstart k 0|g animationend k 0|b animationiteration k 0.1"
                + "|b animationiteration k 0.2|f animationend k 0.3|b animationend k 0.3",
            page.Eval("take()")
        );
        Assert.Equal("1 1", page.Eval("cs(b, 'opacity') + ' ' + cs(h, 'opacity')"));
        Assert.Null(page.View.NextWake);
        page.Eval("h.style.animationPlayState = 'running'");
        Run(page, 200);
        Assert.Equal("h animationstart k 0|h animationend k 0.1", page.Eval("take()"));
        page.Eval("(document.body.append(document.createElement('p')), document.querySelector('p').id = 'i')");
        Start(page);
        Run(page, 250);
        Assert.Equal("0.75", page.Eval("cs(i, 'opacity')"));
        Assert.NotNull(page.View.NextWake);
    }

    // The clock moves the colour and the place of what is painted; the boxes were laid out once.
    [Fact]
    public void An_animation_of_the_paint_lays_nothing_out()
    {
        using Scripted.Page page = Open(
            """
            @keyframes p { from { background-color: rgb(0, 0, 0); transform: none } to { background-color: rgb(200, 0, 0);
            transform: translateX(40px); opacity: .5 } } #a { width: 50px; height: 50px; animation: p 1s linear infinite }
            """,
            "<div id=a><p>text</p></div>"
        );
        Run(page, 20);
        StyleEngine styles = page.View.Styles!;
        int layouts = styles.Versions.Layout;
        int paints = styles.Versions.Paint;
        for (int i = 0; i < 5; i++)
        {
            page.Host.Advance(TimeSpan.FromMilliseconds(20));
            Assert.NotNull(page.View.Update());
            Assert.Equal(1, styles.RestyledCount);
        }
        Assert.Equal(layouts, styles.Versions.Layout);
        Assert.Equal(paints + 5, styles.Versions.Paint);
        Assert.Null(page.View.Update());
    }

    // An inherited property and one a rule inherits reach the children; the root's font size reaches rem.
    [Fact]
    public void What_moves_reaches_the_children()
    {
        using Scripted.Page page = Open(
            """
            @keyframes c { from { color: rgb(0, 0, 0); width: 0; font-size: 10px } to { color: rgb(100, 0, 0); width: 100px; font-size: 20px } }
            #a { animation: c 1s linear } #b { width: inherit; padding-left: 1em }
            """,
            "<div id=a><div id=b></div></div>"
        );
        page.View.Update();
        Run(page, 500);
        Assert.Equal("rgb(50, 0, 0) 50px 15px", page.Eval("[cs(b, 'color'), cs(b, 'width'), cs(b, 'paddingLeft')].join(' ')"));
    }

    [Fact]
    public void The_end_shows_at_once_unless_the_host_runs_animations()
    {
        const string Html =
            "<style>@keyframes k { to { opacity: 0 } } #a { animation: k 1s forwards; transition: width 1s; width: 1px }</style><div id=a></div>";
        using (Scripted.Page still = Scripted.Open(Html, Log))
        {
            Assert.Equal("0 5px", still.Eval("(a.style.width = '5px', cs(a, 'opacity') + ' ' + cs(a, 'width'))"));
            Assert.Null(still.View.NextWake);
        }
        using Scripted.Page page = Scripted.Open(Html, Log, animates: true);
        page.View.Update();
        Assert.Equal("1", page.Eval("cs(a, 'opacity')"));
        page.View.PrefersReducedMotion = true;
        page.View.Update();
        Assert.Equal("0 5px", page.Eval("(a.style.width = '5px', cs(a, 'opacity') + ' ' + cs(a, 'width'))"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void So_many_run_at_once_and_a_page_cannot_make_events_without_end()
    {
        using Scripted.Page page = Open("i { animation: k 1s infinite } @keyframes k { to { opacity: 0 } }", "<div id=o></div>");
        page.Eval("(o.innerHTML = '<i></i>'.repeat(5000), 0)");
        page.View.Update();
        StyleMotion motion = page.View.Styles!.Motion!;
        Assert.Equal(StyleMotion.MaxRunning, motion.Count);
        Run(page, 20);
        page.Eval("(() => { for (let i = 0; i < 20; i++) { o.style.display = i % 2 ? '' : 'none'; o.offsetWidth } })()");
        Assert.InRange(motion.TakeEvents().Count, 1, 4 * StyleMotion.MaxRunning);
        page.Eval("(o.textContent = '', 0)");
        page.View.Update();
        Assert.Equal(0, motion.Count);
    }

    // Chrome 150's events: one moved in the tree starts anew, and one given more time after its end goes on.
    [Theory]
    [InlineData("o.prepend(a)", "a animationcancel k 0.05|a animationstart k 0")]
    [InlineData("a.style.animationPlayState = 'running'", "")]
    public void An_animation_starts_anew_when_its_element_is_moved(string script, string events)
    {
        using Scripted.Page page = Open(
            "#a { animation: k 1s } @keyframes k { to { left: 9px } }",
            "<div id=o></div><div id=a></div>"
        );
        Start(page);
        Run(page, 50);
        page.Eval("take()");
        page.Eval($"({script}, 0)");
        Start(page);
        Run(page, 50);
        Assert.Equal(events, page.Eval("take()"));
    }

    [Fact]
    public void An_animation_given_more_time_goes_on()
    {
        using Scripted.Page page = Open("#a { animation: k .1s 1 } @keyframes k { to { left: 9px } }", "<div id=a></div>");
        Start(page);
        Run(page, 200);
        Assert.Equal("a animationstart k 0|a animationend k 0.1", page.Eval("take()"));
        Assert.Null(page.View.NextWake);
        page.Eval("a.style.animationIterationCount = '3'");
        page.View.Update();
        Assert.NotNull(page.View.NextWake);
        Run(page, 200);
        Assert.Equal("a animationstart k 0.3|a animationend k 0.3", page.Eval("take()"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void The_button_of_a_file_input_moves_with_what_it_inherits()
    {
        using Scripted.Page page = Open(
            "#a { color: rgb(0, 0, 0); transition: color .1s linear } #a.w { color: rgb(200, 0, 0) } ::file-selector-button { color: inherit }",
            "<input type=file id=a>"
        );
        page.Eval("a.className = 'w'");
        Start(page);
        Run(page, 50);
        Assert.Equal(
            "rgb(100, 0, 0) rgb(100, 0, 0)",
            page.Eval("cs(a, 'color') + ' ' + cs(a, 'color', '::file-selector-button')")
        );
        Assert.NotNull(page.View.Styles!.StyleOf(WebInteraction.Element(page.View, "#a"))!.FileButton);
    }

    // A frame for each offset and a value for each declaration: a few hundred kilobytes that ask for gigabytes.
    [Fact]
    public void Keyframes_of_many_offsets_and_declarations_are_held_to_the_sheets_memory()
    {
        string offsets = string.Join(',', Enumerable.Repeat("0%", 50_000));
        string declarations = string.Concat(Enumerable.Repeat("color:red;", 20_000));
        using Scripted.Page page = Open(
            "#a { animation: k 1s infinite } @keyframes k {" + offsets + "{" + declarations + "} }",
            "<div id=a></div>"
        );
        Start(page);
        Assert.Contains(page.View.Report.Items, item => item.Kind == PageIssueKind.Limit);
        Assert.Equal(0, page.View.Styles!.Motion!.Count);
    }

    // Each way back starts on the value shown, whose formula must not grow.
    [Fact]
    public void A_transition_turned_back_for_ever_keeps_a_short_value()
    {
        using Scripted.Page page = Open("#a { transition: width 1s; width: 10px } #a.w { width: 50% }", "<div id=a></div>");
        for (int i = 0; i < 50; i++)
        {
            page.Eval("a.classList.toggle('w')");
            Start(page);
            RunningTransition running = Assert.Single(
                page.View.Styles!.Motion!.Find(WebInteraction.Element(page.View, "#a"), CssPseudoElement.None)!.Transitions
            );
            Assert.InRange(((CssNumeric)running.From).Size, 1, 4);
            Run(page, 100 + i);
        }
    }
}
