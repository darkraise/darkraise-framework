using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class OldHtmlPaintingTests
{
    // The rules for parsing a legacy colour value (HTML §2.4.6).
    [Theory]
    [InlineData("red", 255, 0, 0)]
    [InlineData("abc", 10, 11, 12)]
    [InlineData("#abc", 170, 187, 204)]
    [InlineData("chucknorris", 192, 0, 0)]
    [InlineData("rgb(1,2,3)", 0, 16, 48)]
    [InlineData("0099CC99", 0, 156, 153)]
    [InlineData("  #0F0 ", 0, 255, 0)]
    [InlineData("#12", 1, 2, 0)]
    [InlineData("#1234567890", 18, 86, 144)]
    [InlineData("", 9, 9, 9)]
    [InlineData("transparent", 9, 9, 9)]
    public void A_colour_of_old_html_is_read_as_browsers_do(string value, int red, int green, int blue)
    {
        (_, DisplayList list) = Paint.Load($"<body text=#090909><font color='{value}'>x</font>");

        DisplayColor color = Assert.Single(list.Items.OfType<TextRunItem>()).Color;

        Assert.Equal(
            (red, green, blue),
            ((int)Math.Round(color.R * 255), (int)Math.Round(color.G * 255), (int)Math.Round(color.B * 255))
        );
    }

    [Fact]
    public void Any_rule_of_the_page_goes_before_an_attribute()
    {
        (_, DisplayList list) = Paint.Load(
            "<!doctype html><style>* { color: #000001 } td { background: #000002 }</style><table bgcolor=red>"
                + "<tr><td id=a bgcolor=lime><font color=red>x</font></table>"
        );

        Assert.Equal(1 / 255f, Assert.Single(list.Items.OfType<TextRunItem>()).Color.B, 0.001f);
        Assert.Equal(2 / 255f, Paint.Single<FillItem>(list, "a").Color.B, 0.001f);
    }
}
