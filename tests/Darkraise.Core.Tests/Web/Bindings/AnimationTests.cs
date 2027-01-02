using Darkraise.Scripting;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// element.animate and its animations. Texts and values are those that Chrome 150 gives.
[Trait("Category", "Webview")]
public sealed class AnimationTests
{
    private const string Body = "<div id=a style='opacity:.5;width:100px'>x</div>";

    private static Scripted.Page Open(bool animates = true) =>
        Scripted.Open(
            Body,
            "const a = document.getElementById('a'), log = []; const o = () => getComputedStyle(a).opacity;",
            animates: animates
        );

    // Halfway; the element is 100 px wide and has an opacity of a half.
    [Theory]
    [InlineData("", "{ width: ['10px', '30px'] }", "{ composite: 'add' }", "width", "120px")]
    [InlineData("", "{ width: ['10px', '30px'] }", "{ composite: 'accumulate' }", "width", "120px")]
    [InlineData("a.style.marginLeft = '10px'", "{ marginLeft: '20px' }", "{ composite: 'add' }", "marginLeft", "20px")]
    [InlineData(
        "a.style.color = 'rgb(10, 20, 30)'",
        "{ color: ['rgb(10, 0, 0)', 'rgb(30, 0, 0)'] }",
        "{ composite: 'add' }",
        "color",
        "rgb(30, 20, 30)"
    )]
    [InlineData("", "{ opacity: [0.1, 0.3] }", "{ composite: 'add' }", "opacity", "0.7")]
    [InlineData("", "{ opacity: [0.8, 0.9] }", "{ composite: 'add' }", "opacity", "1")]
    [InlineData("", "{ display: ['block', 'inline'] }", "{ composite: 'add' }", "display", "inline")]
    [InlineData("", "[{ width: '10px', composite: 'add' }, { width: '30px' }]", "{}", "width", "70px")]
    [InlineData(
        "",
        "[{ width: '10px', composite: 'accumulate' }, { width: '30px', composite: 'replace' }]",
        "{ composite: 'add' }",
        "width",
        "70px"
    )]
    [InlineData("", "{ width: ['10px', '30px'], composite: ['add', 'replace'] }", "{}", "width", "70px")]
    [InlineData(
        "a.style.transform = 'translateX(10px) rotate(90deg)'",
        "{ transform: ['translateX(10px)', 'translateX(30px)'] }",
        "{ composite: 'add' }",
        "transform",
        "matrix(0, 1, -1, 0, 10, 20)"
    )]
    [InlineData(
        "a.style.transform = 'translateX(10px) rotate(90deg)'",
        "{ transform: ['translateX(10px) rotate(0deg)', 'translateX(30px) rotate(0deg)'] }",
        "{ composite: 'accumulate' }",
        "transform",
        "matrix(0, 1, -1, 0, 30, 0)"
    )]
    [InlineData(
        "a.style.filter = 'blur(2px)'",
        "{ filter: ['blur(1px)', 'blur(3px)'] }",
        "{ composite: 'add' }",
        "filter",
        "blur(2px) blur(2px)"
    )]
    [InlineData(
        "a.style.filter = 'blur(2px)'",
        "{ filter: ['blur(1px)', 'blur(3px)'] }",
        "{ composite: 'accumulate' }",
        "filter",
        "blur(4px)"
    )]
    [InlineData(
        "a.style.filter = 'blur(2px)'",
        "{ filter: ['brightness(1.5)', 'brightness(2.5)'] }",
        "{ composite: 'accumulate' }",
        "filter",
        "brightness(2)"
    )]
    [InlineData(
        "a.style.translate = '5px'",
        "{ translate: ['10px 2px', '30px 4px'] }",
        "{ composite: 'add' }",
        "translate",
        "25px 3px"
    )]
    [InlineData("a.style.scale = '2'", "{ scale: ['2', '4'] }", "{ composite: 'add' }", "scale", "6")]
    [InlineData("a.style.rotate = '10deg'", "{ rotate: ['20deg', '40deg'] }", "{ composite: 'add' }", "rotate", "40deg")]
    [InlineData(
        "a.style.boxShadow = 'red 1px 1px 1px'",
        "{ boxShadow: ['blue 2px 2px 2px', 'blue 4px 4px 4px'] }",
        "{ composite: 'add' }",
        "boxShadow",
        "rgb(255, 0, 0) 1px 1px 1px 0px, rgb(0, 0, 255) 3px 3px 3px 0px"
    )]
    [InlineData(
        "a.style.boxShadow = 'red 1px 1px 1px'",
        "{ boxShadow: ['rgb(0, 0, 10) 2px 2px 2px', 'rgb(0, 0, 10) 4px 4px 4px'] }",
        "{ composite: 'accumulate' }",
        "boxShadow",
        "rgb(255, 0, 10) 4px 4px 4px 0px"
    )]
    public void An_effect_goes_on_top_of_what_is_below_it(
        string style,
        string frames,
        string options,
        string property,
        string expected
    )
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            expected,
            page.Eval(
                $"(() => {{ {style}; const x = a.animate({frames}, {{ duration: 1000, ...{options} }}); x.pause(); x.currentTime = 500; return getComputedStyle(a).{property} }})()"
            )
        );
    }

    [Theory]
    [InlineData(
        "[['add', 'width'], ['add', 'width']].map(([composite], i) => (x => (x.pause(), x.currentTime = 500, getComputedStyle(a).width))(a.animate({ width: i ? ['1px', '3px'] : ['10px', '30px'] }, { duration: 1000, composite })))",
        "120px,122px"
    )]
    [InlineData(
        "new KeyframeEffect(a, [{ width: '1px', composite: 'add' }, { width: '2px' }], {}).getKeyframes().map(k => k.composite)",
        "add,auto"
    )]
    [InlineData(
        "new KeyframeEffect(a, { width: ['1px', '2px', '3px'], composite: ['add', 'replace'] }).getKeyframes().map(k => k.composite)",
        "add,replace,add"
    )]
    [InlineData(
        "(k => (k.composite = 'add', k.composite = 'zz', k.composite))(new KeyframeEffect(a, { width: ['1px', '2px'] }))",
        "add"
    )]
    [InlineData(
        "(x => (x.pause(), x.currentTime = 500, [getComputedStyle(a).width, (x.effect.composite = 'add', getComputedStyle(a).width)]))(a.animate({ width: ['10px', '30px'] }, 1000))",
        "20px,120px"
    )]
    [InlineData(
        "(() => { try { new KeyframeEffect(a, [{ width: '1px', composite: 'x' }], {}) } catch (e) { return e.message } })()",
        "Failed to construct 'KeyframeEffect': Failed to read the 'composite' property from 'BaseKeyframe': The provided value 'x' is not a valid enum value of type CompositeOperationOrAuto."
    )]
    public void A_script_reads_and_sets_how_an_effect_is_composed(string code, string expected)
    {
        using Scripted.Page page = Open();

        Assert.Equal(expected, page.Eval(code));
    }

    [Fact]
    public void A_stack_of_effects_whose_lists_join_stays_bounded()
    {
        using Scripted.Page page = Open();

        Assert.Equal(
            "true",
            page.Eval(
                "(() => { for (let i = 0; i < 3000; i++) { const x = a.animate({ filter: ['blur(1px)', 'blur(1px)'] }, { duration: 1000, composite: 'add' }); x.pause(); x.currentTime = 500 } return getComputedStyle(a).filter.length < 20000 })()"
            )
        );
    }

    [Theory]
    [InlineData("(a.animate({ opacity: [0, 1] }, { duration: 1000, fill: 'both' }), o())", "0")]
    [InlineData(
        "(x => (x.pause(), x.currentTime = 250, [o(), x.playState, x.currentTime]))(a.animate({ opacity: [0, 1] }, 1000))",
        "0.25,paused,250"
    )]
    [InlineData(
        "(x => (x.finish(), [o(), x.playState, x.currentTime]))(a.animate({ opacity: [0, 1] }, { duration: 1000, fill: 'both' }))",
        "1,finished,1000"
    )]
    [InlineData("(x => (x.finish(), [o(), x.playState]))(a.animate({ opacity: [0, 1] }, 1000))", "0.5,finished")]
    [InlineData(
        "(x => (x.cancel(), [o(), x.playState, x.currentTime === null]))(a.animate({ opacity: [0, 1] }, 1000))",
        "0.5,idle,true"
    )]
    [InlineData(
        "(x => [x.playState, x.pending, x.currentTime, x.startTime === null, x.playbackRate, x.id, x.replaceState, x])(a.animate({ opacity: [0, 1] }, { duration: 1000, id: 'q' }))",
        "running,true,0,true,1,q,active,[object Animation]"
    )]
    [InlineData(
        "(x => (x.pause(), x.currentTime = 500, o()))(a.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 1000, easing: 'steps(4)' }))",
        "0.5"
    )]
    [InlineData(
        "(x => (x.pause(), x.currentTime = 150, o()))(a.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 100, iterations: 2, direction: 'alternate' }))",
        "0.5"
    )]
    [InlineData(
        "(x => (x.pause(), x.currentTime = 250, x.commitStyles(), x.cancel(), a.style.opacity))(a.animate({ opacity: [0, 1] }, 1000))",
        "0.25"
    )]
    [InlineData(
        "(a.animate({ opacity: [0, 1] }, 1000), a.animate({ width: '5px' }, 1000).finish(), [a.getAnimations().length, document.getAnimations().length, document.body.getAnimations({ subtree: true }).length])",
        "1,1,1"
    )]
    [InlineData(
        "(x => (x.reverse(), [x.playbackRate, x.currentTime, x.playState]))(a.animate({ opacity: [0, 1] }, { duration: 100, delay: 20, endDelay: 10, iterations: 2 }))",
        "-1,230,running"
    )]
    [InlineData(
        "(x => [x.playState, x.currentTime === null])(new Animation(new KeyframeEffect(a, { opacity: 1 }, 100)))",
        "idle,true"
    )]
    [InlineData(
        "JSON.stringify(a.animate({ opacity: [0, 1] }, { duration: 1000, fill: 'both' }).effect.getTiming())",
        """{"delay":0,"direction":"normal","duration":1000,"easing":"linear","endDelay":0,"fill":"both","iterationStart":0,"iterations":1}"""
    )]
    [InlineData(
        "JSON.stringify(a.animate([{ left: 0, offset: 0 }, { left: '5px', easing: 'ease-in' }, { left: '9px' }], 1000).effect.getKeyframes())",
        """[{"offset":0,"easing":"linear","composite":"auto","left":"0px","computedOffset":0},{"offset":null,"easing":"ease-in","composite":"auto","left":"5px","computedOffset":0.5},{"offset":null,"easing":"linear","composite":"auto","left":"9px","computedOffset":1}]"""
    )]
    [InlineData(
        "JSON.stringify(a.animate([{ color: 'red' }, { color: 'nope' }], 1).effect.getKeyframes())",
        """[{"offset":null,"easing":"linear","composite":"auto","color":"red","computedOffset":0},{"offset":null,"easing":"linear","composite":"auto","computedOffset":1}]"""
    )]
    [InlineData("a.animate(null, 100).effect.getKeyframes().length", "0")]
    [InlineData(
        "(t => [t.duration, t.fill, t.currentIteration, t.progress])(a.animate({ opacity: 1 }, { duration: 'auto' }).effect.getComputedTiming())",
        "0,none,,"
    )]
    [InlineData(
        "(x => (x.currentTime = 99, [x.effect.getComputedTiming().currentIteration, x.effect.getComputedTiming().progress]))(a.animate({ opacity: 1 }, { duration: 0, iterations: 2, iterationStart: 1, fill: 'both' }))",
        "2,1"
    )]
    [InlineData(
        "[120, 20, -10].map(at => { const x = a.animate({ opacity: 1 }, 100); x.pause(); x.currentTime = at; const n = a.getAnimations().length; x.cancel(); return n })",
        "0,1,1"
    )]
    [InlineData("(x => (x.pause(), x.currentTime = 20, o()))(a.animate({ opacity: 1 }, '100'))", "0.6")]
    [InlineData(
        "(x => (x.pause(), x.currentTime = -60, o()))(a.animate({ opacity: [0, 1] }, { duration: 200, delay: -150 }))",
        "0.5"
    )]
    public void An_animation_sets_what_its_frames_say_at_its_time(string script, string expected)
    {
        using Scripted.Page page = Open();
        Assert.Equal(expected, page.Eval(script));
    }

    [Theory]
    [InlineData(
        "a.animate({ opacity: 1 }, -1)",
        "TypeError: Failed to execute 'animate' on 'Element': duration must be non-negative or auto"
    )]
    [InlineData(
        "a.animate([{ opacity: 1, offset: 2 }], 1)",
        "TypeError: Failed to execute 'animate' on 'Element': Offsets must be null or in the range [0,1]."
    )]
    [InlineData(
        "a.animate({ opacity: 1 }, { easing: 'q' })",
        "TypeError: Failed to execute 'animate' on 'Element': 'q' is not a valid value for easing"
    )]
    [InlineData(
        "a.animate({ opacity: 1 }, { duration: 1, iterations: Infinity }).reverse()",
        "InvalidStateError: Failed to execute 'reverse' on 'Animation': Cannot play reversed Animation with infinite target effect end."
    )]
    [InlineData("a.animate(1, 1)", "TypeError: Failed to execute 'animate' on 'Element': parameter 1 is not of type 'object'.")]
    [InlineData("a.animate()", "TypeError: Failed to execute 'animate' on 'Element': 1 argument required, but only 0 present.")]
    [InlineData(
        "a.animate({ opacity: 1 }, { duration: 1, iterations: Infinity }).finish()",
        "InvalidStateError: Failed to execute 'finish' on 'Animation': Cannot finish Animation with an infinite target effect end."
    )]
    public void What_is_no_animation_is_refused(string script, string expected)
    {
        using Scripted.Page page = Open();
        Assert.Equal(expected, page.Throws(script));
    }

    // Also where the page shows no motion, whose scripts wait for the end as well.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Its_promises_and_events_come_on_the_pages_clock(bool animates)
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            """
            const a = document.getElementById('a'), log = [];
            const gone = a.animate({ opacity: [0, 1] }, 1000);
            gone.oncancel = e => log.push('oncancel ' + e.currentTime);
            gone.finished.catch(e => log.push('rejected ' + e.name + ' ' + e.message));
            gone.cancel();
            const x = a.animate({ opacity: [0, 1] }, 60);
            x.ready.then(v => log.push('ready ' + (v === x) + ' ' + x.playState));
            x.finished.then(v => log.push('finished ' + (v === x) + ' ' + x.playState));
            x.onfinish = e => log.push('onfinish ' + e.type + ' ' + e + ' ' + e.currentTime);
            x.addEventListener('finish', () => log.push('listener'));
            """,
            animates: animates
        );
        for (int i = 0; i < 5; i++)
            page.Advance(20);
        Assert.Equal(
            "rejected AbortError The user aborted a request.|oncancel null|ready true running|finished true finished|onfinish finish [object AnimationPlaybackEvent] 60|listener",
            page.Eval("log.join('|')")
        );
        Assert.Equal("0.5", page.Eval("getComputedStyle(a).opacity"));
    }

    [Fact]
    public void Its_values_move_with_the_clock()
    {
        using Scripted.Page page = Open();
        page.Do("a.animate({ opacity: [0, 1] }, { duration: 1000, fill: 'forwards' })");
        page.Advance(1);
        page.Advance(500);
        Assert.InRange(double.Parse(page.Eval("o()"), System.Globalization.CultureInfo.InvariantCulture), 0.49, 0.51);
        page.Advance(600);
        Assert.Equal("1", page.Eval("o()"));
    }

    // The page sleeps until its style moves again.
    [Theory]
    [InlineData("{ duration: 100, endDelay: 500, fill: 'both' }", "x.reverse()", 550)]
    [InlineData("{ duration: 200, delay: 1000, fill: 'both' }", "x.playbackRate = 2", 550)]
    public void A_rate_moves_the_time_at_which_it_starts(string timing, string act, double after)
    {
        using Scripted.Page page = Open();
        page.Do($"const x = a.animate({{ opacity: [0, 1] }}, {timing}); {act}");
        page.Advance(0);
        TimeSpan end = page.Host.Now + TimeSpan.FromMilliseconds(after);
        while (page.View.NextWake is { } wake && wake < end)
            page.Advance(Math.Max(1, (wake - page.Host.Now).TotalMilliseconds));
        Assert.InRange(double.Parse(page.Eval("o()"), System.Globalization.CultureInfo.InvariantCulture), 0.3, 0.7);
    }

    // Without motion the end shows at once, as that of an animation of a sheet does.
    [Fact]
    public void A_page_without_motion_shows_the_end_at_once()
    {
        using Scripted.Page page = Open(animates: false);
        page.Do("a.animate({ opacity: [0, 1] }, { duration: 1000, fill: 'forwards' })");
        page.Advance(1);
        Assert.Equal("1", page.Eval("o()"));
    }

    // One for each move of the pointer is not kept for good.
    [Fact]
    public void An_ended_animation_that_later_ones_cover_is_let_go()
    {
        using Scripted.Page page = Open();
        page.Do(
            """
            for (let i = 0; i < 50; i++) a.animate({ opacity: i / 100 }, { duration: 10, fill: 'forwards' });
            a.getAnimations()[0].onremove = e => log.push(e.type);
            """
        );
        for (int i = 0; i < 3; i++)
            page.Advance(20);
        Assert.Equal("1 remove 0.49", page.Eval("[a.getAnimations().length, log, o()].join(' ')"));
    }

    // An animation outlives the time in which its element has no box, and shows again with it.
    [Fact]
    public void A_hidden_element_keeps_its_animation()
    {
        using Scripted.Page page = Open();
        page.Do("a.animate({ opacity: [0, 0.25] }, { duration: 10, fill: 'forwards' }); a.style.display = 'none'");
        page.Advance(20);
        page.Advance(20);
        page.Do("a.style.display = ''");
        page.Advance(20);
        Assert.Equal("0.25", page.Eval("o()"));
    }

    [Fact]
    public void More_than_the_page_may_run_ends_nothing()
    {
        using Scripted.Page page = Open();
        page.Do("for (let i = 0; i < 3000; i++) a.animate({ opacity: [0, 1] }, { duration: 1e9, iterations: Infinity })");
        page.Advance(20);
        Assert.Equal("3000", page.Eval("a.getAnimations().length"));
    }

    // What the frames were read from counts as long as the animation is there.
    [Fact]
    public void Long_frames_count_on_the_heap()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            "const a = document.getElementById('a'), kept = [];",
            limits: new WebLimits
            {
                Scripts = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = 24 * 1024 * 1024 },
            }
        );
        for (int i = 0; i < 60 && page.View.Dom!.Engine.StoppedBy is null; i++)
            page.View.Dom.Engine.Evaluate(
                "kept.push(new KeyframeEffect(a, { left: 'var(--x, ' + 'a '.repeat(2e4) + ')' }, 1)); 0"
            );
        Assert.Equal(ScriptErrorKind.Limit, page.View.Dom!.Engine.StoppedBy?.Kind);
    }

    [Theory]
    [InlineData("const x = a.animate({ opacity: [0, 1] }, 1e9); x.id = 'i'.repeat(1e6) + n++; kept.push(x)")]
    [InlineData(
        "const x = a.animate(Array.from({ length: 200 }, () => ({ all: 'var(--x)' })), 1e9); x.pause(); x.currentTime = 1; o(); kept.push(x)"
    )]
    public void Names_and_tracks_of_animations_count_on_the_heap(string source)
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            "const a = document.getElementById('a'), kept = [], o = () => getComputedStyle(a).opacity; let n = 0;",
            limits: new WebLimits
            {
                Scripts = new ScriptLimits { MaxTaskAllocation = long.MaxValue, MaxLiveBytes = 512 * 1024 * 1024 },
            },
            animates: true
        );
        page.Do($"{{ {source} }}");
        long before = page.View.Dom!.Realm.Heap.LiveBytes();
        page.Do($"for (let i = 0; i < 10; i++) {{ {source} }}");
        Assert.InRange(page.View.Dom!.Realm.Heap.LiveBytes() - before, 3_500_000, long.MaxValue);
    }

    // A shorthand sets hundreds of properties in each frame.
    [Fact]
    public void The_properties_of_frames_are_steps()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            "const x = document.getElementById('a').animate(Array.from({ length: 50 }, () => ({ all: 'var(--x)' })), 1);"
        );
        var animation = (DomAnimation)page.View.Dom!.Engine.Evaluate("x").Value.ObjectOrNull!;
        var meter = new Darkraise.Tests.Layout.LayoutBudgetTests.Meter();
        int tracks = new Darkraise.Css.Cascade.CssKeyframes("", animation.Effect!.Keyframes.Frames, [])
            .TracksOf(default, meter)
            .Count;
        Assert.InRange(tracks, 200, 1000);
        Assert.InRange(meter.Steps, 50 * tracks, long.MaxValue);
    }
}
