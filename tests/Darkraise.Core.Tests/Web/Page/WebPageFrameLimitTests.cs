using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebPageFrameLimitTests
{
    private readonly FakeNetwork _network = new();

    private NetworkPage Open(string body, WebLimits? limits = null)
    {
        _network.Html(FrameSites.Top, "<!doctype html><script></script>" + body);
        NetworkPage page = _network.Page(limits: limits);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        return page;
    }

    private const string Busy =
        "<p>Busy</p><script>n = 0; setInterval(() => { n++; const end = performance.now() + 900; while (performance.now() < end); }, 10)</script>";

    [Fact]
    public void The_frame_that_took_the_most_is_stopped_when_all_took_too_much()
    {
        _network.Html(FrameSites.Own, Busy).Html(FrameSites.Other, "<p>Calm</p>");
        using NetworkPage page = Open(
            $"<iframe src='{FrameSites.Other}'></iframe>"
                + string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 10)),
            new WebLimits { LayoutTimeout = TimeSpan.FromSeconds(60) }
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);

        page.Advance(10);

        Assert.Contains(
            page.Issues,
            issue => issue.Message.Contains("took more than their part of the time", StringComparison.Ordinal)
        );
        Assert.Equal(FrameSites.Other, page.Frame().Address);
        Assert.Contains(page.View.FramePages, frame => frame.Address is null);
    }

    [Fact]
    public void One_update_gives_the_frames_a_turn_each_and_goes_on_with_the_next()
    {
        _network.Html(
            FrameSites.Own,
            "<script>n = 0; setInterval(() => { n++; const end = performance.now() + 200; while (performance.now() < end); }, 10)</script>"
        );
        using NetworkPage page = Open(
            string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 3)),
            new WebLimits { LayoutTimeout = TimeSpan.FromMilliseconds(400) }
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);

        page.Advance(10);
        page.Advance(10);

        Assert.Equal(["1", "1", "0"], page.View.FramePages.Select(frame => frame.Eval("n")));
    }

    [Fact]
    public void All_frames_together_hold_no_more_memory_than_a_page()
    {
        _network.Html(
            FrameSites.Own,
            "<script>onmessage = () => { held = []; for (let i = 0; i < 45; i++) held.push('x'.repeat(15000) + i); console.log('held') }</script>"
        );
        using NetworkPage page = Open(
            string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 4)),
            new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 } }
        );

        page.Run("for (let i = 0; i < 4; i++) frames[i].postMessage(1, '*')");
        page.Rest();

        Assert.InRange(page.Log.Count, 2, 3);
        Assert.Contains(
            page.Issues,
            issue => issue.Message.Contains("The scripts of the frames hold more than 8 MiB together", StringComparison.Ordinal)
        );
        Assert.Equal("3", page.Eval("1 + 2"));
    }

    [Fact]
    public void What_a_frame_held_is_free_once_it_is_gone()
    {
        _network.Html(
            FrameSites.Own,
            "<script>held = []; for (let i = 0; i < 45; i++) held.push('x'.repeat(15000) + i); console.log('held')</script>"
        );
        using NetworkPage page = Open(
            "<iframe id=f src=frame.html></iframe>",
            new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 } }
        );

        for (int i = 0; i < 6; i++)
        {
            page.Run("f.contentWindow.location = 'frame.html?" + i + "'; ");
            page.Rest();
            page.Run("e = document.querySelector('iframe'); e.remove(); document.body.append(e)");
            page.Rest();
        }

        Assert.DoesNotContain(page.Issues, issue => issue.Message.Contains("together", StringComparison.Ordinal));
    }

    [Fact]
    public void All_frames_together_hold_no_more_nodes_than_a_page()
    {
        _network.Html(FrameSites.Own, "<div hidden>" + string.Concat(Enumerable.Repeat("<b></b>", 400_000)));
        using NetworkPage page = Open(string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 4)));

        Assert.Equal([true, true, true, false], page.View.FramePages.Select(frame => frame.Address is not null));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("hold as much as one page may", StringComparison.Ordinal));

        page.Run("for (let i = 0; i < 3; i++) document.querySelector('iframe').remove()");
        page.Rest();
        page.Run("document.querySelector('iframe').src = 'frame.html?1'.slice(0, 10)");
        page.Rest();
        Assert.Equal(FrameSites.Own, page.Frame().Address);
    }

    // Each frame's markup takes half a second of the page's clock to run.
    private const string Slow =
        "<script>const end = performance.now() + 500; while (performance.now() < end); console.log('ran')</script>";

    [Fact]
    public void Frames_of_markup_open_one_after_the_other_with_a_turn_of_the_window_between()
    {
        using NetworkPage page = Open("<p id=p></p>");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        page.Run($"p.innerHTML = `{string.Concat(Enumerable.Repeat(FrameSites.Srcdoc(Slow), 4))}`");

        List<int> opened = [];
        for (int i = 0; i < 4; i++)
        {
            page.View.Update();
            opened.Add(page.View.FramePages.Count(frame => frame.Address is not null));
        }

        Assert.Equal([1, 2, 3, 4], opened);
    }

    [Fact]
    public void Frames_whose_markup_is_replaced_all_the_time_take_half_of_it()
    {
        using NetworkPage page = Open("<p id=p></p>");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        page.Run(
            $"p.innerHTML = `{string.Concat(Enumerable.Repeat("<iframe></iframe>", 5))}`;"
                + "setInterval(() => { for (const f of document.querySelectorAll('iframe')) f.srcdoc = `"
                + Slow.Replace("</script>", "<\\/script>", StringComparison.Ordinal)
                + "` }, 100)"
        );
        for (int i = 0; i < 200; i++)
            page.Advance(100);

        // One frame each second once they have taken five of the last ten seconds.
        Assert.InRange(page.Log.Count, 10, 60);
    }

    [Theory]
    [InlineData(
        "srcdoc=\"<script>seen = [innerWidth, document.documentElement.clientWidth, matchMedia('(max-width:400px)').matches].join()</script>\""
    )]
    [InlineData(
        "src=\"data:text/html,<script>seen = [innerWidth, document.documentElement.clientWidth, matchMedia('(max-width:400px)').matches].join()</script>\""
    )]
    [InlineData("src=frame.html")]
    public void The_first_script_of_a_frame_knows_its_size(string source)
    {
        _network.Html(
            FrameSites.Own,
            "<script>seen = [innerWidth, document.documentElement.clientWidth, matchMedia('(max-width:400px)').matches].join()</script>"
        );
        using NetworkPage page = Open($"<iframe width=320 height=100 {source}></iframe>");
        Assert.Equal("320,320,true", page.Frame().Eval("seen"));
    }

    [Fact]
    public void Requests_that_outlive_their_frames_have_64_KiB_together()
    {
        _network.Hold("https://other.test/log");
        using NetworkPage page = Open("<p id=p></p>");
        for (int round = 0; round < 5; round++)
        {
            string frame = FrameSites.Srcdoc(
                "<script>onpagehide = () => navigator.sendBeacon('https://other.test/log', 'x'.repeat(60000))</script>"
            );
            page.Run($"p.innerHTML = `{frame}{frame}`");
            page.Rest();
            page.Run("p.innerHTML = ''");
            page.Rest();
        }
        Assert.Single(_network.Asked, address => address == "https://other.test/log");
    }

    [Fact]
    public void Requests_that_outlive_the_page_have_a_number()
    {
        _network.Hold("https://other.test/log");
        using NetworkPage page = Open("");
        Assert.Equal("64", page.Eval("[...Array(100)].filter(() => navigator.sendBeacon('https://other.test/log')).length"));
    }
}
