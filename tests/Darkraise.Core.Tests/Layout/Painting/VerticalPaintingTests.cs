using System.Globalization;
using System.Numerics;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

/// <summary>
/// What vertical lines paint. The box font's letters are as wide as they are high, and lie on the line in a group that is turned.
/// </summary>
[Trait("Category", "Webview")]
public sealed class VerticalPaintingTests
{
    private const string Style =
        "<style>body { margin: 0 } #p { margin: 0; font: 20px/40px WebBox; width: 200px; height: 100px }"
        + " .rl { writing-mode: vertical-rl } .lr { writing-mode: vertical-lr } .side { text-orientation: sideways }</style>";

    private static (HtmlDocument Document, DocumentLayout Layout, DisplayList List) Load(string html)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + html);
        DisplayList list = layout.Paint();
        Paint.AssertBalanced(list);
        return (document, layout, list);
    }

    // The items with their boxes on the page, whatever groups they are in.
    private static List<(DisplayItem Item, DisplayRect Place)> Placed(DisplayList list)
    {
        var placed = new List<(DisplayItem, DisplayRect)>();
        var around = new Stack<Matrix3x2>();
        Matrix3x2 matrix = Matrix3x2.Identity;
        foreach (DisplayItem item in list.Items)
            switch (item)
            {
                case PushTransformItem push:
                    around.Push(matrix);
                    matrix = push.Transform * matrix;
                    break;
                case PopItem when around.Count > 0:
                    matrix = around.Pop();
                    break;
                case TextRunItem run:
                    Add(item, new DisplayRect(run.X, run.LineTop, run.Width, run.LineBottom - run.LineTop));
                    break;
                case DecorationItem line:
                    Add(item, line.Bounds);
                    break;
                case MarkerItem marker:
                    Add(item, marker.Bounds);
                    break;
                case BorderItem border:
                    Add(item, border.Bounds);
                    break;
            }
        return placed;

        void Add(DisplayItem item, DisplayRect rect)
        {
            var a = Vector2.Transform(new Vector2(rect.X, rect.Y), matrix);
            var b = Vector2.Transform(new Vector2(rect.Right, rect.Bottom), matrix);
            (Vector2 from, Vector2 to) = (Vector2.Min(a, b), Vector2.Max(a, b));
            placed.Add((item, new DisplayRect(from.X, from.Y, to.X - from.X, to.Y - from.Y)));
        }
    }

    private static string Places<T>(DisplayList list)
        where T : DisplayItem =>
        string.Join(" | ", Placed(list).Where(found => found.Item is T).Select(found => Say(found.Place)));

    private static string Say(DisplayRect r) =>
        string.Create(CultureInfo.InvariantCulture, $"{r.X:0.#}..{r.Right:0.#} {r.Y:0.#}..{r.Bottom:0.#}");

    [Theory]
    [InlineData("rl", "170..190 0..60 | 130..150 0..60")]
    [InlineData("lr", "10..30 0..60 | 50..70 0..60")]
    public void The_lines_of_a_text_are_runs_down_the_page(string mode, string expected)
    {
        (_, _, DisplayList list) = Load($"<p id=p class='side {mode}'>aaa bbb</p>");

        Assert.Equal(expected, Places<TextRunItem>(list));
        // Both lines of one text are in one group.
        Assert.Single(list.Items.OfType<PushTransformItem>());
        TextRunItem run = list.Items.OfType<TextRunItem>().First();
        Assert.Equal(16, run.Baseline - run.LineTop);
    }

    // What screenshots of Chrome 150 show of lines 20, 25 and 40 px high, from the left of the letters.
    [Theory]
    [InlineData(20, "underline", "", "-3..-1")]
    [InlineData(20, "underline", "lang=ja", "21..23")]
    [InlineData(20, "underline", "lang=ko-KR", "21..23")]
    [InlineData(20, "underline", "lang=JA_jp", "21..23")]
    [InlineData(20, "underline", "lang=und-Jpan", "21..23")]
    [InlineData(20, "underline", "lang=ja-Latn", "-3..-1")]
    [InlineData(20, "underline", "lang=zh-Hant-JP", "-3..-1")]
    [InlineData(20, "underline", "lang=ja class=side", "1..3")]
    [InlineData(20, "overline", "", "20..22")]
    [InlineData(20, "overline", "lang=ja", "-3..-1")]
    [InlineData(20, "overline", "class=side", "20..22")]
    [InlineData(20, "line-through", "lang=ja", "8..10")]
    [InlineData(25, "underline", "", "-3..-1")]
    [InlineData(25, "underline", "lang=ja", "26..28")]
    [InlineData(25, "overline", "", "26..28")]
    [InlineData(25, "overline", "class=side", "25..27")]
    [InlineData(40, "underline", "", "-5..-1")]
    [InlineData(40, "underline", "lang=ja", "41..45")]
    [InlineData(40, "overline", "lang=ja", "-5..-1")]
    [InlineData(25, "underline 2px; text-underline-offset: 6px", "", "-9..-7")]
    [InlineData(25, "underline 2px; text-underline-offset: 6px", "lang=ja", "32..34")]
    public void Lines_of_text_are_where_Chrome_has_them(int size, string line, string attributes, string expected)
    {
        foreach (string mode in (string[])["rl", "lr"])
        {
            (_, _, DisplayList list) = Load(
                $"<p id=p class={mode}><span {attributes} style='font-size: {size}px; text-decoration: {line}'>aaaa</span></p>"
            );

            List<(DisplayItem Item, DisplayRect Place)> placed = Placed(list);
            DisplayRect run = placed.Single(found => found.Item is TextRunItem).Place;
            DisplayRect drawn = placed.Single(found => found.Item is DecorationItem).Place;
            Assert.Equal(expected, string.Create(CultureInfo.InvariantCulture, $"{drawn.X - run.X:0}..{drawn.Right - run.X:0}"));
            Assert.Equal((run.Y, run.Bottom), (drawn.Y, drawn.Bottom));
        }
    }

    // Screenshots of Chrome 150: on a vertical line the size of the text counts, on a horizontal one that of the element.
    [Theory]
    [InlineData("rl", "underline", "2 5")]
    [InlineData("rl side", "underline", "2 5")]
    [InlineData("lr", "line-through", "2 5")]
    [InlineData("rl", "overline 10%", "2 5")]
    [InlineData("rl", "underline 3px", "3 3")]
    [InlineData("", "underline", "2 2")]
    public void A_line_is_as_thick_as_its_letters_ask(string mode, string line, string expected)
    {
        (_, _, DisplayList list) = Load(
            $"<p id=p class='{mode}' style='text-decoration: {line}'>aa<span style='font-size: 50px'>a</span></p>"
        );

        Assert.Equal(expected, string.Join(' ', list.Items.OfType<DecorationItem>().Select(item => $"{item.Bounds.Height:0}")));
    }

    [Fact]
    public void An_offset_in_percent_is_of_the_size_of_the_letters()
    {
        (_, _, DisplayList list) = Load(
            "<p id=p class='rl side' style='text-decoration: underline 1px; text-underline-offset: 20%'>aa"
                + "<span style='font-size: 50px'>a</span></p>"
        );

        float baseline = list.Items.OfType<TextRunItem>().First().Baseline;
        Assert.Equal([4, 10], list.Items.OfType<DecorationItem>().Select(item => MathF.Round(item.Bounds.Y - baseline)));
    }

    [Fact]
    public void A_shadow_falls_on_the_page_as_it_is_written()
    {
        (_, _, DisplayList list) = Load("<p id=p class=rl style='text-shadow: 30px 6px 1px blue'>aaa</p>");

        TextShadow shadow = Assert.Single(Assert.Single(list.Items.OfType<TextRunItem>()).Shadows);

        Matrix3x2 matrix = Assert.Single(list.Items.OfType<PushTransformItem>()).Transform;
        Assert.Equal(new Vector2(30, 6), Vector2.TransformNormal(new Vector2(shadow.OffsetX, shadow.OffsetY), matrix));
    }

    [Theory]
    [InlineData("rl", "2 0 2 2 | 2 2 2 0")]
    [InlineData("lr", "2 0 2 2 | 2 2 2 0")]
    public void A_box_over_two_lines_is_closed_at_its_top_and_its_bottom(string mode, string expected)
    {
        (_, _, DisplayList list) = Load(
            $"<p id=p class='side {mode}'>a<b id=b style='border: 2px solid red; border-radius: 3px'>aaa bbb</b></p>"
        );

        BorderItem[] borders = [.. list.Items.OfType<BorderItem>()];

        // Right, bottom, left and top of each.
        Assert.Equal(
            expected,
            string.Join(" | ", borders.Select(b => $"{b.Right.Width} {b.Bottom.Width} {b.Left.Width} {b.Top.Width}"))
        );
        Assert.Equal((true, true), (borders[0].Radii.BottomLeft.IsSquare, borders[0].Radii.BottomRight.IsSquare));
        Assert.Equal((false, false), (borders[0].Radii.TopLeft.IsSquare, borders[0].Radii.TopRight.IsSquare));
        Assert.Equal((true, true), (borders[1].Radii.TopLeft.IsSquare, borders[1].Radii.TopRight.IsSquare));
    }

    // Chrome 150: a bullet is where it is on a horizontal line, seen from the right.
    [Theory]
    [InlineData("disc inside", "rl side")]
    [InlineData("disc inside", "rl")]
    [InlineData("disc outside", "rl side")]
    [InlineData("disc outside", "rl")]
    public void A_bullet_turns_with_its_line(string type, string classes)
    {
        string list = $"<style>#p {{ list-style: {type} }}</style>";
        (_, _, DisplayList level) = Load(list + "<ul id=p style='padding: 0; height: 40px'><li>a</ul>");
        (_, _, DisplayList vertical) = Load(list + $"<ul id=p class='{classes}' style='padding: 0; width: 40px'><li>a</ul>");

        DisplayRect at = Assert.Single(level.Items.OfType<MarkerItem>()).Bounds;
        DisplayRect turned = Assert.Single(vertical.Items.OfType<MarkerItem>()).Bounds;

        Assert.Equal(Say(new DisplayRect(40 - at.Bottom, at.X, at.Height, at.Width)), Say(turned));
    }

    // Chrome 150: an open triangle points to the next line, a closed one along its own.
    [Theory]
    [InlineData("rl", "disclosure-open", MarkerShape.DisclosureOpen, -1, 0)]
    [InlineData("lr", "disclosure-open", MarkerShape.DisclosureOpen, 1, 0)]
    [InlineData("rl", "disclosure-closed", MarkerShape.DisclosureClosed, 0, 1)]
    [InlineData("lr", "disclosure-closed", MarkerShape.DisclosureClosed, 0, 1)]
    [InlineData("rl' dir='rtl", "disclosure-closed", MarkerShape.DisclosureClosedLeft, 0, -1)]
    public void A_triangle_points_along_the_text(string mode, string style, MarkerShape shape, int x, int y)
    {
        (_, _, DisplayList list) = Load($"<ul id=p class='{mode}' style='padding: 0; list-style: {style} inside'><li>a</ul>");

        MarkerItem marker = Assert.Single(list.Items.OfType<MarkerItem>());

        Assert.Equal(shape, marker.Shape);
        Vector2 own = shape switch
        {
            MarkerShape.DisclosureOpen => new(0, 1),
            MarkerShape.DisclosureClosedLeft => new(-1, 0),
            _ => new(1, 0),
        };
        var turn = (PushTransformItem)Paint.Enclosing(list, marker)[^1];
        Assert.Equal(new Vector2(x, y), Vector2.TransformNormal(own, turn.Transform));
    }

    [Fact]
    public void An_ellipsis_stands_at_the_bottom_of_its_line()
    {
        (_, _, DisplayList list) = Load(
            "<p id=p class='rl side' style='overflow: hidden; white-space: nowrap; text-overflow: ellipsis'>aaaaaaaa</p>"
        );

        List<(DisplayItem Item, DisplayRect Place)> runs = [.. Placed(list).Where(found => found.Item is TextRunItem)];

        Assert.Equal(["aaa", "\u2026"], runs.Select(found => ((TextRunItem)found.Item).Text));
        (TextRunItem text, TextRunItem dots) = ((TextRunItem)runs[0].Item, (TextRunItem)runs[1].Item);
        Assert.Equal((60, text.Baseline), (MathF.Round(dots.X), dots.Baseline));
    }

    [Fact]
    public void The_letters_that_a_background_shows_through_are_turned_too()
    {
        (_, _, DisplayList list) = Load("<p id=p class=rl style='background: blue; background-clip: text'>aaa</p>");

        IReadOnlyList<DisplayItem> shapes = Assert.Single(list.Items.OfType<PushTextClipItem>()).Shapes;

        Assert.Equal([typeof(PushTransformItem), typeof(TextRunItem), typeof(PopItem)], shapes.Select(shape => shape.GetType()));
    }

    [Theory]
    [InlineData("rl", 180, 30, "b")]
    [InlineData("rl", 180, 10, "p")]
    [InlineData("rl", 20, 30, "p")]
    [InlineData("lr", 20, 30, "b")]
    [InlineData("lr", 180, 30, "p")]
    public void A_point_hits_the_letters_that_are_there(string mode, float x, float y, string expected)
    {
        (_, _, DisplayList list) = Load($"<p id=p class='side {mode}'>a<b id=b>aa</b>a</p>");

        Assert.Equal(expected, list.HitTest(x, y)?.Id);
    }

    [Theory]
    [InlineData("<p id=p>aaa <b style='text-decoration: underline'>bb</b></p>")]
    [InlineData("<ul id=p><li>a</ul>")]
    public void A_horizontal_page_turns_nothing(string html)
    {
        (_, _, DisplayList list) = Load(html);

        Assert.Empty(list.Items.OfType<PushTransformItem>());
    }

    // A text of its own for each letter: its group, its line and the letter.
    [Fact]
    public void Many_short_texts_cost_four_items_each()
    {
        const int count = 5000;
        string text = string.Concat(Enumerable.Repeat("<i>a</i>", count));

        (_, DocumentLayout layout, DisplayList list) = Load($"<p id=p class=rl style='text-decoration: underline'>{text}</p>");

        Assert.Equal(DisplayListCut.None, list.Cut);
        Assert.InRange(list.Items.Count, 4 * count, 4 * count + 10);
        Paint.AssertBalanced(DisplayListBuilder.Build(layout, 100_000, whole: true));
    }
}
