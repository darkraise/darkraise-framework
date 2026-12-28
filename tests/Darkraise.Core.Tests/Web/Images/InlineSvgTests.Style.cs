using System.Text.RegularExpressions;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// The rasterizer reads presentation attributes only: what the page's styles say of a shape's paint is written as them.
public sealed partial class InlineSvgTests
{
    private static string Serialized(string html, out string[] issues)
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(html, rasterizer);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            issues = [.. page.Report.Items.Select(row => row.Message)];
            return rasterizer.Calls.Last().Document;
        }
    }

    // The elements that have an id, without the attributes every element has.
    private static string Parts(string document) =>
        string.Join(
            '|',
            Regex
                .Matches(document, "<\\w+ id=[^>]*>")
                .Select(match => Regex.Replace(match.Value, " (fill|stroke|stroke-width|opacity|color)=\"[^\"]*\"|[<>\"]", ""))
        );

    [Fact]
    public void Paint_properties_of_a_class_a_style_attribute_or_an_attribute_are_written()
    {
        string document = Serialized(
            "<style>.line { stroke-dasharray: 4 2px; stroke-dashoffset: -1; stroke-linecap: round; stroke-linejoin: bevel; "
                + "stroke-miterlimit: 2 } .hole { fill-rule: evenodd; clip-path: url(#c) }</style>"
                + "<svg width=10 height=10><path id=a class=line /><path id=b class=hole clip-rule=evenodd />"
                + "<path id=c style='fill-opacity: 50%; stroke-opacity: .25' /><path id=d stroke-linecap=square stroke-dasharray='1,2 3' /></svg>",
            out _
        );
        Assert.Equal(
            "path id=a stroke-linecap=round stroke-linejoin=bevel stroke-miterlimit=2 stroke-dasharray=4,2 stroke-dashoffset=-1"
                + "|path id=b fill-rule=evenodd clip-rule=evenodd clip-path=url(#c)|path id=c fill-opacity=0.5 stroke-opacity=0.25"
                + "|path id=d stroke-linecap=square stroke-dasharray=1,2,3,1,2,3",
            Parts(document)
        );
    }

    [Fact]
    public void A_rule_takes_a_clip_path_attribute_away()
    {
        string document = Serialized(
            "<svg width=10 height=10><path id=a clip-path=\"url('#c')\" /><path id=b clip-path='url(#c)' style='clip-path: none' /></svg>",
            out _
        );
        Assert.Equal("path id=a clip-path=url(#c)|path id=b", Parts(document));
    }

    // The rasterizer would scale them again.
    [Fact]
    public void Dashes_scaled_along_a_path_length_come_without_it()
    {
        string document = Serialized(
            "<svg width=200 height=10><path id=a pathLength=10 stroke-dasharray='1 1' d='M0 5h200' /></svg>",
            out _
        );
        Assert.Equal("path id=a d=M0 5h200 stroke-dasharray=20,20", Parts(document));
    }

    [Fact]
    public void Paint_properties_are_inherited_from_a_group_and_from_the_html_around()
    {
        string document = Serialized(
            "<div style='stroke-linecap: round'><svg width=10 height=10><g id=a style='fill-opacity: .5'><path id=b />"
                + "<path id=c style='fill-opacity: 1; stroke-linecap: butt' /></g></svg></div>",
            out _
        );
        Assert.Contains(" stroke-linecap=\"round\"", document[..document.IndexOf('>')], StringComparison.Ordinal);
        Assert.Equal("g id=a fill-opacity=0.5|path id=b|path id=c fill-opacity=1 stroke-linecap=butt", Parts(document));
    }

    [Fact]
    public void A_colour_with_an_alpha_is_written_as_a_colour_and_an_opacity()
    {
        string document = Serialized(
            "<svg width=10 height=10><g id=a fill='rgba(255, 0, 0, .5)' style='stroke: #0f08; stroke-opacity: .5'>"
                + "<path id=b fill=blue /></g></svg>",
            out _
        );
        Assert.Contains("id=\"a\" fill=\"rgb(255, 0, 0)\" stroke=\"rgb(0, 255, 0)\"", document, StringComparison.Ordinal);
        Assert.Equal("g id=a fill-opacity=0.502 stroke-opacity=0.2665|path id=b fill-opacity=1", Parts(document));
    }

    [Fact]
    public void Gradient_stops_take_their_colours_from_the_styles()
    {
        string document = Serialized(
            "<style>:root { --accent: teal } #b { stop-color: rgb(1 2 3 / 40%); stop-opacity: .5 }</style>"
                + "<svg width=10 height=10 color=red><linearGradient><stop id=a offset=0 style='stop-color: var(--accent)' /><stop id=b />"
                + "<stop id=c stop-color=currentColor stop-opacity=.5 /><stop id=d /></linearGradient></svg>",
            out _
        );
        Assert.Equal(
            "stop id=a offset=0 stop-color=rgb(0, 128, 128) stop-opacity=1|stop id=b stop-color=rgb(1, 2, 3) stop-opacity=0.2"
                + "|stop id=c stop-color=rgb(255, 0, 0) stop-opacity=0.5|stop id=d stop-color=rgb(0, 0, 0) stop-opacity=1",
            Parts(document)
        );
    }

    // A tenth of a view of 30 by 40 is 3.5355; a quarter of a circle of 10 is 15.708 (SVG 2 §8.9 and §9.6).
    [Fact]
    public void Dashes_in_percent_and_along_a_path_length_are_written_in_user_units()
    {
        string document = Serialized(
            "<svg width=300 height=400 viewBox='0 0 30 40'><line id=a x2=9 style='stroke-dasharray: 10% 1em; font-size: 7px' />"
                + "<circle id=b r=10 pathLength=100 style='stroke-dasharray: 25 75' /><line id=c x2=9 style='stroke-dasharray: 0 0' /></svg>",
            out _
        );
        Assert.Contains("id=\"a\" x2=\"9\" fill=\"rgb(0, 0, 0)\"", document, StringComparison.Ordinal);
        Assert.Contains(" stroke-dasharray=\"3.535534,7\"", document, StringComparison.Ordinal);
        Match quarter = Regex.Match(document, "id=\"b\".*? stroke-dasharray=\"([\\d.]+),([\\d.]+)\"");
        Assert.InRange(float.Parse(quarter.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 15.69f, 15.71f);
        Assert.InRange(float.Parse(quarter.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 47.07f, 47.13f);
        Assert.EndsWith("line id=c x2=9", Parts(document), StringComparison.Ordinal);
    }
}
