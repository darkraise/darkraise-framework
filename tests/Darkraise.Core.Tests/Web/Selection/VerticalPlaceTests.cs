using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Selection;

/// <summary>Where the characters of vertical lines are: in the box font, whose letters are 10 px long here on lines of 20.</summary>
[Trait("Category", "Webview")]
public sealed class VerticalPlaceTests
{
    private const string Style =
        "<style>body { margin: 0 } #x { font: 10px/20px WebBox; text-orientation: sideways; width: 200px; height: 100px }"
        + " p { margin: 0 }</style>";

    private static (HtmlDocument Document, DocumentLayout Layout, HtmlElement Box) Load(string mode, string content)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"{Style}<div id=x style='writing-mode: vertical-{mode}'>{content}</div>"
        );
        return (document, layout, document.GetElementById("x")!);
    }

    private static string Say(IEnumerable<LayoutRect> boxes) =>
        string.Join(
            ' ',
            boxes.Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.X:0}+{r.Width:0},{r.Y:0}+{r.Height:0}"))
        );

    // Chrome 150's caretRangeFromPoint: the end of a text, or a unit in it, before the lines its beginning and behind them its end.
    private const string Lines = "aaaaaaaa bbbbbbbb<br>cccc";
    private const string Blocks = "<p style='margin: 0 10px'>aaa</p><p style='margin: 0 20px'>bbb</p>";

    [Theory]
    [InlineData("rl", Lines, 195, 33, "a3")]
    [InlineData("rl", Lines, 205, 50, "a0")]
    [InlineData("rl", Lines, 150, 5, "c1")]
    [InlineData("rl", Lines, 150, 50, "c4")]
    [InlineData("rl", Lines, 25, 5, "c4")]
    [InlineData("rl", Lines, -5, 50, "c4")]
    [InlineData("lr", Lines, -5, 50, "a0")]
    [InlineData("lr", Lines, 5, 50, "a5")]
    [InlineData("lr", Lines, 5, 95, "a8")]
    [InlineData("lr", Lines, 25, 5, "a10")]
    [InlineData("lr", Lines, 25, 33, "a12")]
    [InlineData("lr", Lines, 45, 5, "c1")]
    [InlineData("lr", Lines, 195, 33, "c4")]
    [InlineData("rl", Blocks, 195, 33, "a0")]
    [InlineData("rl", Blocks, 150, 5, "b0")]
    [InlineData("rl", Blocks, 105, 33, "b3")]
    [InlineData("lr", Blocks, 5, 95, "a0")]
    [InlineData("lr", Blocks, 25, 5, "a1")]
    [InlineData("lr", Blocks, 45, 50, "b0")]
    [InlineData("lr", Blocks, 65, 5, "b1")]
    [InlineData("lr", Blocks, 105, 33, "b3")]
    public void A_point_is_where_Chrome_finds_it(string mode, string content, float x, float y, string expected)
    {
        (_, DocumentLayout layout, HtmlElement box) = Load(mode, content);

        TextAnchor at = TextPlaces.At(layout, box, x, y)!.Value.At;

        Assert.Equal(expected, $"{((HtmlTextNode)at.Node).Text[0]}{at.Offset}");
    }

    // The image is between 20 and 40 px down the line.
    [Theory]
    [InlineData("rl", 195, 25, false)]
    [InlineData("rl", 195, 35, true)]
    [InlineData("lr", 5, 25, false)]
    [InlineData("lr", 5, 35, true)]
    public void The_lower_half_of_an_image_is_behind_it(string mode, float x, float y, bool isBehind)
    {
        (HtmlDocument document, DocumentLayout layout, HtmlElement box) = Load(
            mode,
            "aa<img id=i style='width: 20px; height: 20px'>bb"
        );

        TextAnchor at = TextPlaces.At(layout, box, x, y)!.Value.At;

        Assert.Equal(isBehind, at.Previous == document.GetElementById("i"));
    }

    [Theory]
    [InlineData("rl", 2, 12, "185+10,20+60 165+10,0+30")]
    [InlineData("lr", 2, 12, "5+10,20+60 25+10,0+30")]
    [InlineData("rl", 3, 3, "185+10,30+0")]
    public void A_part_of_a_text_has_a_box_on_each_of_its_lines(string mode, int from, int to, string expected)
    {
        (_, DocumentLayout layout, HtmlElement box) = Load(mode, Lines);

        Assert.Equal(expected, Say(TextBoxes.Of(layout, new() { [(HtmlTextNode)box.FirstChild!] = (from, to) })));
    }

    [Theory]
    [InlineData("rl", "165+10,10+30")]
    [InlineData("lr", "25+10,10+30")]
    public void A_match_is_where_its_letters_are(string mode, string expected)
    {
        (_, DocumentLayout layout, _) = Load(mode, "aaaaaaaa bcdefghi");
        var find = new TextFind("cde", matchCase: true);
        find.Search(layout, () => false);

        Assert.Equal(1, find.Count);
        Assert.Equal(expected, Say([find.BoxOf(0)!.Value]));

        // Its highlight is in the group that turns the line.
        DisplayList list = find.Paint(layout.Paint());
        FillItem under = Assert.Single(list.Items.OfType<FillItem>(), item => item.Color is { R: 1, B: < 1 });
        Assert.Equal((10, 30), (under.Bounds.X, MathF.Round(under.Bounds.Width)));
        Assert.Contains(list.Items.OfType<PushTransformItem>(), group => group.Transform == TurnedText.Matrix);
    }

    // What is painted, in the group that turns the lines, and what a point finds on the page agree.
    [Theory]
    [InlineData("rl", "aaa bbb ccc ddd eee")]
    [InlineData("lr", "aaa <b style='padding: 5px 0'>bbb ccc</b> ddd")]
    [InlineData("rl", "<p dir=rtl>\u05D0\u05D1\u05D2 abc \u05D3\u05D4\u05D5 (12) \u05D6\u05D7</p>")]
    public void Every_painted_letter_is_found_where_it_is(string mode, string content)
    {
        (_, DocumentLayout layout, HtmlElement box) = Load(mode, content);
        int letters = 0;
        foreach (TextRunItem run in layout.Paint().Items.OfType<TextRunItem>())
        {
            var places = RunPlaces.Of(run);
            for (int i = 0; i < run.Text.Length; i++)
            {
                if (run.Text[i] == ' ' || run.Node is not { } node)
                    continue;
                letters++;
                int offset = run.Offsets![i];
                float from = places.StartOf(run.Advances, 0, i);
                float to = places.StartOf(run.Advances, 0, i + 1);
                LayoutRect found = Assert.Single(TextBoxes.Of(layout, new() { [node] = (offset, offset + 1) }));
                Assert.Equal((-run.LineBottom, -run.LineTop), (found.X, found.Right));
                Assert.Equal(Math.Min(from, to), found.Y, 0.01f);
                Assert.Equal(Math.Abs(to - from), found.Height, 0.01f);
                Assert.Equal(offset, At(from + (to - from) * 0.2f));
                Assert.Equal(offset + 1, At(from + (to - from) * 0.8f));

                int At(float y) => TextPlaces.At(layout, box, 4 - run.Baseline, y)!.Value.At.Offset;
            }
        }
        Assert.InRange(letters, 9, 40);
    }
}
