using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

/// <summary>Smooth scrolling: where it ends, when and what stops it is as Chrome 150 has it.</summary>
[Trait("Category", "Webview")]
public sealed class SmoothScrollTests
{
    private const string Html = """
        <!doctype html><style>body{margin:0}#s{width:200px;height:100px;overflow:auto}#in{height:5000px;width:3000px}
        #c{scroll-behavior:smooth;width:200px;height:100px;overflow:auto}</style>
        <div id=s><div id=in></div></div><div id=c><div style="height:900px"></div><p id=t style="margin:0;height:20px">t</p><div style="height:900px"></div></div>
        <div style="height:20000px"></div><p id=z tabindex=0 style="margin:0;height:20px">z</p><div style="height:3000px"></div>
        <script>const s = document.getElementById('s'), c = document.getElementById('c'), t = document.getElementById('t'), z = document.getElementById('z');</script>
        """;

    // The offset right after the call, and where it is 1.3 seconds later.
    [Theory]
    [InlineData("scrollTo({top:1000,behavior:'smooth'})", "scrollY", "0", "1000")]
    [InlineData("scrollTo({top:1000,behavior:'instant'})", "scrollY", "1000", "1000")]
    [InlineData("scrollTo({top:1000})", "scrollY", "1000", "1000")]
    [InlineData("scrollTo({top:1000,behavior:'x'})", "scrollY", "0", "0")]
    [InlineData("s.scrollTo({top:400,left:900,behavior:'smooth'})", "s.scrollTop + s.scrollLeft", "0", "1300")]
    [InlineData("s.scrollTo({top:9999,behavior:'smooth'})", "s.scrollTop", "0", "4900")]
    [InlineData("c.scrollTop = 400", "c.scrollTop", "0", "400")]
    [InlineData("c.scrollTo(0, 300)", "c.scrollTop", "0", "300")]
    [InlineData("c.scrollTo({top:300,behavior:'instant'})", "c.scrollTop", "300", "300")]
    [InlineData("c.scrollBy(0, 100); c.scrollBy(0, 100)", "c.scrollTop", "0", "100")]
    [InlineData("c.scrollTo(0, 100); c.scrollTo({top:350,behavior:'instant'})", "c.scrollTop", "350", "350")]
    [InlineData("scrollTo(0, 100); t.scrollIntoView({behavior:'smooth'})", "c.scrollTop + ' ' + scrollY", "0 100", "900 100")]
    [InlineData("z.scrollIntoView({behavior:'smooth'})", "scrollY", "0", "20200")]
    [InlineData("document.documentElement.style.scrollBehavior = 'smooth'; location.hash = 'z'", "scrollY", "0", "20200")]
    [InlineData("document.documentElement.style.scrollBehavior = 'smooth'; scrollTo(0, 90)", "scrollY", "0", "90")]
    public void A_scroll_ends_where_it_was_sent(string run, string offset, string atOnce, string after)
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, run);
        Assert.Equal(atOnce, page.Eval(offset));
        Pass(page, 1300);
        Assert.Equal(after, page.Eval(offset));
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void It_moves_a_step_at_each_update_and_tells_of_each()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(
            page,
            "globalThis.seen = []; addEventListener('scroll', () => seen.push(scrollY)); scrollTo({top:1000,behavior:'smooth'})"
        );
        Assert.Equal(page.Host.Now, page.View.NextWake);
        // 1000 px last 527 ms, of which the middle ones are the fastest.
        Pass(page, 208);
        double early = double.Parse(page.Eval("scrollY"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(early, 600, 900);
        Assert.Equal(early, page.View.Frame!.ScrollY, 1);
        Pass(page, 288);
        Assert.InRange(double.Parse(page.Eval("scrollY"), System.Globalization.CultureInfo.InvariantCulture), 990, 999.99);
        Pass(page, 48);
        Assert.Equal("1000", page.Eval("scrollY"));
        Assert.Equal(
            "true",
            page.Eval("seen.length > 25 && seen.every((y, i) => !i || y > seen[i - 1]) && seen.at(-1) === 1000")
        );
    }

    [Fact]
    public void One_sent_to_the_same_place_at_each_frame_goes_on()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, "(function f() { s.scrollTo({top:806,behavior:'smooth'}); requestAnimationFrame(f); })()");
        Pass(page, 500);
        Assert.Equal("806", page.Eval("s.scrollTop"));
    }

    [Fact]
    public void Another_target_turns_it_round_from_where_it_is()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, "s.scrollTo({top:2000,behavior:'smooth'})");
        Pass(page, 192);
        Run(page, "s.scrollTo({top:0,behavior:'smooth'})");
        Assert.Equal("true", page.Eval("s.scrollTop > 200"));
        Pass(page, 800);
        Assert.Equal("0", page.Eval("s.scrollTop"));
    }

    [Fact]
    public void The_wheel_stops_it()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, "scrollTo({top:1000,behavior:'smooth'})");
        Pass(page, 96);
        float before = page.View.Frame!.ScrollY;
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Wheel, 500, 500) { DeltaY = 48 });
        Pass(page, 1300);
        Assert.Equal(before + 48, page.View.Frame!.ScrollY, 1);
    }

    [Fact]
    public void It_is_at_once_for_who_prefers_less_motion()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        page.View.PrefersReducedMotion = true;
        Run(page, "scrollTo({top:1000,behavior:'smooth'}); c.scrollTop = 400");
        Assert.Equal("1000 400", page.Eval("scrollY + ' ' + c.scrollTop"));
    }

    [Fact]
    public void Boxes_that_glide_together_take_what_is_in_them_along()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, "scrollTo({top:50,behavior:'smooth'}); s.scrollTo({top:4000,behavior:'smooth'}); c.scrollTop = 900");
        Pass(page, 96);
        Assert.Equal(
            "true",
            page.Eval(
                "scrollY > 0 && s.scrollTop > 0 && c.scrollTop > 0 && s.firstChild.getBoundingClientRect().top === -scrollY - s.scrollTop && t.getBoundingClientRect().top === 1000 - scrollY - c.scrollTop"
            )
        );
    }

    [Fact]
    public void A_box_that_goes_away_or_shrinks_ends_it()
    {
        using Scripted.Page page = Scripted.OpenHtml(Html);
        Run(page, "s.scrollTo({top:4000,behavior:'smooth'}); c.scrollTop = 900");
        Pass(page, 96);
        Run(page, "s.remove(); c.firstChild.style.height = '10px'; c.lastChild.style.height = '10px'");
        Pass(page, 1300);
        Assert.Equal("0", page.Eval("c.scrollTop"));
        Assert.Null(page.View.NextWake);
    }

    private static void Run(Scripted.Page page, string script) => page.Eval($"(() => {{ {script} }})()");

    private static void Pass(Scripted.Page page, int milliseconds)
    {
        for (int at = 0; at < milliseconds; at += 16)
        {
            page.Host.Advance(TimeSpan.FromMilliseconds(16));
            page.Host.RunUntilIdle();
            page.View.Update();
        }
    }
}
