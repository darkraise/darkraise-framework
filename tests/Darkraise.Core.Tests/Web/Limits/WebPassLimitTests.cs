using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Limits;

// D10 for the page's own passes: each ends near LayoutTimeout and leaves something to look at.
[Trait("Category", "Webview")]
public sealed class WebPassLimitTests
{
    private static readonly WebLimits OneSecond = new() { LayoutTimeout = TimeSpan.FromSeconds(1) };

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static ManualWebHost Slow() => new() { AdvancePerCheck = TimeSpan.FromMilliseconds(20) };

    private static DisplayList Open(string html, ManualWebHost host, out WebPage page)
    {
        page = WebPage.Create(Scripted.Options([], limits: OneSecond), host);
        page.LoadHtml(html, AppContext.BaseDirectory);
        host.RunUntilIdle();
        TimeSpan start = host.Now;
        DisplayList? frame = page.Update();
        Assert.InRange(host.Now - start, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.1));
        Assert.NotNull(frame);
        return frame;
    }

    [Theory]
    [InlineData("<p>text</p>", 20_000, "")]
    [InlineData("<p>text</p>", 2_000, "div:has(~ div > span.z), p:has(~ p > span.z) { color: red }")]
    public void A_first_pass_that_ends_shows_a_part_of_the_page(string part, int count, string rules)
    {
        DisplayList frame = Open(
            $"<style>{rules} b::before {{ content: 'made' }}</style><b>first</b>{Repeat(part, count)}"
                + "<script>setInterval(() => document.title += 'x', 10)</script>",
            Slow(),
            out WebPage page
        );
        using (page)
        {
            Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Text == "first");
            Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Text == "made");
            Assert.Contains(
                page.Report.Items,
                item =>
                    item.Message.EndsWith("only a part of the page is shown, and it stopped updating.", StringComparison.Ordinal)
            );
            Assert.Null(page.NextWake);
            Assert.Null(page.Update());
        }
    }

    [Fact]
    public void Looking_far_from_the_window_for_what_is_clicked_ends_in_time()
    {
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(Scripted.Options([], limits: OneSecond), host);
        page.LoadHtml(Repeat("<p>text</p>", 20_000) + "<a id=far href='https://site.test/'>far</a>", AppContext.BaseDirectory);
        host.RunUntilIdle();
        Assert.NotNull(page.Update());
        DisplayRect box = page.BoxOf("#far")!.Value;
        TimeSpan start = host.Now;
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(50);

        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Down, box.X + 1, box.Y + 1, WebPointerButton.Primary));
        page.DispatchPointer(new WebPointerEvent(WebPointerAction.Up, box.X + 1, box.Y + 1, WebPointerButton.Primary));

        Assert.InRange(host.Now - start, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2.1));
        Assert.Contains(page.Report.Items, item => item.Message.Contains("the page stopped updating", StringComparison.Ordinal));
    }

    // A control loads its page before it is placed, when it has no size.
    [Theory]
    [InlineData(20, true)]
    [InlineData(600, false)]
    public void A_page_that_stopped_before_its_view_had_a_size_goes_on_once_it_has_one(int slowness, bool showsPart)
    {
        var host = new ManualWebHost();
        WebPageOptions options = Scripted.Options([], limits: OneSecond);
        using WebPage page = WebPage.Create(options, host);
        page.SetViewport(1, 1);
        page.LoadHtml($"<style>b {{ color: red }}</style><b>first</b>{Repeat("<p>text</p>", 20_000)}", AppContext.BaseDirectory);
        host.RunUntilIdle();
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(slowness);
        Assert.Equal(showsPart ? 1f : null, page.Update()?.Width);
        Assert.True(page.HasStopped);

        host.AdvancePerCheck = TimeSpan.Zero;
        page.SetViewport(800, 600);

        Assert.Equal(800f, page.Update()?.Width);
        Assert.False(page.HasStopped);
        Assert.DoesNotContain(page.Report.Items, item => item.Message.Contains("stopped updating", StringComparison.Ordinal));

        host.AdvancePerCheck = TimeSpan.FromMilliseconds(600);
        page.SetViewport(700, 600);
        page.Update();
        Assert.True(page.HasStopped);
        host.AdvancePerCheck = TimeSpan.Zero;
        foreach (int width in (int[])[1, 900])
        {
            page.SetViewport(width, 600);
            Assert.Null(page.Update());
        }
        Assert.True(page.HasStopped);
    }

    [Fact]
    public void A_first_frame_that_ends_shows_what_was_drawn()
    {
        string layers = string.Join(",", Enumerable.Repeat("0 0 1px red", 500));
        DisplayList frame = Open(
            $"<style>i {{ box-shadow: {layers} }}</style>{Repeat("<i>a</i>", 500)}",
            Slow(),
            out WebPage page
        );
        using (page)
        {
            Assert.Equal(DisplayListCut.Time, frame.Cut);
            Assert.NotEmpty(frame.Items.OfType<BoxShadowItem>());
            Assert.Null(page.Update());
        }
    }

    // Nothing of a paint may read the clock on its way: the frame is shown, and it is the last one.
    [Fact]
    public void A_frame_that_took_too_long_is_the_last_one()
    {
        using Scripted.Page page = Scripted.Open("<p style='height:5000px'>text</p>", limits: OneSecond);
        page.Host.AdvancePerCheck = TimeSpan.FromSeconds(1.5);
        Assert.True(page.View.ScrollBy(0, 10));
        Assert.NotNull(page.View.Update());
        page.View.ScrollBy(0, 10);
        Assert.Null(page.View.Update());
        Assert.Contains(
            page.View.Report.Items,
            item => item.Message.EndsWith("limit: the page stopped updating.", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("document.body.innerHTML = '<p>text</p>'.repeat(5000)")]
    [InlineData("document.body.style.boxShadow = Array(100000).fill('0 0 1px red').join()")]
    public void A_later_pass_that_ends_leaves_what_is_shown(string change)
    {
        using Scripted.Page page = Scripted.Open("<p id=t>kept</p>", limits: OneSecond);
        page.Eval($"({change}, setInterval(() => 0, 10), 1)");
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(40);
        Assert.NotNull(page.View.NextWake);
        Assert.Null(page.View.Update());
        Assert.Null(page.View.NextWake);
        Assert.Equal("t", page.View.HitTest(12, 24)?.Id);
        Assert.Contains(
            page.View.Report.Items,
            item => item.Message.EndsWith("limit: the page stopped updating.", StringComparison.Ordinal)
        );
    }

    // Measuring the next text takes a time of the host's clock.
    private sealed class LateMeasurer(ManualWebHost host) : ITextMeasurer
    {
        private readonly FontFileTextMeasurer _inner = WebUnitLayout.Measurer();

        public TimeSpan Next { get; set; }

        public FontHandle ResolveFont(FontQuery query) => _inner.ResolveFont(query);

        public FontLineMetrics GetMetrics(FontHandle font) => _inner.GetMetrics(font);

        public void MeasureRun(FontHandle font, ReadOnlySpan<char> text, Span<float> caretOffsets, out FontLineMetrics metrics)
        {
            host.Advance(Next);
            Next = TimeSpan.Zero;
            _inner.MeasureRun(font, text, caretOffsets, out metrics);
        }
    }

    // A relayout uses the boxes of the layout before it: when it is ended, what is shown is laid out from new ones.
    [Theory]
    [InlineData(2_000, "document.body.className = 'w'", 25, 1_500, 0, true)]
    [InlineData(20_000, "document.body.style.width = '700px'", 20, 0, 20, false)]
    public void A_relayout_that_ends_leaves_a_page_that_holds_together(
        int count,
        string change,
        int height,
        int late,
        int slowness,
        bool isWhole
    )
    {
        var host = new ManualWebHost();
        var measurer = new LateMeasurer(host);
        string blocks = string.Concat(Enumerable.Range(0, count).Select(i => $"<div><p id=p{i}>text {i}</p></div>"));
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><style>p {{ margin: 0; height: 20px }} .w p {{ padding-top: 5px }}</style><script></script><body>{blocks}",
            limits: OneSecond,
            host: host,
            measurer: measurer
        );
        page.View.Update();
        Assert.Equal("p10", page.View.HitTest(12, 8 + 10 * 20 + 1)?.Id);
        page.Eval(change);
        measurer.Next = TimeSpan.FromMilliseconds(late);
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(slowness);
        DisplayList? frame = page.View.Update();
        host.AdvancePerCheck = TimeSpan.Zero;
        Assert.True(page.View.HasStopped);
        Assert.NotNull(frame);
        Assert.Equal(["text 0", "text 1"], frame.Items.OfType<TextRunItem>().Take(2).Select(run => run.Text));
        Assert.Equal("p10", page.View.HitTest(12, 8 + 10 * height + 1)?.Id);
        Assert.Equal(isWhole, frame.ScrollHeight == 16 + count * height);
        string message = Assert
            .Single(page.View.Report.Items, item => item.Message.EndsWith("stopped updating.", StringComparison.Ordinal))
            .Message;
        Assert.Equal(!isWhole, message.Contains("only a part", StringComparison.Ordinal));
    }

    [Fact]
    public void Sheets_that_take_too_long_to_read_leave_the_page_unstyled()
    {
        DisplayList frame = Open($"<style>{Repeat("a{top:0}", 60_000)}</style><p>text</p>", Slow(), out WebPage page);
        using (page)
            Assert.Contains(frame.Items.OfType<TextRunItem>(), run => run.Text == "text");
    }
}
