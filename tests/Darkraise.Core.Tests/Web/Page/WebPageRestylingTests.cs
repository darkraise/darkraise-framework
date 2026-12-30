using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public class WebPageRestylingTests
{
    private const string Html = """
        <!DOCTYPE html><style>body { margin: 0 } a { display: block; height: 20px } a:hover { color: rgb(1, 2, 3) }
        #b:hover { height: 40px }</style><a id=a>one</a><a id=b>two</a><div id=c style="scale: 1">three</div>
        """;

    private static DisplayColor ColorOf(WebPage page, string text) =>
        Assert.Single(page.Frame!.Items.OfType<TextRunItem>(), run => run.Text == text).Color;

    [Fact]
    public void A_hover_that_moves_nothing_is_painted_on_the_layout_there_is()
    {
        (WebPage page, _) = WebInteraction.Open(Html);
        using (page)
        {
            DocumentLayout before = page.Layout!;
            WebInteraction.Move(page, WebInteraction.Centre(page, "#a"));
            Assert.NotNull(page.Update());
            Assert.Same(before, page.Layout);
            Assert.Equal(new DisplayColor(1 / 255f, 2 / 255f, 3 / 255f, 1), ColorOf(page, "one"));
            Assert.Null(page.Update());

            WebInteraction.Move(page, WebInteraction.Centre(page, "#b"));
            Assert.NotNull(page.Update());
            Assert.NotSame(before, page.Layout);
            Assert.Equal(40, WebInteraction.Box(page, "#b").Height);
        }
    }

    [Fact]
    public void A_change_no_rule_reads_makes_no_frame()
    {
        (WebPage page, _) = WebInteraction.Open(Html);
        using (page)
        {
            WebInteraction.Element(page, "#a").SetAttribute("class", "unknown");
            WebInteraction.Element(page, "#a").SetAttribute("data-count", "2");
            Assert.Null(page.Update());
        }
    }

    [Fact]
    public void A_transform_that_moves_keeps_the_layout()
    {
        (WebPage page, _) = WebInteraction.Open(Html);
        using (page)
        {
            DocumentLayout before = page.Layout!;
            HtmlElement moved = WebInteraction.Element(page, "#c");
            moved.SetAttribute("style", "translate: 0 2000px");
            Assert.NotNull(page.Update());
            Assert.Same(before, page.Layout);
            Assert.Equal(2000, page.Frame!.Items.OfType<PushTransformItem>().Single().Transform.M32);
        }
    }
}
