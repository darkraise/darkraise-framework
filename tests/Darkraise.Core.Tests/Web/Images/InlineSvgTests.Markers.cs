using System.Text.RegularExpressions;
using Darkraise.Layout.Painting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

public sealed partial class InlineSvgTests
{
    private const string Head =
        "<svg width=0 height=0><marker id=m orient=auto refX=4 refY=2 markerWidth=5 markerHeight=4><path d='M0 0L5 2L0 4z' /></marker>"
        + "<marker id=box viewBox='0 0 10 10' refX=10 refY=5 markerWidth=20 markerHeight=20 markerUnits=userSpaceOnUse orient=90><rect width=10 height=10 fill=context-stroke stroke=context-fill /></marker>"
        + "<marker id=back orient=auto-start-reverse><circle r=1 /></marker>"
        + "<marker id=open style='overflow: visible' opacity=.5><circle r=9 /></marker>"
        + "<marker id=self><path d='M0 0h1' marker-end='url(#self)' /></marker></svg>";

    // The way each marker points was read from Chrome 150's pixels, in degrees: the first, those between, the last.
    [Theory]
    [InlineData("M30 30L90 30L90 90", "0 45 90")]
    [InlineData("M30 30L90 30L90 90Z", "-67.5 45 157.5 -67.5")]
    [InlineData("M30 80C30 80 60 20 90 80", "-63.4 63.4")]
    [InlineData("M30 80C60 20 90 80 90 80", "-63.4 63.4")]
    [InlineData("M30 80C30 80 90 80 90 80", "0 0")]
    [InlineData("M30 30L30 30L30 90L30 90", "0 45 45 0")]
    [InlineData("M30 30L30 90M90 30L90 90", "90 90 90 90")]
    [InlineData("M60 60", "45")]
    [InlineData("M60 60Z", "0 0")]
    [InlineData("M30 60L90 60L30 60", "0 270 180")]
    [InlineData("M90 60L30 60L90 60", "180 90 0")]
    [InlineData("M60 30L60 90L60 30", "90 0 -90")]
    [InlineData("M60 90L60 30L60 90", "-90 180 90")]
    [InlineData("M30 30L90 70L30 30", "33.7 -56.3 -146.3")]
    [InlineData("M30 30L90 60L30 30", "26.6 116.6 -153.4")]
    [InlineData("M90 60L30 60L90 90", "180 103.3 26.6")]
    [InlineData("M30 60A30 30 0 0 1 90 60", "-90 90")]
    [InlineData("M30 30L90 30L90 90ZL30 90", "-67.5 45 157.5 -67.5 90")]
    [InlineData("M30 30h60v60h-60zM60 60", "-45 45 135 225 -45 45")]
    [InlineData("M30 30L90 30L90 90L30 30Z", "0 45 157.5 -67.5 0")]
    [InlineData("M30 30L90 30x", "0 0")]
    public void A_marker_turns_with_its_line_as_in_chrome(string path, string expected)
    {
        var outline = new SvgOutline(1000) { Vertices = [] };
        outline.Path(path);
        Assert.Equal(
            expected,
            string.Join(' ', outline.Vertices.Select(vertex => FormattableString.Invariant($"{vertex.Angle():0.#}")))
        );
    }

    [Theory]
    [InlineData("<path d='M10 10h20' marker-end='url(#m)' />", "matrix(1 0 0 1 26 8)")]
    [InlineData("<path d='M10 10h20' stroke-width=2 marker-end='url(#m)' />", "matrix(2 0 0 2 22 6)")]
    [InlineData("<path d='M10 10v20' marker-end='url(#m)' />", "matrix(0 1 -1 0 12 26)")]
    [InlineData("<line x1=10 y1=10 x2=30 y2=10 style='marker: url(#m)' />", "matrix(1 0 0 1 6 8) matrix(1 0 0 1 26 8)")]
    [InlineData(
        "<g marker-mid='url(#m)'><polyline points='0,9 10,9 20,9 30,9' /></g>",
        "matrix(1 0 0 1 6 7) matrix(1 0 0 1 16 7)"
    )]
    [InlineData("<path d='M0 20h20' stroke-width=9 marker-end='url(#box)' />", "matrix(0 1 -1 0 30 0)")]
    [InlineData("<path d='M10 10h20' marker-start='url(#back)' />", "matrix(-1 0 -0 -1 10 10)")]
    [InlineData("<path d='M10 10h20' stroke-width=0 marker-end='url(#m)' />", "")]
    [InlineData("<path d='M10 10h20' marker-end='url(#nothing)' />", "")]
    [InlineData("<path d='M10 10h20' marker-end='url(#m)' visibility=hidden />", "")]
    [InlineData("<rect width=9 height=9 marker-end='url(#m)' />", "")]
    [InlineData("<path d='M10 10h20' marker-end='url(#self)' />", "matrix(1 0 0 1 30 10)")]
    public void A_marker_stands_on_its_vertex(string shape, string expected)
    {
        string document = Document(Head, shape);
        Assert.DoesNotContain("<marker", document, StringComparison.Ordinal);
        Assert.DoesNotContain("marker-", document, StringComparison.Ordinal);
        Assert.Equal(
            expected,
            string.Join(' ', Regex.Matches(document, "<g transform=\"(.*?)\"").Select(match => match.Groups[1].Value))
        );
    }

    [Fact]
    public void A_marker_is_cut_off_at_its_box_and_takes_the_shapes_paint()
    {
        string document = Document(Head, "<path d='M0 20h20' fill=lime stroke=red marker-end='url(#box)' />");
        Assert.Contains("<svg width=\"20\" height=\"20\" viewBox=\"0 0 10 10\"><rect", document, StringComparison.Ordinal);
        Match rect = Regex.Match(document, "<rect[^>]*>");
        Assert.Contains("fill=\"rgb(255, 0, 0)\"", rect.Value, StringComparison.Ordinal);
        Assert.Contains("stroke=\"rgb(0, 255, 0)\"", rect.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void A_marker_can_show_outside_its_box()
    {
        string document = Document(Head, "<path d='M0 20h20' marker-end='url(#open)' />");
        Assert.Contains(
            "opacity=\"0.5\"><svg width=\"3\" height=\"3\" overflow=\"visible\">",
            document,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_shape_moves_and_fades_with_its_markers()
    {
        string document = Document(
            Head,
            "<path id=p d='M10 10h20' transform='translate(5 6)' opacity=.5 marker-end='url(#m)' />"
        );
        Assert.Contains("<g transform=\"matrix(1 0 0 1 5 6)\" opacity=\"0.5\"><path", document, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(document, "translate|1 5 6"));
        Assert.EndsWith("</svg></g></g></svg>", document, StringComparison.Ordinal);
    }

    [Fact]
    public void Context_paint_outside_a_marker_is_none()
    {
        string document = Document("", "<rect width=9 height=9 fill=context-stroke stroke=red />");
        Assert.Contains("fill=\"none\"", Regex.Match(document, "<rect[^>]*>").Value, StringComparison.Ordinal);
    }

    // Each of the page's markers counts, however many shapes they are on.
    // The marker's attributes are read once, not at each of the line's points.
    [Fact]
    public void A_long_attribute_of_a_marker_is_read_once_for_a_line()
    {
        string points = string.Join(' ', Enumerable.Range(0, 50_000).Select(i => $"{i % 40},{i % 39}"));
        string document = Serialized(
            $"<svg width=40 height=40><marker id=m viewBox='0 0 0 0{new string(' ', 1_000_000)}'><rect width=1 height=1 /></marker>"
                + $"<polyline marker-mid='url(#m)' points='{points}' /></svg>",
            out string[] issues
        );
        Assert.DoesNotContain("<rect", document, StringComparison.Ordinal);
        Assert.Empty(issues);
    }

    [Fact]
    public void Markers_of_a_long_line_end_at_the_pages_limit()
    {
        string line = "M0 0" + string.Concat(Enumerable.Repeat("h1", 60_000));
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            Head
                + $"<svg width=40 height=40><path d='{line}' marker-mid='url(#m)' /><path d='{line}' marker-mid='url(#m)' /></svg>",
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.Contains(page.Report.Items, item => item.Message.Contains("draw too much", StringComparison.Ordinal));
        }
    }
}
