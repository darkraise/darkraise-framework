using Darkraise.Css;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Restyling;

// Elements that turn to right-to-left or vertical lines once the page is laid out, and back.
public sealed partial class LayoutReuseTests
{
    private static readonly string[] Turns =
    [
        "direction: rtl",
        "direction: ltr",
        "writing-mode: vertical-rl",
        "writing-mode: vertical-lr; height: 90px",
        "writing-mode: horizontal-tb",
        "writing-mode: vertical-rl; direction: rtl",
    ];

    private static string Turn(Page page, Random random)
    {
        HtmlElement body = page.Document.Body!;
        HtmlElement one = Pick(random, [body, .. body.DescendantElements().Where(e => e.LocalName != "style")]);
        if (random.Next(3) == 0)
        {
            string direction = Pick(random, ["rtl", "ltr", "auto"]);
            one.SetAttribute("dir", direction);
            return $"dir of {one.LocalName} is {direction}";
        }
        string style = Pick(random, Turns);
        one.SetAttribute("style", style);
        return $"style of {one.LocalName} is {style}";
    }

    [Fact]
    public void It_does_where_elements_turn_between_two_layouts() => Compare(hasTrees: false, turns: true);

    [Theory]
    [InlineData("dir", "rtl")]
    [InlineData("style", "writing-mode: vertical-rl")]
    [InlineData("style", "writing-mode: vertical-lr; direction: rtl")]
    public void A_page_keeps_its_boxes_until_it_turns(string attribute, string value)
    {
        using var page = new Page(
            "<!DOCTYPE html><style>p { width: 90px; margin: 3px 5px 7px 11px }</style>"
                + "<div id=a><p>some words on lines</p><p id=b>and more</p></div><div><p>others</p></div>"
        );
        int whole = page.Whole().Context!.BoxLayouts;
        page["b"].AppendChild(page.Document.CreateTextNode("!"));
        Assert.InRange(page.Again().Context!.BoxLayouts, 1, whole - 1);

        page["a"].SetAttribute(attribute, value);
        Assert.Null(Difference(page.Again(), page.Whole()));

        page["b"].AppendChild(page.Document.CreateTextNode("!"));
        Assert.Null(Difference(page.Again(), page.Whole()));
        page["a"].RemoveAttribute(attribute);
        Assert.Null(Difference(page.Again(), page.Whole()));
    }
}
