using System.Text.RegularExpressions;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

public sealed partial class InlineSvgTests
{
    private const string Holes =
        "<svg width=0 height=0><mask id=w fill=white><rect width=9 height=9 fill-rule=evenodd /></mask>"
        + "<mask id=hole><rect width=40 height=40 fill=white /><circle r=5 /></mask>"
        + "<mask id=faded><rect width=40 height=40 fill=white opacity=.5 /></mask>"
        + "<mask id=empty></mask></svg>";

    [Theory]
    [InlineData("<rect id=r width=40 height=40 fill=red transform='translate(3 4)' mask='url(#w)' />")]
    [InlineData("<rect id=r width=40 height=40 fill=red transform='translate(3 4)' style='mask: url(#w)' />")]
    public void A_mask_of_white_shapes_is_written_as_a_clip(string shape)
    {
        string document = Document(Holes, shape);
        Match match = Regex.Match(
            document,
            "<clipPath id=\"(.*?)\"><rect ([^>]*)></rect></clipPath><g clip-path=\"url\\(#(.*?)\\)\"><rect id=\"r\" ([^>]*)></rect></g></svg>$"
        );
        Assert.True(match.Success, document);
        Assert.Equal(match.Groups[1].Value, match.Groups[3].Value);
        Assert.Contains("transform=\"matrix(1 0 0 1 3 4)\"", match.Groups[2].Value, StringComparison.Ordinal);
        Assert.Contains("clip-rule=\"evenodd\"", match.Groups[2].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("mask", match.Groups[4].Value, StringComparison.Ordinal);
    }

    // As in Chrome, nothing in the mask hides everything.
    [Fact]
    public void An_empty_mask_is_an_empty_clip()
    {
        Assert.Contains(
            "></clipPath><g clip-path=",
            Document(Holes, "<rect width=9 height=9 mask='url(#empty)' />"),
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("hole")]
    [InlineData("faded")]
    public void A_mask_that_is_no_clip_is_reported(string id)
    {
        (WebPage page, ManualWebHost host) = Load(
            $"{Holes}<svg width=40 height=40><g mask='url(#{id})'><rect width=9 height=9 /></g></svg>",
            new RecordingRasterizer()
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Contains(
                page.Report.Items,
                item =>
                    item.Message.Contains("An SVG mask of more than plain white shapes is not applied.", StringComparison.Ordinal)
            );
        }
    }

    [Fact]
    public void Text_with_a_pattern_is_reported()
    {
        (WebPage page, ManualWebHost host) = Load(
            $"{Tiles}<svg width=40 height=40><text y=20 fill='url(#a)'>a</text></svg>",
            new RecordingRasterizer()
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Contains(
                page.Report.Items,
                item => item.Message.Contains("only as the fill of a shape", StringComparison.Ordinal)
            );
        }
    }

    [Fact]
    public void A_group_that_hands_a_pattern_on_is_not_reported()
    {
        (WebPage page, ManualWebHost host) = Load(
            $"{Tiles}<svg width=40 height=40><g fill='url(#a)'><rect width=9 height=9 /></g></svg>",
            new RecordingRasterizer()
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Empty(page.Report.Items);
        }
    }
}
