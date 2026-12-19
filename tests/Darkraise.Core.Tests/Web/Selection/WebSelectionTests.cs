using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Selection;

// UX-5: drag, double and triple click and Ctrl+A select text over DOM positions; SelectedText is plain text with line
// breaks between blocks; user-select: none is skipped; the selection is painted under the text.
[Trait("Category", "Webview")]
public sealed class WebSelectionTests
{
    private const string TwoParagraphs =
        "<style>body { margin: 0; font: 16px/20px sans-serif } p { margin: 0 }</style>"
        + "<p id=a>Alpha beta</p><p id=b>Gamma  delta</p>";

    [Fact]
    public void A_drag_selects_across_blocks_with_a_line_break_between_them()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Drag(page, At(page, "Alpha beta", 6), At(page, "Gamma", 3));
            Assert.Equal("beta\nGam", page.SelectedText);

            // Backwards gives the same text.
            Drag(page, At(page, "Gamma", 3), At(page, "Alpha beta", 6));
            Assert.Equal("beta\nGam", page.SelectedText);
        }
    }

    [Fact]
    public void Collapsed_white_space_is_copied_as_one_space()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Drag(page, At(page, "Gamma", 2), At(page, "delta", 2));
            Assert.Equal("mma de", page.SelectedText);
        }
    }

    [Fact]
    public void A_double_click_selects_a_word_and_a_triple_click_the_block()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Click(page, At(page, "Alpha beta", 7), clicks: 2);
            Assert.Equal("beta", page.SelectedText);
            Click(page, At(page, "Alpha beta", 7), clicks: 3);
            Assert.Equal("Alpha beta", page.SelectedText);
        }
    }

    [Fact]
    public void Ctrl_a_selects_the_page_and_a_click_elsewhere_clears_it()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Assert.True(Key(page, "a", WebModifiers.Control));
            Assert.Equal("Alpha beta\nGamma delta", page.SelectedText);
            Click(page, At(page, "delta", 1));
            Assert.Equal("", page.SelectedText);
        }
    }

    [Fact]
    public void Shift_click_extends_the_selection()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Click(page, At(page, "Alpha beta", 2));
            Click(page, At(page, "delta", 0), modifiers: WebModifiers.Shift);
            Assert.Equal("pha beta\nGamma ", page.SelectedText);
        }
    }

    [Fact]
    public void Text_with_user_select_none_is_skipped()
    {
        (WebPage page, _) = Open(
            "<style>body { margin: 0; font: 16px/20px sans-serif } p { margin: 0 }</style>"
                + "<p>Keep <span style='user-select: none'>skip</span> this</p>"
        );
        using (page)
        {
            Key(page, "a", WebModifiers.Control);
            Assert.Equal("Keep this", page.SelectedText);

            // A drag that starts in it selects nothing.
            Drag(page, At(page, "skip", 1), At(page, " this", 3));
            Assert.Equal("", page.SelectedText);
        }
    }

    [Fact]
    public void The_selection_is_painted_under_the_text_in_the_page_selection_colour()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Drag(page, At(page, "Alpha beta", 6), (At(page, "Alpha beta", 9).X + 12, At(page, "Alpha beta", 9).Y));
            Assert.Equal("beta", page.SelectedText);
            DisplayList frame = Assert.IsType<DisplayList>(page.Update());

            int run = IndexOfRun(frame, "Alpha beta");
            var fill = Assert.IsType<FillItem>(frame.Items[run - 1]);
            var text = (TextRunItem)frame.Items[run];
            Assert.Equal(new DisplayRect(text.X + 6 * 16, fill.Bounds.Y, 4 * 16, fill.Bounds.Height), fill.Bounds);
            Assert.Equal(Options().SelectionColor, fill.Color);
            Assert.True(fill.Bounds.Height >= 16);
        }
    }

    [Fact]
    public void The_selection_colour_can_change_after_the_page_is_made()
    {
        (WebPage page, _) = Open(TwoParagraphs);
        using (page)
        {
            Key(page, "a", WebModifiers.Control);
            page.Update();
            var green = new DisplayColor(0, 1, 0, 0.5f);

            page.SelectionColor = green;

            Assert.Contains(Assert.IsType<DisplayList>(page.Update()).Items.OfType<FillItem>(), fill => fill.Color == green);
            page.SelectionColor = green;
            Assert.Null(page.Update());
        }
    }

    [Fact]
    public void Selection_pseudo_element_colours_the_highlight_and_the_selected_text()
    {
        (WebPage page, _) = Open(
            TwoParagraphs + "<style>::selection { background-color: rgb(255, 0, 0); color: rgb(0, 0, 255) }</style>"
        );
        using (page)
        {
            Key(page, "a", WebModifiers.Control);
            DisplayList frame = Assert.IsType<DisplayList>(page.Update());

            Assert.Contains(frame.Items.OfType<FillItem>(), fill => fill.Color == new DisplayColor(1, 0, 0, 1));
            TextRunItem selected = frame
                .Items.OfType<TextRunItem>()
                .First(run => run.Text.Contains("beta", StringComparison.Ordinal));
            Assert.Equal(new DisplayColor(0, 0, 1, 1), selected.Color);
        }
    }

    [Fact]
    public void A_selection_survives_a_restyle_and_a_new_layout()
    {
        (WebPage page, _) = Open(TwoParagraphs + "<style>#b:hover { font-size: 20px }</style>");
        using (page)
        {
            Drag(page, At(page, "Alpha beta", 0), At(page, "Gamma", 2));
            Move(page, Centre(page, "#b"));
            page.Update();
            Assert.Equal("20px", Computed(page, "#b", "font-size"));
            Assert.Equal("Alpha beta\nGa", page.SelectedText);
        }
    }

    [Fact]
    public void Text_that_is_not_shown_is_neither_selected_nor_copied()
    {
        (WebPage page, _) = Open(
            "<p style='display: none'>First</p><p>One</p><details><summary>Sum</summary>Inside</details>"
                + "<div><select><option>Choice</select><textarea>stale</textarea></div>"
                + "<p style='visibility: hidden'>Ghost</p><p>Two</p><p style='display: none'>Last</p>"
        );
        using (page)
        {
            Key(page, "a", WebModifiers.Control);
            Assert.Equal("One\nSum\nTwo", page.SelectedText);
        }
    }

    [Fact]
    public void A_selection_whose_end_is_hidden_later_stops_there()
    {
        (WebPage page, _) = Open(TwoParagraphs + "<p id=c>Never</p>");
        using (page)
        {
            Drag(page, At(page, "Alpha beta", 0), At(page, "Gamma", 2));
            Element(page, "#b").SetAttribute("style", "display: none");
            page.Update();
            Assert.Equal("Alpha beta", page.SelectedText);
        }
    }

    [Fact]
    public void A_drag_from_the_left_half_of_an_emoji_takes_it_whole()
    {
        (WebPage page, _) = Open("<p>a\U0001F600b</p>");
        using (page)
        {
            (float x, float y) = At(page, "a\U0001F600b", 3);
            Drag(page, At(page, "a\U0001F600b", 2), (x + 12, y));
            Assert.Equal("\U0001F600b", page.SelectedText);
        }
    }

    [Fact]
    public void A_click_that_moves_a_few_pixels_follows_the_link_and_a_drag_does_not()
    {
        (WebPage page, _) = Open("<a href='https://example.com/'>Read more</a>");
        using (page)
        {
            var followed = new List<string>();
            page.NavigationRequested += (_, e) => followed.Add(e.Href);
            (float x, float y) = At(page, "Read more", 1);

            Drag(page, (x + 2, y), (x + 5, y));
            Assert.Equal("", page.SelectedText);
            Assert.Equal(["https://example.com/"], followed);

            Drag(page, (x, y), (x + 32, y));
            Assert.Equal("ea", page.SelectedText);
            Assert.Single(followed);
        }
    }

    private static int IndexOfRun(DisplayList frame, string text)
    {
        for (int i = 0; i < frame.Items.Count; i++)
            if (frame.Items[i] is TextRunItem run && run.Text.Contains(text, StringComparison.Ordinal))
                return i;
        throw new InvalidOperationException($"No run holds \"{text}\".");
    }
}
