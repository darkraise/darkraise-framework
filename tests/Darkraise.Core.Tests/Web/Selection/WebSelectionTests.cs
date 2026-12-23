using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout.Inline;
using Darkraise.Tests.Web.Bindings;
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

    // What a real double click selects in Chrome.
    [Theory]
    [InlineData("I don't know", 3, "don't")]
    [InlineData("in_progress now", 1, "in_progress")]
    [InlineData("about 3.14 or so", 7, "3.14")]
    [InlineData("1,234,567 x", 4, "1,234,567")]
    [InlineData("\u0939\u093F\u0928\u094D\u0926\u0940 \u092E\u0947\u0902", 0, "\u0939\u093F\u0928\u094D\u0926\u0940")]
    [InlineData("rock 'n' roll", 6, "n")]
    [InlineData("a foo-bar", 3, "foo")]
    [InlineData("www.example.com", 5, "example")]
    [InlineData("10\u202F000 km", 1, "10\u202F000")]
    [InlineData("100\u202F% x", 1, "100\u202F")]
    public void A_double_click_selects_the_word_Chrome_does(string text, int index, string word)
    {
        (WebPage page, _) = Open($"<p>{text}</p>");
        using (page)
        {
            Click(page, At(page, text, index), clicks: 2);
            Assert.Equal(word, page.SelectedText);
        }
    }

    [Fact]
    public void Every_place_of_any_text_has_something_to_select()
    {
        string[] texts = ["\uD83C", "\u0301a", "a'\uDC00", "\u0600 b", "a\u200D\u0301 ", "'a'", "1.", "\uDC00\uD83C"];
        foreach (string text in texts)
        {
            for (int at = 0; at < text.Length; at++)
            {
                (int start, int end, _) = WordScan.Around(text, at);
                Assert.InRange(at, start, end - 1);
                Assert.InRange(end, start + 1, text.Length);
            }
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

    // As in Chrome: a page has one selection, and the caret of a field with text takes it.
    [Theory]
    [InlineData("<input id=f>", "")]
    [InlineData("<input id=f type=number>", "")]
    [InlineData("<input id=f readonly>", "")]
    [InlineData("<textarea id=f></textarea>", "")]
    [InlineData("<input id=f type=checkbox>", "Alpha")]
    [InlineData("<button id=f>B</button>", "Alpha")]
    [InlineData("<select id=f><option>1</select>", "Alpha")]
    public void A_field_with_text_that_takes_the_focus_takes_the_selection(string field, string left)
    {
        (WebPage page, _) = Open(TwoParagraphs + field);
        using (page)
        {
            Drag(page, At(page, "Alpha beta", 0), At(page, "Alpha beta", 5));
            Assert.Equal("Alpha", page.SelectedText);

            Assert.True(page.FocusElement("#f"));

            Assert.Equal(left, page.SelectedText);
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

    private const string Words =
        "<style>body { margin: 0; font: 16px/20px sans-serif } p { margin: 0 }</style>"
        + "<p>alpha beta gamma delta</p><p>one two three four five six seven</p><p>omega psi chi</p>";

    // What Chrome selects after a double click on "four" and a Shift click at the first and then at the last place, or
    // a drag over them with the second press held.
    [Theory]
    [InlineData("one two", 5, 5, "two three four")]
    [InlineData("one two", 25, 25, "four five six")]
    [InlineData("one two", 15, 15, "four")]
    [InlineData("one two", 18, 18, "four ")]
    [InlineData("one two", 5, 25, "four five six")]
    [InlineData("one two", 25, 5, "two three four")]
    [InlineData("one two", 5, 9, "three four")]
    [InlineData("alpha", 7, 7, "beta gamma delta\none two three four")]
    [InlineData("omega", 7, 7, "four five six seven\nomega psi")]
    public void A_selection_that_began_with_a_word_keeps_it_and_goes_on_by_words(
        string line,
        int first,
        int last,
        string selected
    )
    {
        (WebPage page, _) = Open(Words);
        using (page)
        {
            (float X, float Y) four = At(page, "four", 1);
            Clicks(page, four, 2);
            Click(page, At(page, line, first), modifiers: WebModifiers.Shift);
            Click(page, At(page, line, last), modifiers: WebModifiers.Shift);
            Assert.Equal(selected, page.SelectedText);

            Down(page, four, clicks: 2);
            Move(page, At(page, line, first), WebPointerButton.Primary);
            Move(page, At(page, line, last), WebPointerButton.Primary);
            Assert.Equal(selected, page.SelectedText);
        }
    }

    [Fact]
    public void A_selection_that_began_with_a_block_keeps_it_and_goes_on_by_blocks()
    {
        (WebPage page, _) = Open(Words);
        using (page)
        {
            Clicks(page, At(page, "four", 1), 3);
            Click(page, At(page, "alpha", 7), modifiers: WebModifiers.Shift);
            Assert.Equal("alpha beta gamma delta\none two three four five six seven", page.SelectedText);
            Click(page, At(page, "omega", 7), modifiers: WebModifiers.Shift);
            Assert.Equal("one two three four five six seven\nomega psi chi", page.SelectedText);
            Click(page, At(page, "one two", 5), modifiers: WebModifiers.Shift);
            Assert.Equal("one two three four five six seven", page.SelectedText);
        }
    }

    [Fact]
    public void A_selection_that_began_with_a_click_or_a_drag_goes_on_by_characters()
    {
        (WebPage page, _) = Open(Words);
        using (page)
        {
            (float X, float Y) two = At(page, "one two", 5);
            Click(page, At(page, "one two", 15));
            // The second press with Shift is no double click on a word of its own.
            Click(page, two, clicks: 1, WebModifiers.Shift);
            Click(page, two, clicks: 2, WebModifiers.Shift);
            Assert.Equal("wo three f", page.SelectedText);

            Drag(page, At(page, "one two", 14), At(page, "one two", 23));
            Assert.Equal("four five", page.SelectedText);
            Click(page, two, modifiers: WebModifiers.Shift);
            Assert.Equal("wo three ", page.SelectedText);
        }
    }

    [Fact]
    public void A_selection_whose_beginning_a_script_removed_goes_on_from_there()
    {
        using Scripted.Page scripted = Scripted.Open(TwoParagraphs + "<p>Omega psi</p>");
        WebPage page = scripted.View;
        Clicks(page, At(page, "Alpha beta", 7), 2);
        scripted.Eval("document.getElementById('a').remove()");
        page.Update();
        Click(page, At(page, "Gamma", 2), modifiers: WebModifiers.Shift);
        Assert.Equal("Gamma", page.SelectedText);
        Click(page, At(page, "Omega", 2), modifiers: WebModifiers.Shift);
        Assert.Equal("Gamma delta\nOmega", page.SelectedText);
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

            // As in Chrome, a drag that starts in it changes nothing.
            Drag(page, At(page, "skip", 1), At(page, " this", 3));
            Assert.Equal("Keep this", page.SelectedText);

            Click(page, At(page, "Keep", 1));
            Drag(page, At(page, "skip", 1), At(page, " this", 3));
            Assert.Equal("", page.SelectedText);
        }
    }

    // Measured in Chrome: such a press neither selects nor ends a selection, on the text or beside it in its box.
    [Theory]
    [InlineData(1, WebModifiers.None)]
    [InlineData(2, WebModifiers.None)]
    [InlineData(3, WebModifiers.None)]
    [InlineData(1, WebModifiers.Shift)]
    public void A_press_on_text_with_user_select_none_leaves_the_selection_alone(int clicks, WebModifiers modifiers)
    {
        (WebPage page, _) = Open(
            TwoParagraphs + "<div id=no style='user-select: none; width: 300px; height: 40px'>minus one</div>"
        );
        using (page)
        {
            LayoutRect box = Box(page, "#no");
            foreach ((float, float) at in new[] { At(page, "minus one", 1), (box.Right - 5, box.Bottom - 5) })
            {
                Click(page, At(page, "Alpha beta", 1));
                Click(page, at, clicks, modifiers);
                Assert.Equal("", page.SelectedText);

                Click(page, At(page, "Alpha beta", 7), clicks: 2);
                Click(page, at, clicks, modifiers);
                Assert.Equal("beta", page.SelectedText);
            }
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

    // Chrome's places for a press, by its distance from the text's start: before or after a whole character, and by even
    // parts in a ligature, which tt is here. A character is 16 px wide. The highlight begins there too, and the text is drawn
    // whole on both sides of that edge.
    [Theory]
    [InlineData("ae\u0301b", 18, "e\u0301b", 16)]
    [InlineData("ae\u0301b", 26, "b", 32)]
    [InlineData("a\U0001F1EB\U0001F1F7b", 18, "\U0001F1EB\U0001F1F7b", 16)]
    [InlineData("a\U0001F1EB\U0001F1F7b", 26, "b", 32)]
    [InlineData("attb", 18, "ttb", 16)]
    [InlineData("attb", 26, "tb", 24)]
    [InlineData("attb", 30, "b", 32)]
    public void A_drag_starts_beside_a_whole_character(string text, float from, string selected, float edge)
    {
        var options = new WebPageOptions { TextMeasurer = new InlineLayoutTests.ShapingMeasurer() };
        (WebPage page, _) = Open($"<style>::selection {{ color: rgb(0, 0, 255) }}</style><p>{text}</p>", options);
        using (page)
        {
            (float quarter, float y) = At(page, text, 0);
            float start = quarter - 4;
            Drag(page, (start + from, y), (quarter + 100, y));
            Assert.Equal(selected, page.SelectedText);

            DisplayList frame = Assert.IsType<DisplayList>(page.Update());
            Layout.Painting.Paint.AssertBalanced(frame);
            int run = IndexOfRun(frame, text);
            Assert.Equal((start + edge, 48 - edge), Across(Assert.IsType<FillItem>(frame.Items[run - 2]).Bounds));
            Assert.Equal(start + edge, Assert.IsType<PushClipItem>(frame.Items[run - 1]).Bounds.Right);
            Assert.Equal(start + edge, Assert.IsType<PushClipItem>(frame.Items[run + 2]).Bounds.X);
            var over = Assert.IsType<TextRunItem>(frame.Items[run + 3]);
            Assert.Equal((text, start, new DisplayColor(0, 0, 1, 1)), (over.Text, over.X, over.Color));
        }

        static (float X, float Width) Across(DisplayRect rect) => (rect.X, rect.Width);
    }

    [Fact]
    public void A_drag_to_the_end_takes_an_accent_the_capitals_leave_out()
    {
        (WebPage page, _) = Open("<p lang=el style='text-transform: uppercase'>\u03BA\u03B1\u0301</p>");
        using (page)
        {
            (float x, float y) = At(page, "\u039A\u0391", 0);
            Drag(page, (x, y), (x + 100, y));
            string dragged = page.SelectedText;
            Key(page, "a", WebModifiers.Control);
            Assert.Equal(page.SelectedText, dragged);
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

    // As in Chrome.
    [Fact]
    public void A_double_or_Shift_click_on_a_link_selects_nothing()
    {
        (WebPage page, _) = Open(TwoParagraphs + "<a href='https://example.com/'>Read more</a>");
        using (page)
        {
            Clicks(page, At(page, "Read more", 1), 2);
            Assert.Equal("", page.SelectedText);
            Clicks(page, At(page, "Read more", 1), 3);
            Assert.Equal("", page.SelectedText);

            Clicks(page, At(page, "Alpha beta", 7), 2);
            Click(page, At(page, "Read more", 1), modifiers: WebModifiers.Shift);
            Assert.Equal("beta", page.SelectedText);
        }
    }

    // As in Chrome: only a link and a label, whose click would go elsewhere, are kept from one.
    [Fact]
    public void A_drag_that_selects_text_of_a_summary_toggles_its_details()
    {
        (WebPage page, _) = Open("<details id=d><summary>Summary words here</summary>body</details>");
        using (page)
        {
            Drag(page, At(page, "Summary words", 8), At(page, "Summary words", 13));
            Assert.Equal("words", page.SelectedText);
            Assert.True(Element(page, "#d").HasAttribute("open"));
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
