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
}
