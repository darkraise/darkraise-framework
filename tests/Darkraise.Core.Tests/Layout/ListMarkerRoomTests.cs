using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

/// <summary>The room an outside list marker takes, and the pictures of markers, with the boxes Chrome 150 gives.</summary>
[Trait("Category", "Webview")]
public sealed class ListMarkerRoomTests
{
    [Theory]
    [InlineData("<ul><li><p style='font-size:8px;margin:0'>a</p></ul>", "0 16 800 15, 0 16 800 15, 40 16 760 15, 40 23 760 8")]
    [InlineData(
        "<ol><li><p style='font-size:8px;margin:0'>a</p><p>b</p></ol>",
        "0 16 800 47, 0 16 800 47, 40 16 760 47, 40 23 760 8, 40 47 760 16"
    )]
    [InlineData(
        "<ul><li><h2 style='font-size:40px;margin:0'>a</h2></ul>",
        "0 16 800 40, 0 16 800 40, 40 16 760 40, 40 16 760 40"
    )]
    [InlineData(
        "<ul style='line-height:30px'><li><p style='line-height:10px;margin:0'>a</p></ul>",
        "0 16 800 20, 0 16 800 20, 40 16 760 20, 40 26 760 10"
    )]
    [InlineData(
        "<style>li::marker{font-size:40px}</style><ol><li>a<b style='float:left'>f</b><br>b<i>c</i></ol>",
        "0 16 800 51, 0 0 0 0, 0 16 800 51, 40 16 760 51, 40 35 16.02 16, 72.03 35 0 16, 56.02 51 16.02 16"
    )]
    [InlineData(
        "<style>li::marker{font-size:40px}</style><ol><li style='height:20px;padding-top:10px'>a<i>b</i></ol>",
        "0 16 800 30, 0 0 0 0, 0 16 800 30, 40 16 760 30, 56.02 45 16.02 16"
    )]
    [InlineData(
        "<ul><li><hr><div style='display:flex;font-size:8px'>a</div><p style='position:absolute'>b</p></ul>",
        "0 16 800 25, 0 16 800 25, 40 16 760 25, 40 16 760 2, 40 33 760 8, 40 57 16.02 16"
    )]
    [InlineData(
        "<ul><li><ul style='font-size:8px'><li>a</ul></ul>",
        "0 16 800 15, 0 16 800 15, 40 16 760 15, 40 23 760 8, 80 23 720 8"
    )]
    [InlineData(
        "<ul><li style='columns:2;font-size:8px'><p style='font-size:4px;margin:0'>a</p></ul>",
        "0 16 800 4, 0 16 800 4, 40 16 760 4, 40 16 376 4"
    )]
    [InlineData(
        "<ul><li style='padding:5px'><div style='height:5px'></div></ul>",
        "0 16 800 16, 0 16 800 16, 40 16 760 16, 45 21 750 5"
    )]
    [InlineData(
        "<style>li::marker{font-size:40px}</style><ol><li><div></div></ol>",
        "0 16 800 40, 0 0 0 0, 0 16 800 40, 40 16 760 40, 40 16 760 0"
    )]
    [InlineData("<style>li::marker{font-size:40px}</style><ol><li></ol>", "0 16 800 35, 0 0 0 0, 0 16 800 35, 40 16 760 35")]
    [InlineData(
        "<ul><li><textarea style='display:block;font-size:8px;height:20px'></textarea></ul>",
        "0 16 800 30, 0 16 800 30, 40 16 760 30, 40 20 181 26"
    )]
    public void A_marker_higher_than_the_first_line_moves_it_down(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul><li>a<i>b</i></ul>",
        "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33, 56.02 33 16.02 16"
    )]
    [InlineData("<style>ul{list-style-image:url(a.png)}</style><ul><li></ul>", "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33")]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul><li><div style='height:5px'></div></ul>",
        "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33, 40 16 760 5"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul><li><p>a</p></ul>",
        "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33, 40 33 760 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul style='list-style-position:inside'><li>a<i>b</i></ul>",
        "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33, 93.02 33 16.02 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul><li style='list-style-type:none'>a<i>b</i></ul>",
        "0 16 800 33, 0 0 0 0, 0 16 800 33, 40 16 760 33, 56.02 33 16.02 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul style='list-style-image:image-set(url(a.png) 2x)'><li>a<i>b</i></ul>",
        "0 16 800 18, 0 0 0 0, 0 16 800 18, 40 16 760 18, 56.02 18 16.02 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><style>li::marker{content:\"x\"}</style><ul><li>a<i>b</i></ul>",
        "0 16 800 16, 0 0 0 0, 0 0 0 0, 0 16 800 16, 40 16 760 16, 56.02 16 16.02 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><style>li::marker{content:none}</style><ul><li>a<i>b</i></ul>",
        "0 16 800 16, 0 0 0 0, 0 0 0 0, 0 16 800 16, 40 16 760 16, 56.02 16 16.02 16"
    )]
    [InlineData(
        "<style>ul{list-style-image:url(a.png)}</style><ul style='line-height:50px'><li>a<i>b</i></ul>",
        "0 16 800 50, 0 0 0 0, 0 16 800 50, 40 16 760 50, 56.02 33 16.02 16"
    )]
    public void The_picture_of_a_marker_has_its_own_size(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected, new ImageSize(30, 30));

    [Theory]
    [InlineData("", "3 0 30 30")]
    [InlineData("list-style-position: inside", "40 0 30 30")]
    public void The_picture_stands_seven_pixels_before_the_text(string style, string expected)
    {
        (_, DisplayList list) = Paint.Load(Page(style), background: new ImageSize(30, 30));
        DisplayRect at = Assert.Single(list.Items.OfType<ImageItem>()).Destination;
        Assert.Equal(expected, FormattableString.Invariant($"{at.X} {at.Y} {at.Width} {at.Height}"));
    }

    [Fact]
    public void A_picture_of_unknown_size_leaves_the_type()
    {
        (_, DisplayList list) = Paint.Load(Page("list-style-type: '#'"));
        Assert.Empty(list.Items.OfType<ImageItem>());
        Assert.Equal(["#", "a"], list.Items.OfType<TextRunItem>().Select(item => item.Text.Trim()));
    }

    [Theory]
    [InlineData("1e300x")]
    [InlineData("1e-300x")]
    public void A_picture_of_an_extreme_density_keeps_finite_boxes(string density)
    {
        string picture = $"image-set(url(a.png) {density})";
        string html =
            $"<style>p::before {{ content: {picture} }}</style><ul><li style='list-style-image:{picture}'>a</ul><p>b</p>";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html, 800, 600, background: new ImageSize(30, 30));
        foreach (HtmlElement element in document.Body!.Descendants().OfType<HtmlElement>())
        {
            LayoutRect box = layout.BorderBox(element)!.Value;
            Assert.True(float.IsFinite(box.X + box.Y + box.Width + box.Height), $"{element.LocalName}: {box}");
        }
    }

    private static string Page(string style) =>
        $"<style>body {{ margin: 0 }} ul {{ margin: 0; list-style-image: url(a.png); {style} }}</style><ul><li>a</ul>";
}
