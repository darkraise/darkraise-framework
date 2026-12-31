using Darkraise.Layout.Painting;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Selection;

// What a host asks of the page by selector: where an element is, and keyboard focus moved to it.
[Trait("Category", "Webview")]
public sealed class WebElementQueryTests
{
    private const string Page =
        "<style>body { margin: 0 } #a { margin: 10px 20px; width: 50px; height: 30px } .gone { display: none }</style>"
        + "<div id=a></div><div style='height: 3000px'></div><button id=b>Last</button><p class=gone id=g>Hidden</p>";

    [Fact]
    public void BoxOf_gives_the_first_match_border_box_from_the_viewport_and_null_without_one()
    {
        (WebPage page, _) = Open(Page);
        using (page)
        {
            Assert.Equal(new DisplayRect(20, 10, 50, 30), page.BoxOf("#a"));
            Assert.Null(page.BoxOf("#missing"));
            Assert.Null(page.BoxOf(".gone"));

            page.ScrollBy(0, 5);
            page.Update();
            Assert.Equal(new DisplayRect(20, 5, 50, 30), page.BoxOf("div"));
        }
    }

    [Fact]
    public void BoxOf_refuses_a_selector_that_does_not_parse()
    {
        (WebPage page, _) = Open(Page);
        using (page)
            Assert.Throws<FormatException>(() => page.BoxOf("#a["));
    }

    [Fact]
    public void FocusElement_focuses_as_the_keyboard_does_and_scrolls_the_element_into_view()
    {
        (WebPage page, _) = Open(Page);
        using (page)
        {
            Assert.True(page.FocusElement("#b"));
            page.Update();

            Assert.Equal("b", page.FocusedElement?.Id);
            Assert.Equal("auto", Computed(page, "#b", "outline-style"));
            Assert.True(page.BoxOf("#b") is { } box && box.Bottom <= 600 && box.Y >= 0);
        }
    }

    [Fact]
    public void FocusElement_puts_the_caret_at_the_end_of_a_text_field_that_has_the_focus_already()
    {
        (WebPage page, _) = Open("<textarea id=t>some text</textarea>");
        using (page)
        {
            Click(page, "#t");
            FormFieldState field = page.FocusedField!;
            page.SetFieldSelection(field, 2, 4);

            Assert.True(page.FocusElement("#t"));

            Assert.Equal((9, 9), (field.SelectionStart, field.SelectionEnd));
        }
    }

    [Fact]
    public void ScrollTo_moves_the_page_or_a_scroll_container_to_an_offset_clamped_to_its_area()
    {
        (WebPage page, _) = Open(
            Page + "<div id=s style='height: 100px; overflow: auto'><div style='height: 400px'></div></div>"
        );
        using (page)
        {
            Assert.True(page.ScrollTo(null, 0, 50));
            page.Update();
            Assert.Equal(new DisplayRect(20, -40, 50, 30), page.BoxOf("#a"));

            float before = page.BoxOf("#s > div")!.Value.Y;
            Assert.True(page.ScrollTo("#s", 0, 1000));
            page.Update();
            Assert.Equal(before - 300, page.BoxOf("#s > div")!.Value.Y);
        }
    }

    // As in Chrome, a page stops on whole device pixels: what is asked for goes to the nearest one.
    [Theory]
    [InlineData(1, 100.3f, 100)]
    [InlineData(1.1, 48, (float)(53 / 1.1))]
    [InlineData(1.5, 100.3f, 100)]
    public void ScrollTo_ends_on_a_device_pixel(double deviceScale, float asked, float offset)
    {
        (WebPage page, _) = Open(Page);
        using (page)
        {
            page.SetViewport(800, 600, deviceScale);
            page.Update();
            page.ScrollTo(null, 0, asked);
            Assert.Equal(offset, page.Update()!.ScrollY);
        }
    }

    [Fact]
    public void Title_is_the_first_title_text_with_white_space_collapsed()
    {
        (WebPage titled, _) = Open("<title>  Render\n  review\t3 </title><title>Second</title><p>x</p>");
        using (titled)
            Assert.Equal("Render review 3", titled.Title);
        (WebPage untitled, _) = Open(Page);
        using (untitled)
            Assert.Equal("", untitled.Title);
    }

    [Fact]
    public void ScrollTo_is_false_for_no_match_or_an_element_that_does_not_scroll()
    {
        (WebPage page, _) = Open(Page);
        using (page)
        {
            Assert.False(page.ScrollTo("#missing", 0, 10));
            Assert.False(page.ScrollTo("#a", 0, 10));
            Assert.False(page.ScrollTo(null, float.NaN, 0));
        }
    }

    [Fact]
    public void FocusElement_leaves_the_focus_when_nothing_focusable_matches()
    {
        (WebPage page, _) = Open(Page);
        using (page)
        {
            page.FocusElement("#b");
            Assert.False(page.FocusElement("#a"));
            Assert.False(page.FocusElement("#g"));
            Assert.False(page.FocusElement("#missing"));
            Assert.Equal("b", page.FocusedElement?.Id);
        }
    }
}
