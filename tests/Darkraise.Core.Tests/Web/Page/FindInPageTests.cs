using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

/// <summary>Finding a text in the page; which texts match is as Chrome's window.find has it.</summary>
[Trait("Category", "Webview")]
public sealed class FindInPageTests
{
    private const string Words = """
        <!doctype html><style>body { width: 300px }</style>
        <p>The quick br<b>own f</b>ox jumps</p><p>one</p><p>two three</p>
        <p>white    
         space and a&nbsp;gap</p><p style="text-transform:uppercase">shouted</p>
        <p style="display:none">hiddenword</p><p style="visibility:hidden">unseenword</p>
        <p>aaaa</p><p>line<br>break</p><p>café CAFÉ</p>
        <p>one two three four five six seven eight nine ten eleven twelve</p>
        <p>be<img src="data:," width=4 height=4>fore</p><div style="float:left">floated</div>
        """;

    [Theory]
    [InlineData("brown fox", false, 1)]
    [InlineData("BROWN", false, 1)]
    [InlineData("BROWN", true, 0)]
    [InlineData("one two", false, 1)]
    [InlineData("onetwo", false, 0)]
    [InlineData("white space", false, 1)]
    [InlineData("a gap", false, 1)]
    [InlineData("a\u00A0gap", false, 1)]
    [InlineData("SHOUTED", true, 1)]
    [InlineData("shouted", true, 0)]
    [InlineData("hiddenword", false, 0)]
    [InlineData("unseenword", false, 0)]
    [InlineData("aa", false, 2)]
    [InlineData("line break", false, 0)]
    [InlineData("linebreak", false, 0)]
    [InlineData("café", false, 2)]
    [InlineData("CAFÉ", true, 1)]
    [InlineData("nine ten eleven", false, 1)]
    [InlineData("before", false, 0)]
    [InlineData("floated", false, 1)]
    [InlineData("three", false, 2)]
    [InlineData("", false, 0)]
    public void The_matches_are_those_of_the_text_as_it_is_shown(string text, bool matchCase, int count)
    {
        using WebPage page = Load(Words);
        Assert.Equal(new WebFindResult(count, Math.Min(count, 1), true), page.Find(text, matchCase));
    }

    [Fact]
    public void Next_and_previous_go_round_and_scroll_to_the_match()
    {
        using WebPage page = Load(
            "<!doctype html><body style='margin:0'><p id=a>word</p><div style='height:3000px'></div><p id=b>word</p><div style='height:3000px'></div>"
                + "<div style='height:100px;overflow:auto' id=s><div style='height:900px'></div><p id=c>word</p></div>"
        );
        Assert.Equal(new WebFindResult(3, 1, true), page.Find("word"));
        Assert.Equal(0, page.Update()!.ScrollY);
        Assert.Equal(2, page.FindNext().Current);
        page.Update();
        Assert.InRange(page.BoxOf("#b")!.Value.Y, 0, 599);
        Assert.Equal(3, page.FindNext().Current);
        page.Update();
        DisplayRect scroller = page.BoxOf("#s")!.Value;
        Assert.InRange(page.BoxOf("#c")!.Value.Y, scroller.Y, scroller.Bottom - 1);
        Assert.InRange(scroller.Y, 0, 599);
        Assert.Equal(1, page.FindNext().Current);
        Assert.Equal(3, page.FindNext(backwards: true).Current);
    }

    [Fact]
    public void A_search_starts_at_the_view_and_stays_at_its_match_while_the_text_grows()
    {
        using WebPage page = Load(
            "<!doctype html><p>word</p><div style='height:3000px'></div><p>word wood</p><div style='height:3000px'></div>"
        );
        page.ScrollBy(0, 2000);
        page.Update();
        Assert.Equal(new WebFindResult(3, 2, true), page.Find("wo"));
        Assert.Equal(new WebFindResult(2, 2, true), page.Find("wor"));
    }

    [Fact]
    public void A_search_for_another_text_goes_on_from_the_view()
    {
        using WebPage page = Load(
            "<!doctype html><p>beta</p><div style='height:3000px'></div><p>alpha</p><p>beta</p><div style='height:3000px'></div>"
        );
        Assert.Equal(new WebFindResult(1, 1, true), page.Find("alpha"));
        Assert.Equal(new WebFindResult(2, 2, true), page.Find("beta"));
    }

    [Fact]
    public void Every_match_is_highlighted_and_the_current_one_in_another_colour()
    {
        using WebPage page = Load("<!doctype html><p id=p>a w<b>or</b>d and a word</p>");
        page.Find("word");
        DisplayList list = page.Update()!;
        List<DisplayColor> fills = [.. list.Items.OfType<FillItem>().Where(f => f.Element is not null).Select(f => f.Color)];
        // The first match is in three runs, the second in one.
        Assert.Equal(4, fills.Count);
        Assert.Equal(fills[0], fills[1]);
        Assert.Equal(fills[0], fills[2]);
        Assert.NotEqual(fills[0], fills[3]);
        page.FindNext();
        List<DisplayColor> after =
        [
            .. page.Update()!.Items.OfType<FillItem>().Where(f => f.Element is not null).Select(f => f.Color),
        ];
        Assert.Equal([fills[3], fills[3], fills[3], fills[0]], after);
        page.StopFinding();
        Assert.Empty(page.Update()!.Items.OfType<FillItem>().Where(f => f.Element is not null));
        Assert.Equal(new WebFindResult(0, 0, true), page.Found);
    }

    [Fact]
    public void The_matches_follow_what_a_script_changes()
    {
        using Scripted.Page page = Scripted.OpenHtml("<!doctype html><p id=a>word</p><p id=b>word</p><script>0</script>");
        page.View.Find("word");
        page.View.FindNext();
        page.Eval("document.getElementById('a').textContent = 'none'");
        page.View.Update();
        Assert.Equal(new WebFindResult(1, 1, true), page.View.Found);
        page.Eval("document.getElementById('a').textContent = 'word word word'");
        page.View.Update();
        Assert.Equal(new WebFindResult(4, 4, true), page.View.Found);
        page.Eval("document.body.textContent = ''");
        page.View.Update();
        Assert.Equal(new WebFindResult(0, 0, true), page.View.Found);
        Assert.Equal(new WebFindResult(0, 0, true), page.View.FindNext());
    }

    [Fact]
    public void Ten_thousand_matches_are_counted_at_most()
    {
        using WebPage page = Load(
            "<!doctype html><p style='white-space:nowrap'>" + new string('a', 6000) + "</p><p>" + new string('a', 6000)
        );
        Assert.Equal(new WebFindResult(10_000, 1, false), page.Find("a"));
        Assert.Equal(new WebFindResult(10_000, 10_000, false), page.FindNext(backwards: true));
        Assert.NotNull(page.Update());
    }

    [Fact]
    public void A_long_text_is_searched_across_the_parts_it_is_read_in()
    {
        string filler = new('b', 65_530);
        using WebPage page = Load($"<!doctype html><p style='white-space:nowrap'>{filler}needles and {filler}needles</p>");
        Assert.Equal(new WebFindResult(2, 1, true), page.Find("NEEDLES"));
    }

    private static WebPage Load(string html)
    {
        var host = new ManualWebHost();
        WebPage page = WebPage.Create(Scripted.Options([]), host);
        page.LoadHtml(html, AppContext.BaseDirectory);
        host.RunUntilIdle();
        page.Update();
        return page;
    }

    [Fact]
    public void A_text_is_found_in_frames_too_after_those_of_the_page_around_them()
    {
        var network = new FakeNetwork();
        network.Html("https://deep.test/", "<!doctype html><p>word");
        using NetworkPage page = network.OpenFrame(
            "<p>Word<p style='margin-top:900px'>word</p><iframe src='https://deep.test/'></iframe>",
            attributes: "align=right"
        );
        page.Run("document.body.insertAdjacentHTML('beforeend', '<div style=height:3000px></div><p>word one</p>')");
        page.Rest();
        WebPage frame = page.Frame();

        Assert.Equal(new WebFindResult(4, 1, true), page.View.Find("word"));
        page.Rest();
        Assert.True(page.View.Frame!.ScrollY > 2000);
        Assert.Equal([1, 0, 0], Chosen(page));

        Assert.Equal(new WebFindResult(4, 2, true), page.View.FindNext());
        page.Rest();
        Assert.True(page.View.Frame!.ScrollY < 100);
        Assert.Equal([0, 1, 0], Chosen(page));

        Assert.Equal(3, page.View.FindNext().Current);
        page.Rest();
        Assert.InRange(frame.Frame!.ScrollY, 700, 1000);

        Assert.Equal(4, page.View.FindNext().Current);
        page.Rest();
        Assert.Equal([0, 0, 1], Chosen(page));
        Assert.Equal(1, page.View.FindNext().Current);
        Assert.Equal(4, page.View.FindNext(backwards: true).Current);
        Assert.Equal(3, page.View.FindNext(backwards: true).Current);

        Assert.Equal(new WebFindResult(4, 3, true), page.View.Find("wor"));
        Assert.Equal(new WebFindResult(1, 1, true), page.View.Find("word one"));

        page.View.Find("word");
        page.Run("f.remove()");
        page.Rest();
        Assert.Equal(new WebFindResult(1, 1, true), page.View.Found);
        page.View.StopFinding();
        Assert.Equal(new WebFindResult(0, 0, true), page.View.Found);

        // How many matches each page paints as the one the user is at.
        static int[] Chosen(NetworkPage page) =>
            [
                .. new[] { page.View, page.Frame(), page.Frame().FramePages[0] }.Select(shown =>
                    shown.Frame!.Items.OfType<FillItem>().Count(fill => fill.Color == new DisplayColor(1, 0.588f, 0.196f, 1))
                ),
            ];
    }

    [Fact]
    public void A_frame_that_comes_while_the_user_looks_for_a_text_is_searched_too()
    {
        FakeNetwork network = new FakeNetwork().Hold(FrameSites.Other);
        using NetworkPage page = network.OpenFrame("<p>word");
        Assert.Equal(new WebFindResult(0, 0, true), page.View.Find("word"));

        network.LetGo(FrameSites.Other);
        page.Rest();

        Assert.Equal(new WebFindResult(1, 0, true), page.View.Found);
        Assert.Equal(new WebFindResult(1, 1, true), page.View.FindNext());
    }
}
