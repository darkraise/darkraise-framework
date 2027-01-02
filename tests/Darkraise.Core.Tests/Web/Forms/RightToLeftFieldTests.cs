using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Forms;

/// <summary>Fields of a page from right to left: their text, their parts and what a press on them finds.</summary>
[Trait("Category", "Webview")]
public sealed class RightToLeftFieldTests
{
    private const string Base =
        "<body dir=rtl style='margin:0'><style>input, select, textarea { margin: 0; border: 0; padding: 0; font: inherit; width: 200px }</style>";

    private static string Runs(WebPage page, string selector) =>
        string.Join(
            " | ",
            page.Frame!.Items.OfType<TextRunItem>()
                .Where(run => run.Element == Element(page, selector))
                .Select(run =>
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{run.Text} {(run.X - Box(page, selector).X) / Letter(page):0.##}{(run.Context is { IsRightToLeft: true } ? " rtl" : "")}"
                    )
                )
        );

    // The width of a letter, which is the same for all.
    private static float Letter(WebPage page) => page.Frame!.Items.OfType<TextRunItem>().First().Advances[0];

    [Fact]
    public void A_value_stands_at_the_right_with_its_parts_in_their_order()
    {
        (WebPage page, _) = Open(Base + "<input id=t value='\u05D0\u05D1 ab \u05D2'>");
        using (page)
        {
            float room = Box(page, "#t").Width / Letter(page);

            // Seen from the left: gimel _ ab _ bet alef.
            Assert.Equal(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $" \u05D2 {room - 7:0.##} rtl | ab {room - 5:0.##} | \u05D0\u05D1  {room - 3:0.##} rtl"
                ),
                Runs(page, "#t")
            );
        }
    }

    [Fact]
    public void A_text_from_left_to_right_stays_one_run()
    {
        (WebPage page, _) = Open("<body><input id=t value='ab cd'>");
        using (page)
            Assert.Null(Assert.Single(page.Frame!.Items.OfType<TextRunItem>()).Context);
    }

    [Fact]
    public void A_value_too_long_for_its_field_sticks_out_at_the_left()
    {
        (WebPage page, _) = Open(Base + "<input id=t value='\u05D0\u05D0\u05D0\u05D0\u05D0\u05D0' style='width: 30px'>");
        using (page)
        {
            TextRunItem run = Assert.Single(page.Frame!.Items.OfType<TextRunItem>());
            Assert.True(run.Width > 30);
            Assert.Equal(Box(page, "#t").Right, run.X + run.Width, 0.05f);
        }
    }

    // As a page may write to make an item for each letter.
    [Fact]
    public void A_value_that_changes_its_direction_all_the_time_is_one_run()
    {
        string value = string.Concat(Enumerable.Repeat("a\u05D0", 50_000));
        (WebPage page, _) = Open(Base + $"<input id=t value='{value}'><textarea id=a>{value}</textarea>");
        using (page)
        {
            Assert.Equal(1, page.Frame!.Items.OfType<TextRunItem>().Count(run => run.Element == Element(page, "#t")));
            Assert.InRange(page.Frame!.Items.Count, 1, 64 * 60);
        }
    }

    [Theory]
    [InlineData("<input id=f value='\u05D0\u05D1 ab \u05D2'>")]
    [InlineData("<textarea id=f>xyz\n\u05D0\u05D1 ab \u05D2</textarea>")]
    public void A_press_on_a_letter_puts_the_caret_at_its_nearer_edge(string field)
    {
        (WebPage page, _) = Open(Base + field);
        using (page)
        {
            TextRunItem[] runs = [.. page.Frame!.Items.OfType<TextRunItem>().TakeLast(3)];
            float letter = Letter(page);
            int first = page.FieldOf(Element(page, "#f"))!.Value.IndexOf('\u05D0');
            // The right halves of gimel, a, b and alef.
            Assert.Equal(first + 6, Caret(runs[0].X + 0.8f * letter));
            Assert.Equal(first + 4, Caret(runs[1].X + 0.8f * letter));
            Assert.Equal(first + 5, Caret(runs[1].X + 1.8f * letter));
            Assert.Equal(first, Caret(runs[2].X + 2.8f * letter));

            int Caret(float x)
            {
                Click(page, (x, runs[0].Baseline - 1));
                return ((FormFieldState)page.FieldOf(Element(page, "#f"))!).SelectionStart;
            }
        }
    }

    [Fact]
    public void A_select_has_its_arrow_at_the_left_and_its_text_at_the_right()
    {
        (WebPage page, _) = Open(Base + "<select id=s style='padding: 0 10px'><option>ab</select>");
        using (page)
        {
            LayoutRect box = Box(page, "#s");
            FormFieldItem item = page.Frame!.Items.OfType<FormFieldItem>().Single();
            TextRunItem text = page.Frame.Items.OfType<TextRunItem>().Single();

            Assert.True(item.IsRightToLeft);
            Assert.Equal((box.X, box.Right - 10), (item.Bounds.X, item.Bounds.Right));
            Assert.Equal(box.Right - 10 - 4, text.X + text.Width, 0.05f);
        }
    }

    [Fact]
    public void The_options_of_a_list_stand_at_the_right()
    {
        (WebPage page, _) = Open(Base + "<select id=s size=2><option>ab<option>abc</select>");
        using (page)
            Assert.All(
                page.Frame!.Items.OfType<TextRunItem>(),
                run => Assert.Equal(Box(page, "#s").Right - 2, run.X + run.Width, 0.05f)
            );
    }

    [Fact]
    public void The_button_of_a_file_input_stands_at_the_right_of_its_words()
    {
        (WebPage page, _) = Open(Base + "<input id=f type=file style='width: 500px'>");
        using (page)
        {
            TextRunItem[] runs = [.. page.Frame!.Items.OfType<TextRunItem>()];
            TextRunItem button = runs.Single(run => run.Text.Contains("Choose", StringComparison.Ordinal));
            TextRunItem words = runs.Single(run => run != button);

            Assert.True(button.X > words.X + words.Width);
            Assert.InRange(Box(page, "#f").Right - button.X - button.Width, 1, 20);
            Assert.InRange(button.X - words.X - words.Width, 1, 30);
        }
    }

    [Fact]
    public void A_range_starts_at_its_right_end()
    {
        (WebPage page, _) = Open(Base + "<input type=range id=r min=0 max=100 step=10 value=20>");
        using (page)
        {
            FormFieldItem item = page.Frame!.Items.OfType<FormFieldItem>().Single();
            DisplayRect track = item.Bounds;
            float y = track.Y + track.Height / 2;

            DisplayRect thumb = FormFieldItem.RangeThumb(track, item.Value, item.IsRightToLeft);
            Assert.Equal(track.Right - 16 - 0.2f * (track.Width - 16), thumb.X, 0.01f);
            Click(page, (thumb.X + 3, y));
            Assert.Equal("20", page.FieldOf(Element(page, "#r"))!.Value);
            Click(page, (track.X + 0.31f * track.Width, y));
            Assert.Equal("70", page.FieldOf(Element(page, "#r"))!.Value);
        }
    }
}
