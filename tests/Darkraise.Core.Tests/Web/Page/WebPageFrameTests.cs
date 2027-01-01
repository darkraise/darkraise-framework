using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebPageFrameTests
{
    private readonly FakeNetwork _network = new();

    [Fact]
    public void A_frame_shows_a_page_of_its_own()
    {
        using NetworkPage page = _network.OpenFrame("<p>Inside</p>");

        WebPage frame = page.Frame();
        Assert.Equal("Inside", frame.Text());
        Assert.Equal((300f, 200f), (frame.Frame!.Width, frame.Frame.Height));
        Assert.Equal(["https://site.test/page.html", "https://other.test/frame.html"], _network.Asked);
        NetworkRequest asked = _network.Requests[1];
        Assert.Equal(NetworkDestination.Frame, asked.Destination);
        Assert.Equal("https://site.test", asked.Initiator!.Origin.ToString());
        Assert.Equal("https://site.test/page.html", asked.Referrer);
    }

    [Theory]
    [InlineData("Mozilla/5.0 (X; compatible; Own/2)", "5.0 (X; compatible; Own/2)")]
    [InlineData("Own/2", "Own/2")]
    public void Its_scripts_and_those_around_it_read_the_name_that_the_requests_say(string agent, string version)
    {
        using NetworkPage page = new FakeNetwork { UserAgent = agent }.OpenFrame("<p>Inside</p>");

        foreach (WebPage shown in new[] { page.View, page.Frame() })
        {
            Assert.Equal(agent, shown.Eval("navigator.userAgent"));
            Assert.Equal(version, shown.Eval("navigator.appVersion"));
        }
    }

    [Fact]
    public void Its_items_are_clipped_and_moved_into_its_box()
    {
        using NetworkPage page = _network.OpenFrame("<p>Inside</p><div style='height:900px'></div>");

        IReadOnlyList<DisplayItem> items = page.Repaint().Items;

        int at = items.ToList().FindIndex(item => item is PushScrollItem { Element.Id: "f" });
        var box = (PushScrollItem)items[at];
        Assert.Equal(new DisplayRect(100, 50, 300, 200), box.Viewport);
        Assert.Equal(200, box.Viewport.Height);
        var moved = Assert.IsType<PushTransformItem>(items[at + 1]);
        Assert.Equal((100f, 50f), (moved.Transform.M31, moved.Transform.M32));
        Assert.Contains(items.Skip(at), item => item is TextRunItem { Text: "Inside" });
        Assert.DoesNotContain(items, item => item is FrameItem);
    }

    [Theory]
    [InlineData("", 300, 150)]
    [InlineData("width=400 height=250", 400, 250)]
    [InlineData("width='50%' height=100", 400, 100)]
    [InlineData("style='width:200px;aspect-ratio:2'", 200, 100)]
    [InlineData("style='display:none'", 0, 0)]
    public void Its_box_is_its_viewport(string attributes, int width, int height)
    {
        _network.Html(FrameSites.Own, "<script>console.log(innerWidth + 'x' + innerHeight)</script>");
        using NetworkPage page = _network.OpenTop($"<iframe src=frame.html {attributes}></iframe>");

        page.Rest();

        Assert.Equal($"{width}x{height}", page.Frame().Eval("innerWidth + 'x' + innerHeight"));
    }

    [Fact]
    public void Markup_of_an_attribute_has_the_address_and_origin_of_the_page()
    {
        using NetworkPage page = _network.OpenTop(
            FrameSites.Srcdoc("<a href='x.html'>A</a><script>console.log(location.href, origin, document.links[0].href)</script>")
        );

        Assert.Equal(["about:srcdoc https://site.test https://site.test/x.html"], page.Log);
    }

    [Theory]
    [InlineData("data:text/html,<b>Hi</b><script></script>", "Hi")]
    [InlineData("data:text/plain,a%20b", "a b")]
    public void A_data_address_shows_its_markup(string address, string expected)
    {
        using NetworkPage page = _network.OpenTop($"<iframe src='{address}'></iframe>");

        Assert.Equal(expected, page.Frame().Text().Trim());
    }

    [Fact]
    public void An_object_address_of_the_page_shows_its_file()
    {
        using NetworkPage page = _network.OpenTop(
            "<iframe id=f></iframe><script>f.src = URL.createObjectURL(new Blob(['<i>Made</i>'], { type: 'text/html' }))</script>"
        );

        Assert.Equal("Made", page.Frame().Text());
    }

    [Theory]
    [InlineData("")]
    [InlineData("src=''")]
    [InlineData("src='about:blank'")]
    public void An_empty_frame_fires_its_load_event(string attributes)
    {
        using NetworkPage page = _network.OpenTop($"<iframe {attributes} onload=\"console.log('frame')\"></iframe>");

        Assert.Equal(["frame"], page.Log);
        Assert.Null(page.Frame().Address);
    }

    [Fact]
    public void The_page_is_loaded_when_its_frames_are()
    {
        _network.Hold(FrameSites.Other);
        using NetworkPage page = _network.OpenTop(
            $"<iframe id=f src='{FrameSites.Other}' onload=\"console.log('frame')\"></iframe><script>onload = () => console.log('page')</script>"
        );
        Assert.Empty(page.Log);

        _network.Html(FrameSites.Other, "x").LetGo(FrameSites.Other);
        page.Rest();

        Assert.Equal(["frame", "page"], page.Log);
    }

    [Fact]
    public void A_page_that_is_not_there_is_said_in_the_box_and_in_the_report()
    {
        _network.Fail("https://gone.test/", NetworkFailure.HostNotFound, "The server gone.test was not found.");
        using NetworkPage page = _network.OpenTop(
            "<iframe src='https://gone.test/' onload=\"console.log('frame')\"></iframe><script>onload = () => console.log('page')</script>"
        );

        Assert.Contains(
            page.Repaint().Items,
            item => item is TextRunItem { Text: var text } && text.StartsWith("This", StringComparison.Ordinal)
        );
        Assert.Contains(
            page.Issues,
            issue => issue.Message.Contains("The server gone.test was not found.", StringComparison.Ordinal)
        );
        Assert.Equal(["frame", "page"], page.Log);
    }

    [Fact]
    public void Scripts_change_what_a_frame_shows()
    {
        _network.Html("https://site.test/b.html", "<p>Second</p>");
        using NetworkPage page = _network.OpenFrame("<p>First</p>");

        page.Run("f.src = 'b.html'");
        page.Rest();
        Assert.Equal("Second", page.Frame().Text());

        page.Run("f.srcdoc = 'Third'");
        page.Rest();
        Assert.Equal("Third", page.Frame().Text());

        page.Run("f.removeAttribute('srcdoc')");
        page.Rest();
        Assert.Equal("Second", page.Frame().Text());

        page.Run("f.src = 'about:blank'");
        page.Rest();
        Assert.Null(page.Frame().Address);
    }

    [Fact]
    public void A_frame_that_leaves_the_document_ends_and_one_that_comes_again_is_loaded_again()
    {
        using NetworkPage page = _network.OpenFrame("<script>onpagehide = () => console.log('hides')</script>");
        page.Run(
            "e = f; w = f.contentWindow; p = f.parentNode; f.remove(); console.log(w.closed, frames.length, e.contentWindow)"
        );
        page.Rest();

        Assert.Equal(["true 0 null", "hides"], page.Log);
        Assert.Empty(page.View.FramePages);

        page.Run("p.append(e)");
        page.Rest();

        Assert.Single(page.View.FramePages);
        Assert.Equal(3, _network.Requests.Count);
    }

    [Fact]
    public void Frames_end_with_their_page()
    {
        _network.Html("https://site.test/next.html", "Next");
        using NetworkPage page = _network.OpenFrame("<script>onpagehide = () => console.log('hides')</script>");
        WebPage frame = page.Frame();

        page.Load(new WebNavigation { Address = "https://site.test/next.html" });

        Assert.Equal(["hides"], page.Log);
        Assert.True(frame.IsGone);
        Assert.Empty(page.View.FramePages);
    }

    [Fact]
    public void A_lazy_frame_waits_until_it_is_near_the_view()
    {
        _network.Html(FrameSites.Own, "Late");
        using NetworkPage page = _network.OpenTop(
            "<div style='height:5000px'></div><iframe loading=lazy src=frame.html></iframe><script>onload = () => console.log('page')</script>"
        );
        Assert.Equal(["page"], page.Log);
        Assert.DoesNotContain(FrameSites.Own, _network.Asked);

        page.View.ScrollTo(null, 0, 4000);
        page.Rest();

        Assert.Equal("Late", page.Frame().Text());
    }

    [Fact]
    public void Frames_are_three_deep()
    {
        _network.Html(FrameSites.Own, "<iframe src=frame.html></iframe>");
        using NetworkPage page = _network.OpenTop("<iframe src=frame.html></iframe>");
        page.Rest();

        WebPage deepest = page.Frame().FramePages[0].FramePages[0];
        Assert.Empty(deepest.FramePages);
        Assert.Contains(page.Issues, issue => issue.Message.Contains("frames are shown 3 deep", StringComparison.Ordinal));
    }

    [Fact]
    public void A_page_has_thirty_frames()
    {
        using NetworkPage page = _network.OpenTop(string.Concat(Enumerable.Repeat("<iframe></iframe>", 35)));

        Assert.Equal(30, page.View.FramePages.Count);
        Assert.Contains(page.Issues, issue => issue.Message.Contains("a page shows 30 frames", StringComparison.Ordinal));
    }

    [Fact]
    public void Without_a_network_a_frame_is_unsupported()
    {
        (WebPage page, _) = WebInteraction.Open("<iframe srcdoc='x'></iframe>");
        using (page)
        {
            Assert.Empty(page.FramePages);
            Assert.Contains(page.Report.Items, item => item.Message.Contains("iframe", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_frame_has_one_entry_and_the_window_none_of_it()
    {
        _network.Html("https://other.test/b.html", "B");
        using NetworkPage page = _network.OpenFrame("<a href=b.html>Go</a><script>history.pushState(1, '', '#p')</script>");

        page.ClickIn();

        Assert.Equal("B", page.Frame().Text());
        Assert.Single(page.View.History);
        Assert.Empty(page.Asked);
        Assert.Equal("https://site.test/page.html", page.View.Address);
    }

    [Fact]
    public void Going_back_in_a_frame_stays_in_the_frame()
    {
        _network.Html("https://other.test/b.html", "<p>B</p><script>onpopstate = e => console.log(e.state)</script>");
        using NetworkPage page = _network.OpenFrame("<p>First</p><script>history.pushState(1, '', '#p')</script>");
        page.Frame().Dom!.Engine.Evaluate("location = 'b.html'");
        page.Rest();
        page.Frame().Dom!.Engine.Evaluate("history.pushState(2, '', '#q'); history.pushState(3, '', '#r')");

        page.Frame().Dom!.Engine.Evaluate("history.back()");
        page.Rest();
        Assert.Equal(["2"], page.Log);

        page.Frame().Dom!.Engine.Evaluate("history.go(-2)");
        page.Rest();
        Assert.Equal("First", page.Frame().Text());
        Assert.Equal((1, 0), (page.View.History.Count, page.Asked.Count));
    }

    [Fact]
    public void A_frame_that_works_without_end_does_not_hold_the_page()
    {
        using NetworkPage page = _network.OpenFrame(
            "<p>Busy</p><script>setTimeout(() => setInterval(() => { for (;;) {} }), 50)</script>"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);

        for (int i = 0; i < 40; i++)
            page.Advance(20);

        Assert.Equal("3", page.Eval("1 + 2"));
        Assert.Contains(
            page.Issues,
            issue =>
                issue.Message.StartsWith("In the frame", StringComparison.Ordinal)
                || issue.Message.Contains("their part of the time", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void Stop_ends_the_loads_of_frames()
    {
        _network.Hold(FrameSites.Other);
        using NetworkPage page = _network.OpenTop($"<iframe src='{FrameSites.Other}'></iframe>");
        Assert.False(page.View.IsComplete);

        page.View.StopLoading();
        page.Rest();

        Assert.True(page.View.IsComplete);
        Assert.True(_network.Tokens[1].IsCancellationRequested);
    }

    [Fact]
    public void Images_of_a_frame_are_decoded_and_painted_from_its_own_store()
    {
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="
        );
        _network.Give("https://other.test/a.png", "image/png", png);
        using NetworkPage page = _network.OpenFrame("<img src=a.png>");

        ImageItem image = page.Repaint().Items.OfType<ImageItem>().Single();

        Assert.False(page.View.IsDecoding);
        Assert.Equal((1, 1), (page.View.Images!.FrameOf(image)!.Width, page.View.Images.FrameOf(image)!.Height));
    }

    [Fact]
    public void A_printed_page_has_what_its_frames_show()
    {
        using NetworkPage page = _network.OpenFrame("<p>Inside</p>");

        DisplayList? printed = page.View.PaintPages(page.View.Layout!);

        Assert.Contains(printed!.Items, item => item is TextRunItem { Text: "Inside" });
    }

    [Fact]
    public void A_box_without_a_size_has_a_page_that_is_laid_out_once_it_has_one()
    {
        using NetworkPage page = _network.OpenFrame("<p>Inside</p>");

        page.Run("f.style.display = 'none'");
        page.Rest();
        Assert.Equal("0 0", page.Frame().Eval("innerWidth + ' ' + innerHeight"));
        Assert.DoesNotContain(page.Repaint().Items, item => item is TextRunItem);

        page.Run("f.style.display = ''");
        page.Rest();
        Assert.Contains(page.Repaint().Items, item => item is TextRunItem { Text: "Inside" });
    }
}
