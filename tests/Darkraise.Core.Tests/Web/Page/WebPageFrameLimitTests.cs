using System.Text;
using Darkraise.Css;
using Darkraise.Scripting;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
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

    // A frame may start with a long task as long as the page around it loads, and not in a page that somebody works with.
    [Theory]
    [InlineData("<iframe src=frame.html></iframe>", "3000")]
    [InlineData("", "1000")]
    public void A_frame_of_a_page_that_is_there_has_the_time_of_any_task(string body, string ended)
    {
        _network.Html(FrameSites.Own, "<script>for (;;) for (let i = 0; i < 4096; i++);</script>");
        _network.Html(FrameSites.Top, "<!doctype html><script></script>" + body);
        using NetworkPage page = _network.Page();
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(5);
        page.Load(new WebNavigation { Address = FrameSites.Top });
        page.Rest();
        if (body.Length == 0)
        {
            Assert.True(page.View.IsComplete);
            page.Eval("document.body.innerHTML = '<iframe src=frame.html></iframe>'");
            page.Rest();
        }
        Assert.Contains(
            page.Issues,
            issue => issue.Message.Contains($"The script ran longer than {ended} ms", StringComparison.Ordinal)
        );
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
            "<script>onmessage = () => { held = []; for (let i = 0; i < 60; i++) held.push('x'.repeat(15000) + i); console.log('held') }</script>"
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
    public void Frames_that_fill_up_one_after_the_other_hold_no_more_than_a_page()
    {
        const int Most = 12 * 1024 * 1024;
        _network.Html(
            FrameSites.Own,
            "<p>Full</p><script>onmessage = () => { held = []; for (;;) held.push('x'.repeat(15000) + held.length) }</script>"
        );
        using NetworkPage page = Open(
            string.Concat(Enumerable.Repeat("<iframe src=frame.html></iframe>", 6)),
            new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = Most } }
        );
        long Held() => page.View.FramePages.Sum(frame => frame.Dom is { } dom ? dom.Engine.Realm.Heap.LiveBytes() : 0);

        for (int i = 0; i < 6; i++)
        {
            page.Run($"frames[{i}].postMessage(1, '*')");
            page.Rest();
            Assert.InRange(Held(), 0, Most);
        }

        Assert.All(page.View.FramePages, frame => Assert.Null(frame.Dom));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("It stopped: The scripts hold more than 6 MiB."));
        page.Run("document.querySelector('iframe').src = 'frame.html?1'.slice(0, 10)");
        page.Rest();
        Assert.Equal("Full", page.Frame().Eval("document.querySelector('p').innerText"));
    }

    // It fills up while it is read, and the page around it takes too long to lay out next.
    [Fact]
    public void A_frame_that_fills_up_goes_also_from_a_page_whose_layout_has_stopped()
    {
        _network.Html(FrameSites.Own, "<script>held = []; for (;;) held.push('x'.repeat(15000) + held.length)</script>");
        using NetworkPage page = Open(
            "<div id=d></div>",
            new WebLimits
            {
                LayoutTimeout = TimeSpan.FromMilliseconds(200),
                Scripts = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 },
            }
        );

        page.Run("d.innerHTML = '<iframe src=frame.html></iframe>' + '<p>text</p>'.repeat(3000)");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(5);
        page.View.Update();
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.True(page.View.HasStopped);
        page.Rest();

        Assert.All(page.View.FramePages, frame => Assert.Null(frame.Dom));
        Assert.Contains(page.Issues, issue => issue.Message.Contains("It stopped: The scripts hold more than 4 MiB."));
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

    [Fact]
    public void A_text_file_counts_whole_and_is_cut_where_markup_is()
    {
        PageFile file = PageFile.Of(
            "https://site.test/frame.txt",
            ResourceLoadResult.Loaded(Encoding.ASCII.GetBytes(new string('x', 5000)), "text/plain")
        );
        var all = new FrameDocuments();
        var options = new HtmlParserOptions { MaxInputLength = 12_000 };
        var parts = new List<(int Shown, long Counted, HtmlParseLimits Limits)>();

        while (all.OptionsFor(options) is { } left)
        {
            HtmlDocument document = WebDocumentReader.Parse(file, DocumentKind.Text, left);
            parts.Add((document.QuerySelector("pre")!.InnerText.Length, all.Take(document).Characters, document.LimitsHit));
        }

        Assert.Equal(
            [
                (5000, 5000L, HtmlParseLimits.None),
                (5000, 5000L, HtmlParseLimits.None),
                (2000, 2000L, HtmlParseLimits.InputLength),
            ],
            parts
        );
    }

    [Theory]
    [InlineData(100)]
    [InlineData(140)]
    [InlineData(240)]
    public void The_page_around_a_file_is_whole_however_little_is_left(int left)
    {
        PageFile file = PageFile.Of(
            "https://site.test/frame.txt",
            ResourceLoadResult.Loaded(Encoding.ASCII.GetBytes(new string('x', 5000)), "text/plain")
        );
        var options = new HtmlParserOptions { MaxInputLength = left, MaxNodes = 2 };

        Assert.Equal(left, WebDocumentReader.Parse(file, DocumentKind.Text, options).QuerySelector("pre")!.InnerText.Length);
        Assert.Equal(
            "https://site.test/frame.txt",
            WebDocumentReader.Parse(file, DocumentKind.Image, options).QuerySelector("img")!.GetAttributeValue("src")
        );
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

    [Theory]
    [InlineData("p.innerHTML = ''")]
    [InlineData("p.firstChild.contentWindow.postMessage(1, '*')")]
    public void Requests_that_outlive_their_page_end_soon_after_it_or_its_scripts(string script)
    {
        _network.Hold("https://other.test/log");
        using NetworkPage page = Open(
            "<p id=p></p>",
            new WebLimits
            {
                LastRequestTimeout = TimeSpan.FromMilliseconds(20),
                Scripts = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 },
            }
        );
        string frame = FrameSites.Srcdoc(
            "<script>navigator.sendBeacon('https://other.test/log');"
                + "onmessage = () => { held = []; for (;;) held.push('x'.repeat(15000) + held.length) }</script>"
        );
        page.Run($"p.innerHTML = `{frame}`");
        page.Rest();
        CancellationToken ended = _network.Tokens[^1];
        Assert.Equal("https://other.test/log", _network.Asked.Last());
        Assert.False(ended.IsCancellationRequested);

        page.Run(script);
        page.Rest();

        Assert.True(ended.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Requests_that_outlive_the_page_end_soon_after_its_scripts_while_it_is_shown()
    {
        _network.Hold("https://other.test/log");
        using NetworkPage page = Open(
            "<p id=p>Shown</p>",
            new WebLimits
            {
                LastRequestTimeout = TimeSpan.FromMilliseconds(20),
                Scripts = new ScriptLimits { MaxLiveBytes = 8 * 1024 * 1024 },
            }
        );
        page.Run(
            "navigator.sendBeacon('https://other.test/log');"
                + " onmessage = () => { held = []; for (;;) held.push('x'.repeat(15000) + held.length) }"
        );
        page.Rest();
        CancellationToken ended = _network.Tokens[^1];
        Assert.Equal("https://other.test/log", _network.Asked.Last());
        Assert.False(ended.IsCancellationRequested);

        page.Run("postMessage(1, '*')");
        page.Rest();

        Assert.NotNull(page.View.Dom!.Engine.StoppedBy);
        Assert.True(ended.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void Requests_that_outlive_the_page_have_a_number()
    {
        _network.Hold("https://other.test/log");
        using NetworkPage page = Open("");
        Assert.Equal("64", page.Eval("[...Array(100)].filter(() => navigator.sendBeacon('https://other.test/log')).length"));
    }
}
