using System.Globalization;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

// A text area's text has one scroll offset, which scripts, the wheel, the caret, painting and the host's editor share.
[Trait("Category", "Webview")]
public sealed class WebTextAreaScrollTests
{
    // Three lines of twenty pixels show, and two pixels of padding at either end.
    private const string Area =
        "<style>body { margin: 0 } textarea { display: block; box-sizing: content-box; border: 0; padding: 2px; width: 200px; height: 60px; font: 16px/20px sans-serif }</style><textarea id=t></textarea>";

    private const string Script =
        "const t = document.getElementById('t'); const lines = n => Array.from({ length: n }, (_, i) => 'l' + i).join('\\n');";

    private static string Lines(int count) => string.Join('\n', Enumerable.Range(0, count).Select(i => "l" + i));

    private static string Painted(WebPage page)
    {
        page.Update();
        return string.Join(' ', page.Frame!.Items.OfType<TextRunItem>().Select(run => run.Text));
    }

    [Fact]
    public void Scroll_top_scrolls_the_text()
    {
        using Scripted.Page page = Scripted.Open(Area, Script + "var log = []; t.onscroll = () => log.push(t.scrollTop);");
        page.Eval("(t.value = lines(20), t.scrollTop = t.scrollHeight)");
        Assert.Equal("340 404 64", page.Eval("[t.scrollTop, t.scrollHeight, t.clientHeight].join(' ')"));
        Assert.Equal("l16 l17 l18 l19", Painted(page.View));
        page.Advance(20);
        Assert.Equal("340", page.Eval("log.join()"));
        // Another line, and the area follows it.
        page.Eval("(t.value += '\\nlast', t.scrollTo(0, t.scrollHeight))");
        Assert.Equal("360", page.Eval("t.scrollTop"));
        Assert.EndsWith("last", Painted(page.View), StringComparison.Ordinal);
        // The offset outlives a layout.
        page.Eval("(t.scrollTop = 45, t.style.marginTop = '10px')");
        Assert.Equal("l2 l3 l4 l5", Painted(page.View));
        Assert.Equal("45", page.Eval("t.scrollTop"));
    }

    // Chrome 150: six lines of 22.5 pixels in three.
    [Theory]
    [InlineData(1.0, 67)]
    [InlineData(1.25, 68)]
    [InlineData(1.5, 68)]
    [InlineData(1.75, 67.42857)]
    public void The_text_ends_a_whole_number_of_device_pixels_down(double scale, double end)
    {
        using Scripted.Page page = Scripted.Open(
            "<textarea id=t rows=3 style='display: block; font: 15px/1.5 sans-serif; padding: 0; border: 0'></textarea>",
            Script + "t.value = lines(6);"
        );
        page.View.SetViewport(1280, 800, scale);
        page.Eval("t.scrollTop = 1000");
        Assert.Equal(end, double.Parse(page.Eval("t.scrollTop"), CultureInfo.InvariantCulture), 0.0001);
    }

    [Fact]
    public void A_text_made_shorter_and_longer_again_stays_at_its_top()
    {
        using Scripted.Page page = Scripted.Open(Area, Script);
        page.Eval("(t.value = lines(20), t.scrollTop = 200)");
        page.View.Update();
        Assert.Equal("0", page.Eval("(t.value = 'one', t.scrollTop)"));
        page.View.Update();
        Assert.Equal("0", page.Eval("(t.value = lines(20), t.scrollTop)"));
    }

    [Fact]
    public void The_wheel_scrolls_the_text_before_the_page()
    {
        (WebPage page, _) = Open(
            Area.Replace("></textarea>", $">{Lines(6)}</textarea>", StringComparison.Ordinal)
                + "<div style='height:3000px'></div>"
        );
        using (page)
        {
            Assert.True(Wheel(page, (20, 20), 48));
            Assert.Equal("l2 l3 l4 l5", Painted(page));
            Assert.True(Wheel(page, (20, 20), 48));
            Assert.Equal("l3 l4 l5", Painted(page).Replace("l2 ", "", StringComparison.Ordinal));
            Assert.Equal(0, page.Frame!.ScrollY);
            Wheel(page, (20, 20), 48);
            page.Update();
            Assert.Equal(48, page.Frame!.ScrollY);
        }
    }

    [Fact]
    public void The_text_follows_the_caret()
    {
        (WebPage page, _) = Open(Area);
        using (page)
        {
            Click(page, "#t");
            page.DispatchTextInput(Lines(9));
            Assert.Equal("l5 l6 l7 l8", Painted(page));
            Key(page, "Home");
            Assert.Equal("l0 l1 l2", Painted(page).Replace(" l3", "", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_host_s_editor_and_the_page_share_the_offset()
    {
        var editor = new RecordingEditor();
        (WebPage page, _) = Open(
            Area.Replace("></textarea>", $">{Lines(20)}</textarea>", StringComparison.Ordinal)
                + "<script>const t = document.getElementById('t');</script>",
            Options(editor)
        );
        using (page)
        {
            page.ScrollTo("#t", 0, 100);
            Click(page, "#t");
            page.Update();
            Assert.Equal(["open t"], editor.Calls);
            Assert.Equal(100, editor.Placement!.ScrollY);

            // What the editor tells does not come back to it.
            FormFieldState field = page.FocusedField!;
            Assert.Equal(200, page.SetFieldScroll(field, 200));
            Assert.Equal(340, page.SetFieldScroll(field, 10_000));
            page.Update();
            Assert.Equal(["open t"], editor.Calls);

            page.Dom!.Engine.Evaluate("t.scrollTop -= 40");
            page.Update();
            Assert.Equal(["open t", "open t"], editor.Calls);
            Assert.Equal(300, editor.Placement!.ScrollY);
        }
    }

    // The spaces after the last word that fits hang past the edge: five letters fit in 80 pixels.
    [Theory]
    [InlineData("aa bb ccccc", 2)]
    [InlineData("aa bb   ccccc", 2)]
    [InlineData("aaaaa ccccc", 2)]
    [InlineData("aa bbb cc", 3)]
    public void A_word_that_fits_to_the_edge_stays_on_its_line(string text, int lines)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>textarea { box-sizing: content-box; border: 0; padding: 0; width: 80px; height: 20px; overflow: hidden; font: 16px/20px sans-serif }</style><textarea id=t></textarea>",
            $"const t = document.getElementById('t'); t.value = '{text}';"
        );
        Assert.Equal($"{lines * 20}", page.Eval("t.scrollHeight"));
    }
}
