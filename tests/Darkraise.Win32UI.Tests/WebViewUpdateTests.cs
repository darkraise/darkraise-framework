using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// When the control updates its page by itself (WebPage.NextWake) and tells its host of new issues.
[Collection("ThemeManager")]
public sealed class WebViewUpdateTests
{
    public WebViewUpdateTests() => ThemeManager.Initialize();

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    // A wait costs no frame ticks: the control sleeps on its timer until the page's own is due.
    [Fact]
    public void A_page_that_stopped_before_the_view_had_a_size_is_shown_once_it_has_one()
    {
        using var web = new WebViewHarness(0, 0);
        web.Host.AdvancePerCheck = TimeSpan.FromSeconds(3);
        web.Load("<div style='height: 40px'></div>");
        Assert.Contains(web.View.Report.Items, item => item.Message.Contains("stopped updating", StringComparison.Ordinal));
        web.Host.AdvancePerCheck = TimeSpan.Zero;

        web.View.ArrangeOverride(new Rectangle(0, 0, 400, 300));
        web.Settle();

        Assert.Equal((400f, 300f), (web.Page.Frame!.Width, web.Page.Frame.Height));
        Assert.DoesNotContain(web.View.Report.Items, item => item.Message.Contains("stopped updating", StringComparison.Ordinal));
    }

    [Fact]
    public void A_far_timer_waits_without_frame_ticks_and_runs_on_time()
    {
        using var web = new WebViewHarness().Load(
            "<div id=a style='height: 10px'></div><script>setTimeout(() => document.querySelector('#a').style.height = '30px', 400);</script>"
        );
        Assert.False(web.View.IsTicking);
        Assert.Equal(web.Host.Now + Ms(400), web.WakeAt);

        web.Run(Ms(399));
        Assert.Equal(10, web.View.BoxOf("#a")!.Value.Height);
        web.Run(Ms(1));

        Assert.Equal(30, web.View.BoxOf("#a")!.Value.Height);
        Assert.False(web.View.IsTicking);
        Assert.Null(web.WakeAt);
    }

    [Fact]
    public void Animation_frames_and_short_timers_come_with_the_frame_ticks()
    {
        using var web = new WebViewHarness().Load(
            "<script>let n = 0; const f = () => { document.title = ++n; if (n < 10) requestAnimationFrame(f); }; requestAnimationFrame(f);</script>"
        );
        Assert.True(web.View.IsTicking);

        web.Run(Ms(300));

        Assert.Equal("10", web.View.Title);
        Assert.False(web.View.IsTicking);
    }

    [Fact]
    public void A_view_without_a_page_asks_for_no_tick_and_no_timer()
    {
        using var web = new WebViewHarness().Load("<script>setInterval(() => {}, 10);</script>");
        Assert.True(web.View.IsTicking);
        web.View.Source = null;
        web.View.LoadHtml("<script>setTimeout(() => {}, 9000);</script>", AppContext.BaseDirectory);
        web.Settle();
        Assert.NotNull(web.WakeAt);

        web.View.Source = "gone.html";
        web.View.Source = null;

        Assert.False(web.View.IsTicking);
        Assert.Null(web.WakeAt);
    }

    // A script that fails at every frame would have the host rebuild its list at each one.
    [Fact]
    public void New_issues_are_told_at_once_and_then_four_times_a_second_at_most()
    {
        using var web = new WebViewHarness();
        int told = 0;
        web.View.ReportChanged += (_, _) => told++;
        web.Load("<script>undefinedAtLoad();</script><script>setTimeout(() => setInterval(() => later(), 10), 1000);</script>");
        Assert.Single(web.View.Report.Items);
        Assert.Equal(0, told);

        web.Run(Ms(1050));
        Assert.Equal(1, told);
        web.Run(Ms(1000));

        Assert.InRange(told, 4, 5);
        Assert.Equal(2, web.View.Report.Items.Count);
    }
}
