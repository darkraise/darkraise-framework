using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// IntersectionObserver and ResizeObserver, in the frame after the animation callbacks, as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class ObserverTests
{
    private const string Script = """
        var log = [];
        const text = () => log.splice(0).join('; '), $ = id => document.getElementById(id);
        const R = r => [r.x, r.y, r.width, r.height].map(v => Math.round(v * 100) / 100).join(',');
        const sight = (name, options, ...ids) => {
            const o = new IntersectionObserver(function (entries, self) {
                for (const e of entries)
                    log.push([name + e.target.id, e.isIntersecting, Math.round(e.intersectionRatio * 1e4) / 1e4, R(e.boundingClientRect), R(e.intersectionRect), R(e.rootBounds)].join(' ')
                        + (this === o && self === o ? '' : ' self'));
            }, options);
            ids.forEach(id => o.observe($(id)));
            return o;
        };
        const S = list => list.map(b => b.inlineSize + 'x' + b.blockSize).join('|');
        const size = (name, options, ...ids) => {
            const o = new ResizeObserver(entries => {
                for (const e of entries)
                    log.push([name + e.target.id, R(e.contentRect), S(e.contentBoxSize), S(e.borderBoxSize)].join(' '));
            });
            ids.forEach(id => o.observe($(id), options));
            return o;
        };
        """;

    private const string Sights = """
        <style>body{margin:0}#sc{width:200px;height:100px;overflow:auto;border:10px solid;padding:5px}</style>
        <div id=a style="width:100px;height:100px"></div><div id=z style="width:0;height:0"></div><div id=none style="display:none"></div>
        <div id=sc><div id=in style="width:50px;height:50px"></div><div style="height:100px"></div><div id=in2 style="width:50px;height:50px"></div><div style="height:400px"></div></div>
        <div style="height:1000px"></div><div id=far style="width:100px;height:200px"></div><div style="height:2000px"></div>
        <div style="overflow:hidden;width:100px;height:50px;position:absolute;left:300px;top:0"><div id=tr style="width:80px;height:80px;transform:translate(10px,10px) scale(2)"></div></div>
        <div id=ab style="position:absolute;left:300px;top:200px;width:50px;height:50px;overflow:hidden"><div id=esc style="position:fixed;left:700px;top:0;width:200px;height:100px"></div></div>
        <div style="position:absolute;left:300px;top:300px;width:100px;height:100px;clip-path:inset(10px 20px)"><div id=clin style="width:100px;height:100px"></div></div>
        <div style="position:absolute;left:300px;top:420px;width:50px;height:50px;overflow-x:clip"><div id=oxin style="width:100px;height:100px"></div></div>
        <div style="position:absolute;left:300px;top:480px;width:50px;height:20px;padding:10px;clip-path:inset(0) content-box"><div id=clco style="width:100px;height:40px;margin:-10px"></div></div>
        <div style="position:absolute;left:450px;top:480px;height:20px;content-visibility:hidden"><div id=skip style="width:100px;height:10px"></div></div>
        <div id=off style="position:absolute;left:-100px;top:10px;width:100px;height:10px"></div>
        """;

    private static void Run(Scripted.Page page, string script)
    {
        Assert.Null(page.View.Dom!.Engine.Evaluate(script).Error);
        page.Settle();
    }

    [Theory]
    [InlineData("a", "true 1 0,0,100,100 0,0,100,100 0,0,800,600")]
    [InlineData("z", "true 1 0,100,0,0 0,100,0,0 0,0,800,600")]
    [InlineData("none", "false 0 0,0,0,0 0,0,0,0 0,0,0,0")]
    [InlineData("in", "true 1 15,115,50,50 15,115,50,50 0,0,800,600")]
    [InlineData("in2", "false 0 15,265,50,50 0,0,0,0 0,0,800,600")]
    [InlineData("far", "false 0 0,1230,100,200 0,0,0,0 0,0,800,600")]
    [InlineData("tr", "true 0.1953 270,-30,160,160 300,0,100,50 0,0,800,600")]
    [InlineData("esc", "true 0.5 700,0,200,100 700,0,100,100 0,0,800,600")]
    [InlineData("clin", "true 0.48 300,300,100,100 320,310,60,80 0,0,800,600")]
    [InlineData("oxin", "true 0.5 300,420,100,100 300,420,50,100 0,0,800,600")]
    [InlineData("clco", "true 0.25 300,480,100,40 310,490,50,20 0,0,800,600")]
    [InlineData("skip", "false 0 0,0,0,0 0,0,0,0 0,0,0,0")]
    [InlineData("off", "true 0 -100,10,100,10 0,10,0,10 0,0,800,600")]
    public void The_first_look_tells_where_a_target_is_in_the_viewport(string id, string expected)
    {
        using Scripted.Page page = Scripted.Open(Sights, Script + $"sight('', {{}}, '{id}');");
        page.Settle();
        Assert.Equal($"{id} {expected}", page.Eval("text()"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void A_scroller_is_a_root_and_thresholds_say_when_to_tell()
    {
        using Scripted.Page page = Scripted.Open(
            Sights,
            Script
                + "sight('', { root: $('sc'), threshold: [0, .5, 1] }, 'in', 'in2', 'a', 'sc'); sight('ab ', { root: $('ab') }, 'esc');"
        );
        page.Settle();
        Assert.Equal(
            "in true 1 15,115,50,50 15,115,50,50 10,110,210,110; in2 false 0 15,265,50,50 0,0,0,0 10,110,210,110; "
                + "a false 0 0,0,0,0 0,0,0,0 0,0,0,0; sc false 0 0,0,0,0 0,0,0,0 0,0,0,0; ab esc false 0 0,0,0,0 0,0,0,0 0,0,0,0",
            page.Eval("text()")
        );
        Run(page, "$('sc').scrollTop = 30");
        Assert.Equal("in true 0.5 15,85,50,50 15,110,50,25 10,110,210,110", page.Eval("text()"));
        Run(page, "$('sc').scrollTop = 55");
        Assert.Equal(
            "in true 0 15,60,50,50 15,110,50,0 10,110,210,110; in2 true 0.2 15,210,50,50 15,210,50,10 10,110,210,110",
            page.Eval("text()")
        );
        Run(page, "$('sc').scrollTop = 60");
        Assert.Equal("in false 0 15,55,50,50 0,0,0,0 10,110,210,110", page.Eval("text()"));
        Run(page, "$('sc').style.display = 'none'");
        Assert.Equal("in2 false 0 0,0,0,0 0,0,0,0 0,0,0,0", page.Eval("text()"));
    }

    [Fact]
    public void The_page_scrolling_and_a_margin_bring_a_target_into_view()
    {
        using Scripted.Page page = Scripted.Open(
            Sights,
            Script + "sight('m ', { rootMargin: '0px -10% 1000px 0px' }, 'far'); const v = sight('', { threshold: .5 }, 'far');"
        );
        page.Settle();
        Assert.Equal(
            "m far true 1 0,1230,100,200 0,1230,100,200 0,0,720,1600; far false 0 0,1230,100,200 0,0,0,0 0,0,800,600",
            page.Eval("text()")
        );
        Run(page, "scrollTo(0, 670)");
        Assert.Equal("", page.Eval("text()"));
        Run(page, "scrollTo(0, 800)");
        Assert.Equal("far true 0.85 0,430,100,200 0,430,100,170 0,0,800,600", page.Eval("text()"));
        Run(page, "v.disconnect(); $('far').remove()");
        Assert.Equal("m far false 0 0,0,0,0 0,0,0,0 0,0,0,0", page.Eval("text()"));
    }

    [Theory]
    [InlineData("10px 5%", "10px 5% 10px 5%")]
    [InlineData(" -10px  ", "-10px -10px -10px -10px")]
    [InlineData("", "0px 0px 0px 0px")]
    [InlineData("10.7px 3.2%", "10px 3.2% 10px 3.2%")]
    [InlineData("-1.2px -0.5px", "-2px -1px -2px -1px")]
    [InlineData("1e1px +5PX .5px", "10px 5px 0px 5px")]
    public void A_margin_is_read(string margin, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, page.Eval($"new IntersectionObserver(() => {{}}, {{ rootMargin: '{margin}' }}).rootMargin"));
    }

    [Theory]
    [InlineData("", "TypeError: Failed to construct 'IntersectionObserver': 1 argument required, but only 0 present.")]
    [InlineData("1", "TypeError: Failed to construct 'IntersectionObserver': parameter 1 is not of type 'Function'.")]
    [InlineData(
        "f, { threshold: 2 }",
        "RangeError: Failed to construct 'IntersectionObserver': Threshold values must be numbers between 0 and 1"
    )]
    [InlineData(
        "f, { threshold: [0, NaN] }",
        "TypeError: Failed to construct 'IntersectionObserver': Failed to read the 'threshold' property from 'IntersectionObserverInit': The provided double value is non-finite."
    )]
    [InlineData(
        "f, { rootMargin: '10' }",
        "SyntaxError: Failed to construct 'IntersectionObserver': rootMargin must be specified in pixels or percent."
    )]
    [InlineData(
        "f, { rootMargin: '1px 2px 3px 4px 5px' }",
        "SyntaxError: Failed to construct 'IntersectionObserver': Extra text found at the end of rootMargin."
    )]
    [InlineData(
        "f, { root: 1 }",
        "TypeError: Failed to construct 'IntersectionObserver': Failed to read the 'root' property from 'IntersectionObserverInit': The provided value is not of type '(Document or Element)'."
    )]
    public void What_an_observer_cannot_be_made_of_is_refused(string arguments, string expected)
    {
        using Scripted.Page page = Scripted.Open("", "const f = () => {};");
        Assert.Equal(expected, page.Throws($"new IntersectionObserver({arguments})"));
    }

    [Fact]
    public void An_observer_has_its_options_and_its_records()
    {
        using Scripted.Page page = Scripted.Open("", "const o = new IntersectionObserver(() => {}, { threshold: [1, 0, .5] });");
        Assert.Equal(
            "0,0.5,1 null true true 0 false 0",
            page.Eval(
                "[o.thresholds.join(), String(o.root), Object.isFrozen(o.thresholds), o.thresholds === o.thresholds, o.delay, o.trackVisibility, o.takeRecords().length].join(' ')"
            )
        );
        Assert.Equal("0", page.Eval("new IntersectionObserver(() => {}, { threshold: [] }).thresholds"));
        Assert.Equal("true", page.Eval("new IntersectionObserver(() => {}, { root: document }).root === document"));
        Assert.Equal(
            "TypeError: Failed to execute 'observe' on 'IntersectionObserver': parameter 1 is not of type 'Element'.",
            page.Throws("o.observe(1)")
        );
    }

    private const string Boxes = """
        <style>body{margin:0}</style>
        <div id=a style="width:100px;height:40px;padding:5px 7px;border:3px solid"></div><span id=s>x</span><div id=n style="display:none"></div>
        <div id=bb style="box-sizing:border-box;width:100px;height:40px;padding:5px;border:3px solid"></div>
        <svg id=svg width=40 height=30><rect id=re x=5 y=6 width=20 height=10></rect></svg><div id=z></div>
        <div style="width:300px"><div id=c style="width:50%;height:10px"><div id=d style="height:5px"></div></div></div>
        """;

    [Fact]
    public void The_first_look_tells_every_size_and_then_the_watched_box_alone()
    {
        using Scripted.Page page = Scripted.Open(Boxes, Script + "size('', {}, 'a', 's', 'n', 'bb', 'svg', 're', 'z');");
        page.Settle();
        Assert.Equal(
            "a 7,5,100,40 100x40 120x56; s 0,0,0,0 0x0 0x0; n 0,0,0,0 0x0 0x0; bb 5,5,84,24 84x24 100x40; "
                + "svg 0,0,40,30 40x30 40x30; re 0,0,20,10 20x10 20x10; z 0,0,800,0 800x0 800x0",
            page.Eval("text()")
        );
        Run(page, "$('a').style.borderWidth = '9px'");
        Assert.Equal("", page.Eval("text()"));
        Run(page, "size('border ', { box: 'border-box' }, 'a')");
        Assert.Equal("border a 7,5,100,40 100x40 132x68", page.Eval("text()"));
        Run(page, "$('a').style.borderWidth = '4px'");
        Assert.Equal("border a 7,5,100,40 100x40 122x58", page.Eval("text()"));
        Run(page, "$('a').style.display = 'none'");
        Assert.Equal("a 0,0,0,0 0x0 0x0; border a 0,0,0,0 0x0 0x0", page.Eval("text()"));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void A_callback_that_resizes_its_own_target_is_told_with_the_next_frame()
    {
        using Scripted.Page page = Scripted.Open(
            Boxes,
            Script
                + """
                let k = 0;
                addEventListener('error', e => log.push([e.message, e.lineno, e.error, e.cancelable].join(' ')));
                new ResizeObserver(es => { k++; log.push('c ' + es[0].contentRect.height); if (k < 3) $('c').style.height = 10 + 5 * k + 'px'; }).observe($('c'));
                """
        );
        const string Loop = "ResizeObserver loop completed with undelivered notifications. 0  true";
        Assert.Equal($"c 10; {Loop}", page.Eval("text()"));
        page.Settle();
        Assert.Equal($"c 15; {Loop}; c 20", page.Eval("text()"));
        Assert.Empty(page.ScriptIssues);
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void A_callback_that_resizes_what_is_deeper_is_told_in_the_same_frame()
    {
        using Scripted.Page page = Scripted.Open(
            Boxes,
            Script
                + """
                addEventListener('error', () => log.push('error'));
                const h = new ResizeObserver(es => { for (const e of es) { log.push(e.target.id + ' ' + e.contentRect.height); if (e.target.id === 'c') $('d').style.height = e.contentRect.height * 2 + 'px'; } });
                h.observe($('c')); h.observe($('d'));
                """
        );
        Assert.Equal("c 10; d 5; d 20", page.Eval("text()"));
        page.Eval("$('c').style.height = '40px'");
        page.View.Update();
        Assert.Equal("c 40; d 80", page.Eval("text()"));
    }

    [Fact]
    public void What_the_pointer_hovers_is_measured_too()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0}#h{width:50px;height:50px}#h:hover{height:70px}</style><div id=h></div>",
            Script + "size('', {}, 'h');"
        );
        Assert.Equal("h 0,0,50,50 50x50 50x50", page.Eval("text()"));
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 10, 10));
        page.Settle();
        Assert.Equal("h 0,0,50,70 50x70 50x70", page.Eval("text()"));
        Assert.Null(page.View.NextWake);
    }

    // A transform moves boxes without a new layout.
    [Fact]
    public void What_a_hover_moves_out_of_view_is_measured_too()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0}#h{width:50px;height:50px}#h:hover{transform:translate(-5000px,0)}</style><div id=h></div>",
            Script + "new IntersectionObserver(es => log.push(es[0].isIntersecting)).observe($('h'));"
        );
        Assert.Equal("true", page.Eval("text()"));
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 10, 10));
        page.Settle();
        Assert.Equal("false", page.Eval("text()"));
    }

    [Fact]
    public void Sizes_come_after_the_animation_frame_and_before_what_is_in_view()
    {
        using Scripted.Page page = Scripted.Open(
            Boxes,
            Script
                + """
                new IntersectionObserver(() => log.push('sight')).observe($('c'));
                const r = new ResizeObserver(() => { log.push('size'); Promise.resolve().then(() => log.push('micro')); });
                r.observe($('c'));
                new ResizeObserver(() => { throw new Error('boom'); }).observe($('c'));
                new ResizeObserver(() => log.push('size 2')).observe($('d'));
                requestAnimationFrame(() => log.push('frame'));
                """
        );
        page.Settle();
        Assert.Equal("frame; size; micro; size 2; sight", page.Eval("text()"));
        Assert.Contains("boom", Assert.Single(page.ScriptIssues).Message);
        Run(page, "r.observe($('c'))");
        Assert.Equal("", page.Eval("text()"));
        Run(page, "r.unobserve($('c')); r.observe($('c'))");
        Assert.Equal("size; micro", page.Eval("text()"));
        Run(page, "$('c').remove()");
        Assert.Equal("size; micro; size 2; sight", page.Eval("text()"));
        Assert.Equal(
            "TypeError: Failed to execute 'observe' on 'ResizeObserver': Failed to read the 'box' property from 'ResizeObserverOptions': The provided value 'x' is not a valid enum value of type ResizeObserverBoxOptions.",
            page.Throws("r.observe(document.body, { box: 'x' })")
        );
    }

    // Margins in percent are whole pixels, and a scroll margin widens what scrolls: the scrollers around a target and the root.
    [Theory]
    [InlineData("{ rootMargin: '-0.3%' }", "overflow:auto", 0, "t true 0.9702 0,0,100,100 2,1,98,99 2,1,796,598")]
    [InlineData("{ scrollMargin: '50px' }", "overflow:hidden", 120, "t true 0.3 0,120,100,100 0,120,100,30 0,0,800,600")]
    [InlineData("{ scrollMargin: '50px' }", "overflow:clip", 120, "t false 0 0,120,100,100 0,0,0,0 0,0,800,600")]
    [InlineData(
        "{ scrollMargin: '50%' }",
        "overflow:auto;border:5px solid",
        120,
        "t true 0.3 5,125,100,100 5,125,100,30 0,0,800,600"
    )]
    [InlineData("{ scrollMargin: '2.9%' }", "overflow:auto", 101, "t true 0.01 0,101,100,100 0,101,100,1 0,0,800,600")]
    [InlineData("{ scrollMargin: '-10px' }", "overflow:auto", 0, "t true 0.64 0,0,100,100 10,10,80,80 0,0,800,600")]
    [InlineData("{ scrollMargin: '50px' }", "height:auto", 620, "t true 0.3 0,620,100,100 0,620,100,30 0,0,800,600")]
    [InlineData(
        "{ root: $('s'), scrollMargin: '30%', rootMargin: '50%' }",
        "overflow:auto;border:5px solid",
        120,
        "t true 0.9 5,125,100,100 5,125,100,90 -45,-45,200,200"
    )]
    [InlineData("{ root: $('s'), scrollMargin: '50px' }", "", 120, "t false 0 0,120,100,100 0,0,0,0 0,0,100,100")]
    public void Margins_widen_the_root_and_what_scrolls(string options, string style, int above, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            $"<style>body{{margin:0}}</style><div id=s style='width:100px;height:100px;{style}'><div style='height:{above}px'></div>"
                + "<div id=t style='width:100px;height:100px'></div></div>",
            Script + $"sight('', {options}, 't');"
        );
        page.Settle();
        Assert.Equal(expected, page.Eval("text()"));
    }

    [Fact]
    public void What_a_closed_details_element_hides_is_neither_in_view_nor_measured()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0}</style><details id=d><summary id=sum style='height:20px'></summary><div id=t style='width:100px;height:100px'></div></details>",
            Script + "sight('', {}, 't'); size('size ', {}, 't'); size('', {}, 'sum');"
        );
        page.Settle();
        Assert.Equal("sum 0,0,800,20 800x20 800x20; t false 0 0,0,0,0 0,0,0,0 0,0,0,0", page.Eval("text()"));
        Run(page, "$('d').open = true");
        Assert.Equal("size t 0,0,100,100 100x100 100x100; t true 1 0,20,100,100 0,20,100,100 0,0,800,600", page.Eval("text()"));
        Run(page, "$('d').open = false");
        Assert.Equal("t false 0 0,0,0,0 0,0,0,0 0,0,0,0", page.Eval("text()"));
    }

    [Fact]
    public void Options_are_an_object_and_thresholds_are_floats()
    {
        using Scripted.Page page = Scripted.Open("<p id=p></p>", Script);
        Assert.Equal("0.30000001192092896", page.Eval("new IntersectionObserver(() => {}, { threshold: .3 }).thresholds"));
        Assert.Equal("0", page.Eval("new IntersectionObserver(() => {}, null).thresholds"));
        Assert.Equal(
            "TypeError: Failed to construct 'IntersectionObserver': The provided value is not of type 'IntersectionObserverInit'.",
            page.Throws("new IntersectionObserver(() => {}, 5)")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'observe' on 'ResizeObserver': The provided value is not of type 'ResizeObserverOptions'.",
            page.Throws("new ResizeObserver(() => {}).observe(p, 5)")
        );
        Assert.Equal(
            "SyntaxError: Failed to construct 'IntersectionObserver': rootMargin must be specified in pixels or percent.",
            page.Throws("new IntersectionObserver(() => {}, { rootMargin: '5.px' })")
        );
    }
}
