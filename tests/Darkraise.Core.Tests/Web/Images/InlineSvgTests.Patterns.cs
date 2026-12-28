using System.Text.RegularExpressions;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

public sealed partial class InlineSvgTests
{
    private const string Tiles =
        "<svg width=0 height=0>"
        + "<pattern id=a x=5 y=5 width=20 height=20 patternUnits=userSpaceOnUse><rect width=10 height=10 fill=red /></pattern>"
        + "<pattern id=b x=.1 y=.1 width=.5 height=.5 patternContentUnits=objectBoundingBox><rect width=.1 height=.1 /></pattern>"
        + "<pattern id=c width=20 height=20 patternUnits=userSpaceOnUse viewBox='0 0 10 10'><rect width=5 height=5 /></pattern>"
        + "<pattern id=d width=20 height=20 patternUnits=userSpaceOnUse patternTransform='translate(5 0) scale(2)'><rect width=10 height=10 /></pattern>"
        + "<pattern id=e href='#a' width=40 />"
        + "<pattern id=far x=-40000000 width=50 height=50 patternUnits=userSpaceOnUse><rect width=10 height=10 /></pattern>"
        + "<pattern id=nothing width=0 height=20 patternUnits=userSpaceOnUse><rect width=10 height=10 /></pattern>"
        + "<pattern id=tiny width=.1 height=.1 patternUnits=userSpaceOnUse><rect width=10 height=10 /></pattern>"
        + "<pattern id=self width=20 height=20 patternUnits=userSpaceOnUse><rect width=9 height=9 fill='url(#self)' /></pattern></svg>";

    // Where the tiles start was read from Chrome 150's pixels.
    [Theory]
    [InlineData("a", "-15,-15 5,-15 25,-15 -15,5 5,5 25,5 -15,25 5,25 25,25", "20x20 ")]
    [InlineData("b", "-16,-16 4,-16 24,-16 -16,4 4,4 24,4 -16,24 4,24 24,24", "20x20 0 0 0.5 0.5")]
    [InlineData("c", "0,0 20,0 0,20 20,20", "20x20 0 0 10 10")]
    [InlineData("d", "-20,0 0,0", "20x20 ")]
    [InlineData("e", "-35,-15 5,-15 -35,5 5,5 -35,25 5,25", "40x20 ")]
    [InlineData("self", "0,0 20,0 0,20 20,20", "20x20 ")]
    [InlineData("far", "0,0", "50x50 ")]
    [InlineData("nothing", "", "")]
    [InlineData("tiny", "", "")]
    public void A_pattern_is_laid_in_tiles_under_the_shape(string id, string places, string size)
    {
        string document = Document(Tiles, $"<rect width=40 height=40 stroke=red fill='url(#{id})' />");
        MatchCollection tiles = Regex.Matches(
            document,
            "<svg x=\"(.*?)\" y=\"(.*?)\" width=\"(.*?)\" height=\"(.*?)\"(?: viewBox=\"(.*?)\")?"
        );
        Assert.Equal(places, string.Join(' ', tiles.Select(tile => $"{tile.Groups[1].Value},{tile.Groups[2].Value}")));
        Assert.All(tiles, tile => Assert.Equal(size, $"{tile.Groups[3].Value}x{tile.Groups[4].Value} {tile.Groups[5].Value}"));
        Assert.DoesNotContain("<pattern", document, StringComparison.Ordinal);
        Assert.DoesNotContain($"url(#{id})", document, StringComparison.Ordinal);
        Assert.Contains("stroke=\"rgb(255, 0, 0)\"", document, StringComparison.Ordinal);
    }

    // Its rows alone would be thirty million, more than a float can count one by one.
    [Fact]
    public void A_shape_without_a_width_has_no_tiles()
    {
        string document = Document(Tiles, "<path d='M0 0V600000000' fill='url(#c)' />");
        Assert.DoesNotContain("clip-path", document, StringComparison.Ordinal);
    }

    [Fact]
    public void A_pattern_is_cut_out_with_the_shape_as_it_would_be_filled()
    {
        string document = Document(
            Tiles,
            "<path id=p d='M0 0h9v9z' transform='translate(2 3)' fill-rule=evenodd fill-opacity=.5 fill='url(#a)' />"
        );
        Match clip = Regex.Match(
            document,
            "<clipPath id=\"(.*?)\"><path([^>]*)/></clipPath><g clip-path=\"url\\(#(.*?)\\)\" opacity=\"0.5\">"
        );
        Assert.True(clip.Success);
        Assert.Equal(clip.Groups[1].Value, clip.Groups[3].Value);
        Assert.Contains("clip-rule=\"evenodd\"", clip.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain(" id=", clip.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("transform", clip.Groups[2].Value, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(document, "matrix\\(1 0 0 1 2 3\\)"));
        Assert.Single(Regex.Matches(document, " id=\"p\""));
    }

    [Theory]
    [InlineData(
        "<rect width=40 height=40 fill='url(#tiny)' />",
        "An SVG pattern has more than 10,000 tiles in a shape: it is not drawn."
    )]
    [InlineData("<g style='filter: blur(2px)'></g>", "The filter of an element inside an SVG is not drawn.")]
    [InlineData("<g filter='url(#a)'></g>", "The filter of an element inside an SVG is not drawn.")]
    [InlineData("<g style='mix-blend-mode: screen'></g>", "The mix-blend-mode of an element inside an SVG is not drawn.")]
    [InlineData(
        "<g style='mask-image: linear-gradient(red, red)'></g>",
        "The mask-image of an element inside an SVG is not drawn."
    )]
    [InlineData("<path d='M0 0h9' stroke='url(#a)' />", "An SVG pattern is drawn only as the fill of a shape.")]
    [InlineData("<use href='#elsewhere' />", "An SVG pattern on a shape that a use element shows is not drawn.")]
    public void What_is_not_drawn_in_an_svg_is_reported(string shape, string message)
    {
        (WebPage page, ManualWebHost host) = Load(
            Tiles
                + "<svg width=0 height=0><symbol><rect id=elsewhere width=9 height=9 fill='url(#a)' /></symbol></svg>"
                + $"<svg width=40 height=40>{shape}</svg>",
            new RecordingRasterizer()
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Contains(page.Report.Items, item => item.Message.Contains(message, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_tiles_of_many_shapes_end_at_the_pages_limit()
    {
        string shapes = string.Concat(Enumerable.Repeat("<rect width=1000 height=1000 fill='url(#a)' />", 60));
        (WebPage page, ManualWebHost host) = Load($"{Tiles}<svg width=40 height=40>{shapes}</svg>", new RecordingRasterizer());
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Contains(page.Report.Items, item => item.Message.Contains("draw too much", StringComparison.Ordinal));
        }
    }
}
