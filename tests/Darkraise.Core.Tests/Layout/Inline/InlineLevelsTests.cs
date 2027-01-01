using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Inline;

// The embedding level of each character of a paragraph (UAX #9, CSS Writing Modes 4 §2.4), and what hostile text may cost.
[Trait("Category", "Webview")]
public sealed class InlineLevelsTests
{
    private sealed class Meter : ISelectorMeter
    {
        public long Steps { get; private set; }

        public void Step(int count) => Steps += count;

        public void Allocate(long bytes) { }
    }

    private static (LayoutBox Box, DocumentLayout Layout) Lay(string html, int part = 1, Meter? meter = null)
    {
        HtmlDocument document = HtmlDocument.Parse("<body>" + html);
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 })
        {
            Meter = meter,
        };
        DocumentLayout layout = DocumentLayout.Run(
            document,
            styles,
            WebUnitLayout.Measurer(),
            SimpleLineBreaker.Instance,
            400,
            300,
            budget: new LayoutBudget(meter, part)
        );
        var pending = new Stack<LayoutBox>([layout.Root!]);
        while (pending.TryPop(out LayoutBox? box))
        {
            if (box.Inline is not null)
                return (box, layout);
            foreach (LayoutBox child in box.Children)
                pending.Push(child);
        }
        throw new InvalidOperationException("no lines");
    }

    private static string? LevelsOf(string html) =>
        Lay(html).Box.Inline!.Levels is { } levels ? string.Concat(levels.Select(level => level.ToString())) : null;

    [Theory]
    [InlineData("ltr", "normal", "rtl", "00000011000")]
    [InlineData("ltr", "embed", "rtl", "00022111000")]
    [InlineData("ltr", "isolate", "rtl", "00022111000")]
    [InlineData("ltr", "bidi-override", "rtl", "00011111000")]
    [InlineData("ltr", "isolate-override", "rtl", "00033333000")]
    [InlineData("ltr", "plaintext", "ltr", "00022111000")]
    [InlineData("ltr", "embed", "ltr", "00022233000")]
    [InlineData("rtl", "normal", "ltr", "22222111122")]
    [InlineData("rtl", "isolate", "ltr", "22222233222")]
    public void An_inline_box_embeds_as_its_unicode_bidi_says(string block, string value, string box, string levels) =>
        Assert.Equal(
            levels,
            LevelsOf($"<div dir={block}>ab <span style='unicode-bidi: {value}; direction: {box}'>12 אב</span> cd</div>")
        );

    [Theory]
    [InlineData("<p>a <span style='unicode-bidi: isolate'>b</span> – ‘c’ 漢")]
    [InlineData("<p style='unicode-bidi: bidi-override'>ab 12")]
    public void Text_from_left_to_right_has_no_levels(string html) => Assert.Null(LevelsOf(html));

    [Fact]
    public void A_box_goes_on_behind_a_forced_break() =>
        Assert.Equal("11022122", LevelsOf("<p><span dir=rtl>אב<br>12 ab</span>"));

    [Fact]
    public void A_block_can_override_and_take_each_paragraph_by_itself()
    {
        Assert.Equal("3333", LevelsOf("<p dir=rtl style='unicode-bidi: bidi-override'>12ab"));
        Assert.Equal(
            "0000" + "11221" + "00",
            LevelsOf("<p dir=rtl style='unicode-bidi: plaintext; white-space: pre-line'>a !\nא 12\n+!")
        );
    }

    [Fact]
    public void Marks_and_tabs_have_the_level_of_their_letter_and_of_the_paragraph()
    {
        Assert.Equal("1112" + "2", LevelsOf("<p dir=rtl><b>ש</b>\u05C1 ab"));
        Assert.Equal("1" + "00" + "1", LevelsOf("<pre>א \tב"));
    }

    // What shows in the line, by the x of each letter; the ellipsis where it is painted.
    [Theory]
    [InlineData("ltr", "abcdefgh", "abcd…")]
    [InlineData("rtl", "אבגדהוזח", "…דגבא")]
    [InlineData("ltr", "אבגדהוזח", "חזוה…")]
    [InlineData("rtl", "abcdefgh", "…efgh")]
    [InlineData("ltr", "abאבגדהוcd", "abוה…")]
    [InlineData("rtl", "אבabcdefגד", "…efבא")]
    [InlineData("ltr", "אבabcdefgh", "באab…")]
    [InlineData("rtl", "abאבגדהוזח", "…באab")]
    [InlineData("rtl", "ab<b>אבגדה</b>וזח", "…באab")]
    public void An_ellipsis_hides_what_is_seen_last(string direction, string text, string seen)
    {
        (LayoutBox box, _) = Lay(
            $"<div style='width: 230px'><div dir={direction} style='font-size: 40px; overflow: hidden; white-space: nowrap; text-overflow: ellipsis'>{text}"
        );
        LineBox line = Assert.Single(box.Lines!);
        float[] advances = box.PlacedAdvances!;
        var letters = new List<(float X, char Letter)> { (line.EllipsisX, '…') };
        for (int i = 0; i < line.Fragments.Count; i++)
        {
            LineFragment fragment = line.Fragments[i];
            RunPlaces places = RunPlaces.Of(fragment, fragment.Rect.X, advances);
            (int start, int end) = line.ShownOf(i);
            for (int c = start; c < end; c++)
            {
                float from = places.StartOf(advances, fragment.Start, c - fragment.Start);
                float to = places.StartOf(advances, fragment.Start, c + 1 - fragment.Start);
                letters.Add((Math.Min(from, to), box.Inline!.Text[c]));
            }
        }
        Assert.Equal(seen, string.Concat(letters.OrderBy(letter => letter.X).Select(letter => letter.Letter)));
        Assert.True(line.EllipsisAt >= 0);
    }

    [Fact]
    public void Every_letter_can_have_a_level_of_its_own()
    {
        const int Letters = 100_000;
        string text = string.Concat(Enumerable.Repeat("aא", Letters / 2));

        LineBox line = Assert.Single(Lay($"<p style='white-space: nowrap'>{text}").Box.Lines!);
        Assert.Equal(Letters, line.Fragments.Count);

        // Without the room for them, the line is not put in order.
        (LayoutBox cut, DocumentLayout layout) = Lay($"<p style='white-space: nowrap'>{text}", part: 32);
        Assert.Single(Assert.Single(cut.Lines!).Fragments);
        Assert.Single(layout.Issues, issue => issue.Kind == LayoutIssueKind.LineSize);
    }

    [Fact]
    public void Boxes_around_many_paragraphs_are_not_opened_in_each()
    {
        string Page(int paragraphs) =>
            string.Concat(Enumerable.Repeat("<span dir=rtl>", 200)) + string.Concat(Enumerable.Repeat("a<br>", paragraphs));
        long StepsOf(int paragraphs)
        {
            var meter = new Meter();
            Lay(Page(paragraphs), meter: meter);
            return meter.Steps;
        }

        (long few, long many) = (StepsOf(5_000), StepsOf(20_000));

        Assert.InRange(many, few, 6 * few);
        Assert.True(many < 100_000_000, $"{many} steps");
    }

    // The boxes begin in the middle of an embedding sixty levels deep, whose other half comes between their letters.
    [Fact]
    public void Nested_boxes_split_by_order_stay_within_the_room_for_lines()
    {
        const int Embeddings = 60;
        const int Boxes = 100;
        string part =
            string.Concat(Enumerable.Range(0, Embeddings).Select(i => i % 2 == 0 ? "\u202Ea" : "\u202Da"))
            + string.Concat(Enumerable.Repeat("<b>", Boxes))
            + string.Concat(Enumerable.Repeat("c\u202C", Embeddings))
            + string.Concat(Enumerable.Repeat("</b>", Boxes));

        LayoutBox whole = Lay($"<p style='white-space: nowrap'>{part}").Box;
        LayoutBox outer = whole.Children.Single(child => child.Kind == BoxKind.Inline);
        Assert.True(outer.Fragments!.Count > Embeddings / 2, $"{outer.Fragments.Count} fragments");
        Assert.Equal(outer.Fragments.Count, outer.FragmentSides!.Count);

        (LayoutBox cut, DocumentLayout layout) = Lay(
            "<p style='white-space: nowrap'>" + string.Concat(Enumerable.Repeat(part, 40)),
            part: 8
        );
        Assert.Single(layout.Issues, issue => issue.Kind == LayoutIssueKind.LineSize);
        Assert.All(cut.Children.Where(child => child.Kind == BoxKind.Inline), child => Assert.Single(child.Fragments!));
    }
}
