using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

// What Chrome reads.
public sealed class HtmlTokenizationTests
{
    private static HtmlDocumentFragment Parse(string markup) => HtmlParser.ParseFragmentInto(markup, new HtmlElement("div"));

    private static string TextOf(string markup) => Parse(markup).InnerText;

    [Fact]
    public void Every_name_of_the_standard_stands_for_its_text()
    {
        Assert.Equal(2125, HtmlConstants.NamedEntities.Count);
        foreach ((string name, string text) in HtmlConstants.NamedEntities)
        {
            Assert.Equal(text + "x", TextOf($"&{name};x"));
            Assert.Equal(text + "x", ((HtmlElement)Parse($"<p title=\"&{name};x\">").FirstChild!).GetAttribute("title"));
        }
    }

    [Theory]
    [InlineData("&check;&cross;&comma;&dollar;&geq;&bullet;&AMP;", "✓✗,$≥•&")]
    [InlineData("&NotEqualTilde;&bne;&Afr;&fjlig;&CounterClockwiseContourIntegral;", "≂̸=⃥𝔄fj∳")]
    [InlineData("&copy2024 &nbspfoo &ltdiv&gt &lt5", "©2024 \u00A0foo <div> <5")]
    [InlineData("&notit; &notin; &notin &copy&copy &eacutex", "¬it; ∉ ¬in ©© éx")]
    [InlineData("&hellipx &hellip &foo; &; & &Copy; &CounterClockwiseContourIntegralx;", null)]
    public void The_longest_name_is_decoded_in_text(string markup, string? expected)
    {
        Assert.Equal(expected ?? markup, TextOf(markup));
    }

    [Fact]
    public void A_name_without_a_semicolon_stays_in_an_attribute_before_a_letter_a_digit_or_an_equals_sign()
    {
        var link = (HtmlElement)Parse("<a href='?a&copy=1&copy2&lta&amp;b&reg&copy;=&lt'>").FirstChild!;

        Assert.Equal("?a&copy=1&copy2&lta&b®©=<", link.GetAttribute("href"));
    }

    [Theory]
    [InlineData("&#65;&#66 &#x43;&#X44z&#x1F600;&#150;&#x80;", "AB CDz😀–€")]
    [InlineData("&#0;&#xD800;&#x110000;&#99999999999999999999;", "\uFFFD\uFFFD\uFFFD\uFFFD")]
    [InlineData("&#; &#x; &#Xg; &#", null)]
    public void A_numeric_reference_is_decoded_or_stays_as_written(string markup, string? expected)
    {
        Assert.Equal(expected ?? markup, TextOf(markup));
    }

    [Theory]
    [InlineData("<p class = \"x\" id= y title ='z' data-a=1 >")]
    [InlineData("<p class\n=\n\"x\" id\t=y title =z data-a = 1>")]
    [InlineData("<p class =x id =y title =z data-a =1/ b>")]
    public void White_space_may_surround_an_attributes_equals_sign(string markup)
    {
        var p = (HtmlElement)Parse(markup).FirstChild!;

        Assert.Equal("x", p.GetAttribute("class"));
        Assert.Equal("y", p.GetAttribute("id"));
        Assert.Equal("z", p.GetAttribute("title"));
        Assert.StartsWith("1", p.GetAttribute("data-a"));
    }

    [Fact]
    public void An_attribute_without_a_value_ends_before_the_next_one()
    {
        var input = (HtmlElement)Parse("<input disabled value = 5 checked >").FirstChild!;

        Assert.Equal(
            ["disabled=", "value=5", "checked="],
            input.Attributes.Select(attribute => $"{attribute.Name}={attribute.Value}")
        );
    }

    [Theory]
    [InlineData("<!--a--!>b", "<!--a-->b")]
    [InlineData("<!--a--!b-->c", "<!--a--!b-->c")]
    [InlineData("a<!", "a<!---->")]
    [InlineData("a</", "a&lt;/")]
    public void A_broken_comment_or_tag_is_read_as_browsers_read_it(string markup, string expected)
    {
        Assert.Equal(expected, Parse(markup).InnerHtml);
    }
}
