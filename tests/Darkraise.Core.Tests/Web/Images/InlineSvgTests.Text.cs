using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Layout.Text;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// SVG text is written as the outlines of its letters. The box font's letters are squares of an em, 0.8 of it above the
// baseline, so an outline tells where its letter stands: its left and top, from Chrome 150's getStartPositionOfChar() and
// getBBox() of the same text in the same font.
public sealed partial class InlineSvgTests
{
    private const string TextStyle =
        "<style>svg { font: 20px box } .m { text-anchor: middle } .u { text-transform: uppercase }</style>"
        + "<svg width=400 height=200 viewBox='0 0 200 100'>";

    private static string Letters(string document) =>
        string.Join(
            ' ',
            Regex
                .Matches(document, "[M][^Z]*Z")
                .Select(contour =>
                {
                    float[] points =
                    [
                        .. Regex
                            .Matches(contour.Value, "-?[\\d.]+")
                            .Select(number => float.Parse(number.Value, CultureInfo.InvariantCulture)),
                    ];
                    float left = points.Where((_, i) => i % 2 == 0).Min();
                    float top = points.Where((_, i) => i % 2 == 1).Min();
                    return string.Create(CultureInfo.InvariantCulture, $"{left:0.##},{top:0.##}");
                })
        );

    [Theory]
    [InlineData("<text x=10 y=20>ab c</text>", "10,4 30,4 70,4")]
    [InlineData("<text x=100 y=20 text-anchor=middle>abc</text>", "70,4 90,4 110,4")]
    [InlineData("<text x=100 y=20 class=m>a <tspan>b</tspan>  c </text>", "50,4 90,4 130,4")]
    [InlineData("<text x=50% y=50% text-anchor=end font-size=10>abc</text>", "70,42 80,42 90,42")]
    [InlineData("<text x='10 30 60' y='5 6' dx='1 2' dy='0 0 3'>abcd</text>", "11,-11 32,-10 60,-7 80,-7")]
    [InlineData("<text x=10 y=20>a<tspan x=40 dy=1em>bc</tspan>d</text>", "10,4 40,24 60,24 80,24")]
    [InlineData("<text x=10 y=20 letter-spacing=2>abc</text>", "10,4 32,4 54,4")]
    [InlineData("<text x=10 y=20 text-anchor=middle>a<tspan x=100 text-anchor=end>bcd</tspan></text>", "0,4 40,4 60,4 80,4")]
    [InlineData("<text x=10 y=20 dx=5 text-anchor=end>ab</text>", "-25,4 -5,4")]
    [InlineData("<text x='1 2 3' y=0>a<tspan x=50>b</tspan>c</text>", "1,-16 50,-16 3,-16")]
    [InlineData("<text x=0 y=0>\n   a\n   b </text>", "0,-16 40,-16")]
    [InlineData("<text x=0 y=0 xml:space=preserve>  a\n b</text>", "40,-16 100,-16")]
    [InlineData("<text x=10 y=20 xml:space=preserve>a <tspan>b  c</tspan></text>", "10,4 50,4 110,4")]
    [InlineData("<g xml:space=preserve><text x=0 y=0>  a  b</text></g>", "0,-16 40,-16")]
    [InlineData("<text x='10 60 110 160' y=20>a&#x1F600;b</text>", "10,4 60,4 110,4")]
    [InlineData("<text x=0 y=0 class=u>a\u00df</text>", "0,-16 20,-16 40,-16")]
    [InlineData(
        "<text>a<tspan style='display:none'>xx</tspan><tspan style='visibility:hidden'>y</tspan>b</text>",
        "0,-16 40,-16"
    )]
    [InlineData("<text style='x: 5px' x=9 y=0>a</text>", "9,-16")]
    public void Letters_stand_where_Chrome_sets_them(string text, string expected) =>
        Assert.Equal(expected, Letters(Serialized(TextStyle + text + "</svg>", out _)));

    [Theory]
    [InlineData("<text dominant-baseline=middle>a<tspan font-size=40>b</tspan></text>", "0,-8 20,-16")]
    [InlineData("<text dominant-baseline=central>a</text>", "0,-10")]
    [InlineData("<text style='dominant-baseline: hanging'>a</text>", "0,-3.2")]
    [InlineData("<text dominant-baseline=text-before-edge>a</text>", "0,0")]
    [InlineData("<text dominant-baseline=text-after-edge>a</text>", "0,-20")]
    [InlineData("<text dominant-baseline=ideographic>a</text>", "0,-20")]
    [InlineData("<text dominant-baseline=mathematical>a</text>", "0,-8")]
    [InlineData("<text>a<tspan alignment-baseline=middle>b</tspan></text>", "0,-16 20,-8")]
    public void Letters_hang_from_the_baseline_the_page_names(string text, string expected) =>
        Assert.Equal(expected, Letters(Serialized(TextStyle + text + "</svg>", out _)));

    // A chart whose view box is a few units wide has letters of a fraction of one.
    [Fact]
    public void Letters_smaller_than_a_font_goes_are_scaled()
    {
        string document = Serialized(TextStyle + "<text y=1 font-size=0.5>ab</text></svg>", out _);
        Assert.Equal("0,0.6 0.5,0.6", Letters(document));
    }

    [Fact]
    public void Each_part_of_a_text_has_its_own_paint_in_the_place_of_the_text()
    {
        string document = Serialized(
            TextStyle
                + "<rect id=r width=1 height=1 /><text id=t opacity=.5 transform='rotate(-90)' fill=red fill-rule=evenodd>a"
                + "<tspan fill='rgba(0,0,255,.2)' stroke=lime stroke-linejoin=round>b</tspan></text><rect id=s width=1 height=1 /></svg>",
            out string[] issues
        );
        Assert.Equal(
            "rect id=r width=1 height=1|g id=t transform=rotate(-90) fill-rule=evenodd|rect id=s width=1 height=1",
            Parts(document)
        );
        string[] paints =
        [
            .. Regex
                .Matches(document, "<path d=\"[^\"]*\" ([^/]*?) ?/>")
                .Select(match => match.Groups[1].Value.Replace("\"", "", StringComparison.Ordinal)),
        ];
        Assert.Equal(
            [
                "fill=rgb(255, 0, 0) stroke=none stroke-width=1px color=rgb(0, 0, 0) fill-rule=nonzero",
                "fill=rgb(0, 0, 255) stroke=rgb(0, 255, 0) stroke-width=1px color=rgb(0, 0, 0) fill-opacity=0.2 fill-rule=nonzero stroke-linejoin=round",
            ],
            paints
        );
        Assert.DoesNotContain(issues, message => message.StartsWith("SVG text", StringComparison.Ordinal));
    }

    // Chrome 159 draws the letters of this at a half, 0.05 and 0.025.
    [Fact]
    public void An_opacity_inside_a_text_is_of_its_letters()
    {
        string document = Serialized(
            TextStyle + "<text opacity=.5>a<tspan opacity=.1>b<tspan style='opacity: .5'>c</tspan></tspan></text></svg>",
            out _
        );
        Assert.Matches("<g [^>]*opacity=\"0.5\"", document);
        Assert.Equal(
            ["", "0.1", "0.05"],
            Regex
                .Matches(document, "<path [^>]*>")
                .Select(path => Regex.Match(path.Value, " opacity=\"([^\"]*)\"").Groups[1].Value)
        );
    }

    [Theory]
    [InlineData("<text rotate=45>a</text>")]
    [InlineData("<text>a<tspan textLength=200>b</tspan></text>")]
    public void Attributes_of_text_that_do_nothing_are_reported(string text)
    {
        Serialized(TextStyle + text + "</svg>", out string[] issues);
        Assert.Contains("The rotate and textLength attributes of SVG text are ignored.", issues);
    }

    // A script can move a space to a new place at every frame.
    [Fact]
    public void Outlines_without_letters_are_let_go_too()
    {
        ITextMeasurer measurer = Options(new RecordingRasterizer()).TextMeasurer;
        var outlines = new SvgTextOutlines(measurer);
        FontHandle font = measurer.ResolveFont(new FontQuery(["box"], 20, 400, FontSlant.Normal));
        int most = 0;
        for (int i = 0; i < 200_000; i++)
        {
            outlines.PathOf(new(font, " ", default, i, 0, 1), int.MaxValue);
            most = Math.Max(most, outlines.Count);
        }
        Assert.InRange(most, 1_000, 70_000);
    }

    [Fact]
    public void The_outline_of_a_run_ends_past_the_characters_left()
    {
        ITextMeasurer measurer = Options(new RecordingRasterizer()).TextMeasurer;
        var outlines = new SvgTextOutlines(measurer);
        FontHandle font = measurer.ResolveFont(new FontQuery(["box"], 20, 400, FontSlant.Normal));
        var run = new SvgTextOutlines.Run(font, new string('a', 10_000), default, 0, 0, 1);
        Assert.InRange(outlines.PathOf(run, 1_000)!.Length, 1_001, 1_100);
        Assert.InRange(outlines.PathOf(run, int.MaxValue)!.Length, 100_000, int.MaxValue);
    }

    [Fact]
    public void Text_past_its_limit_and_on_a_path_is_reported()
    {
        string document = Serialized(
            TextStyle + "<text>" + new string('a', 20_001) + "</text><text><textPath href=#p>b</textPath></text></svg>",
            out string[] issues
        );
        Assert.Equal(20_000, document.Count(c => c == 'M'));
        Assert.Contains("Some SVG text is not shown: it is too long.", issues);
        Assert.Contains("SVG text on a path is not shown.", issues);
    }
}
