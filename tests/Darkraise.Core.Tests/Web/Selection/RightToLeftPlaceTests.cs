using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Layout.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Selection;

/// <summary>Where the characters of a line in both directions are: in the box font, whose letters are 16 px wide.</summary>
[Trait("Category", "Webview")]
public sealed class RightToLeftPlaceTests
{
    private const string Style = "<style>body { margin: 0 } p { margin: 0; font: 16px WebBox; width: 400px }</style>";

    // Seen from the left: a b _ gimel bet alef _ c d.
    private const string Mixed = "ab \u05D0\u05D1\u05D2 cd";

    private static (HtmlDocument Document, DocumentLayout Layout, HtmlTextNode Text) Load(string text, string levels)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load($"{Style}<p id=p>{text}</p>");
        HtmlElement p = document.GetElementById("p")!;
        HandMadeLines.Reorder(layout, p, levels);
        return (document, layout, (HtmlTextNode)p.FirstChild!);
    }

    private static string Spans(IEnumerable<LayoutRect> boxes) =>
        string.Join(' ', boxes.Select(box => string.Create(CultureInfo.InvariantCulture, $"{box.X:0}+{box.Width:0}")));

    [Fact]
    public void Every_x_of_a_mixed_line_is_a_unit_and_back()
    {
        (HtmlDocument document, DocumentLayout layout, HtmlTextNode text) = Load(Mixed, "000111000");
        int[] seen = [0, 1, 2, 5, 4, 3, 6, 7, 8];
        for (int i = 0; i < seen.Length; i++)
        {
            int unit = seen[i];
            bool turns = unit is >= 3 and < 6;
            Assert.Equal(turns ? unit + 1 : unit, Offset(16 * i + 5));
            Assert.Equal(turns ? unit : unit + 1, Offset(16 * i + 11));
            Assert.Equal($"{16 * i}+16", Spans(TextBoxes.Of(layout, new() { [text] = (unit, unit + 1) })));
        }

        int Offset(float x) => TextPlaces.At(layout, document.GetElementById("p")!, x, 8)!.Value.At.Offset;
    }

    [Theory]
    [InlineData(0, 9, "0+48 48+48 96+48")]
    [InlineData(1, 5, "16+32 64+32")]
    [InlineData(4, 8, "48+32 96+32")]
    [InlineData(4, 4, "80+0")]
    public void A_part_has_a_box_for_each_direction(int from, int to, string expected)
    {
        (_, DocumentLayout layout, HtmlTextNode text) = Load(Mixed, "000111000");

        Assert.Equal(expected, Spans(TextBoxes.Of(layout, new() { [text] = (from, to) })));
    }

    // Chrome 150's caretRangeFromPoint: above the line its text's beginning and below it the end, wherever they are seen.
    [Theory]
    [InlineData("\u05D0\u05D1\u05D2 abc", "1110000")]
    [InlineData("abc \u05D0\u05D1\u05D2", "2221111")]
    [InlineData("\u05D0\u05D1\u05D2 \u05D3\u05D4\u05D5", "1111111")]
    [InlineData("abc \u05D0\u05D1\u05D2", "0000111")]
    public void Above_a_line_is_its_beginning_and_below_it_its_end(string text, string levels)
    {
        (HtmlDocument document, DocumentLayout layout, _) = Load(text, levels);
        HtmlElement p = document.GetElementById("p")!;

        foreach (float x in (float[])[5, 390])
        {
            Assert.Equal(0, TextPlaces.At(layout, p, x, -5)!.Value.At.Offset);
            Assert.Equal(7, TextPlaces.At(layout, p, x, 50)!.Value.At.Offset);
        }
    }

    // Chrome 150's caretRangeFromPoint: the letters on both sides decide, and the line's direction only between two that differ.
    [Theory]
    [InlineData("<p>a{0}b</p>", false)]
    [InlineData("<p dir=rtl>a{0}b</p>", false)]
    [InlineData("<p>\u05D0{0}\u05D1</p>", true)]
    [InlineData("<p>a \u05D0{0}\u05D1 b</p>", true)]
    [InlineData("<p dir=rtl>\u05D0{0}\u05D1</p>", true)]
    [InlineData("<p dir=rtl>\u05D0 a{0}b \u05D1</p>", false)]
    [InlineData("<p>\u05D0{0} b</p>", false)]
    [InlineData("<p dir=rtl>\u05D0{0}b</p>", true)]
    [InlineData("<p dir=rtl>{0}</p>", true)]
    [InlineData("<p>a <span dir=rtl>{0}</span> b</p>", true)]
    [InlineData("<p dir=rtl>a<b style='display: block'>{0}</b>b</p>", true)]
    public void The_half_of_an_image_where_the_line_goes_on_is_behind_it(string line, bool leftIsBehind)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            Style + string.Format(CultureInfo.InvariantCulture, line, "<img id=i style='width: 40px; height: 20px'>")
        );
        HtmlElement image = document.GetElementById("i")!;
        LayoutBox box = layout.BoxOf(image)!;

        Assert.Equal(leftIsBehind, IsBehind(box.PaintX + 5));
        Assert.Equal(!leftIsBehind, IsBehind(box.PaintX + 35));

        bool IsBehind(float x) => TextPlaces.At(layout, image, x, box.PaintY + 10)!.Value.At.Previous == image;
    }

    [Theory]
    [InlineData("\u05D1", "64+16")]
    [InlineData("\u05D0\u05D1", "64+32")]
    [InlineData("b \u05D0", "16+32")]
    [InlineData("\u05D2 c", "48+16")]
    public void A_match_is_where_its_letters_are(string wanted, string expected)
    {
        (_, DocumentLayout layout, _) = Load(Mixed, "000111000");
        var find = new TextFind(wanted, matchCase: true);
        find.Search(layout, () => false);

        Assert.Equal(1, find.Count);
        Assert.Equal(expected, Spans([find.BoxOf(0)!.Value]));
    }

    [Fact]
    public void A_highlight_lies_under_its_letters_and_recolours_them()
    {
        (HtmlDocument document, DocumentLayout layout, _) = Load("\u05D0\u05D1\u05D2\u05D3", "1111");
        TextRunItem run = Assert.Single(layout.Paint().Items.OfType<TextRunItem>());
        var red = new DisplayColor(1, 0, 0, 1);

        IReadOnlyList<DisplayItem> items = TextHighlight.Draw(
            run,
            document.GetElementById("p")!,
            [new HighlightPart(1, 3, new DisplayColor(0, 0, 1, 1), red)]
        );

        DisplayRect under = Assert.Single(items.OfType<FillItem>()).Bounds;
        Assert.Equal((16, 48), (under.X, under.Right));
        // Before the part at its right, the part, and what follows at its left.
        DisplayRect[] clips = [.. items.OfType<PushClipItem>().Select(clip => clip.Bounds)];
        TextRunItem[] runs = [.. items.OfType<TextRunItem>()];
        Assert.Equal(3, clips.Length);
        Assert.Equal((48, true), (clips[0].X, clips[0].Right > 1000));
        Assert.Equal((16, 48), (clips[1].X, clips[1].Right));
        Assert.Equal((true, 16), (clips[2].X < -1000, clips[2].Right));
        Assert.Equal([run.Color, red, run.Color], runs.Select(item => item.Color));
        Assert.All(runs, item => Assert.Same(run.Context, item.Context));
    }
}
