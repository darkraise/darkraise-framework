using System.Text.RegularExpressions;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Images;

// Where and in which colour Chrome 159 draws each of these was read from its pixels.
public sealed partial class InlineSvgTests
{
    private const string Sprite =
        "<style>.f { fill: blue } .icon { fill: none; stroke: currentColor }</style><svg width=0 height=0>"
        + "<linearGradient id=g><stop stop-color='#0a0' /></linearGradient><clipPath id=c><rect width=5 height=20 /></clipPath>"
        + "<symbol id=s viewBox='0 0 10 10'><path d='M0 0h10v10h-10z' /></symbol>"
        + "<symbol id=cc viewBox='0 0 10 10' fill=currentColor><path d='M0 0h10v10h-10z' /></symbol>"
        + "<symbol id=nv width=10 height=10><path d='M0 0h30v30h-30z' /></symbol>"
        + "<symbol id=hs width=10 height=10 style='display: none'><path d='M0 0h30v30h-30z' /></symbol>"
        + "<g id=dn display=none><rect width=20 height=20 /></g><rect id=r width=20 height=20 class=f />"
        + "<rect id=gr width=20 height=20 fill='url(#g)' /><rect id=cl width=20 height=20 clip-path='url(#c)' />"
        + "<svg id=sv width=10 height=10 x=3><rect width=30 height=30 /></svg>"
        + "<g id=loop><rect width=20 height=20 /><use href='#loop' /></g></svg>";

    [Theory]
    [InlineData("<use href='#s' x=5 y=5 width=10 height=20 fill=red />", "g|g translate(5 5)|svg 10x20 0 0 10 10 red|path red")]
    [InlineData("<use href='#s' fill=red />", "g|svg 40x40 0 0 10 10 red|path red")]
    [InlineData("<use href='#cc' style='color: red' width=20 height=20 />", "g|svg 20x20 0 0 10 10 red|path red")]
    [InlineData("<use href='#nv' fill=red />", "g|svg 10x10 red|path red")]
    [InlineData("<use href='#nv' fill=red width=20 height=20 />", "g|svg 20x20 red|path red")]
    [InlineData("<use href='#sv' x=5 fill=red />", "g|g translate(5 0)|svg 3, 10x10 red|rect 30x30 red")]
    [InlineData("<use href='#sv' width=20 fill=red />", "g|svg 3, 20x10 red|rect 30x30 red")]
    [InlineData("<use href='#r' fill=red />", "g|rect 20x20 blue")]
    [InlineData("<use xlink:href='#r' />", "g|rect 20x20 blue")]
    [InlineData("<use href='#dn' fill=red />", "g|g none|rect 20x20 red")]
    [InlineData("<use href='#hs' fill=red />", "g|svg 10x10 red none|path red")]
    [InlineData("<use href='#loop' fill=red />", "g|g|rect 20x20 red")]
    [InlineData("<use href='#zz' fill=red />", "")]
    [InlineData("<use href='#r' visibility=hidden />", "g hidden|rect 20x20 blue hidden")]
    [InlineData("<g fill=red><use href='#s' /></g>", "g|g|svg 40x40 0 0 10 10 red|path red")]
    public void A_use_element_draws_what_it_names_in_another_svg(string use, string expected)
    {
        string document = Document(Sprite, use);

        Assert.DoesNotContain("<use", document, StringComparison.Ordinal);
        string[] shapes =
        [
            .. Regex
                .Matches(document, "<(\\w+)([^>]*)>")
                .Skip(1)
                .Select(match => $"{match.Groups[1].Value} {Told(match.Groups[1].Value, match.Groups[2].Value)}".Trim()),
        ];
        Assert.Equal(expected, string.Join('|', shapes));

        static string Told(string name, string tag)
        {
            string Of(string attribute) => Regex.Match(tag, $" {attribute}=\"([^\"]*)\"").Groups[1].Value;
            string size = Of("width") is { Length: > 0 } width ? $"{width}x{Of("height")}" : "";
            string x = Of("x") is { Length: > 0 } left ? $"{left}," : "";
            // A group paints nothing itself.
            string fill =
                name == "g"
                    ? ""
                    : Of("fill") switch
                    {
                        "rgb(255, 0, 0)" => "red",
                        "rgb(0, 0, 255)" => "blue",
                        _ => "",
                    };
            string hidden = Of("visibility") == "hidden" ? "hidden" : "";
            string transform = Of("transform");
            string display = Of("display");
            return string.Join(
                ' ',
                new[] { x, size, transform, Of("viewBox"), fill, display, hidden }.Where(part => part.Length > 0)
            );
        }
    }

    [Fact]
    public void A_copy_inherits_the_strokes_of_its_use_element()
    {
        string document = Document(
            Sprite,
            "<use class=icon href='#s' style='color: red; stroke-width: 3; stroke-linecap: round' />"
        );

        string path = Regex.Match(document, "<path[^>]*>").Value;
        Assert.Contains("fill=\"none\" stroke=\"rgb(255, 0, 0)\" stroke-width=\"3px\"", path, StringComparison.Ordinal);
        Assert.Contains("stroke-linecap=\"round\"", document, StringComparison.Ordinal);
    }

    // Read from Chrome 159's pixels: rules match a copy where the original stands, and it inherits where the use element does.
    [Theory]
    [InlineData("<rect id=x style='fill: inherit' />", "fill=red", "rgb(255, 0, 0)")]
    [InlineData("<rect id=x fill='var(--c)' />", "style='--c: blue'", "rgb(0, 0, 255)")]
    [InlineData("<rect id=x fill='var(--c, lime)' />", "", "rgb(0, 255, 0)")]
    [InlineData("<g id=x color=red><rect fill=currentColor /></g>", "color=blue", "rgb(255, 0, 0)")]
    public void A_copy_takes_values_from_where_it_is_drawn(string original, string use, string fill)
    {
        string document = Document($"<svg width=0 height=0>{original}</svg>", $"<use href='#x' {use} />");
        Assert.Equal(fill, Regex.Match(document, "<rect[^>]* fill=\"([^\"]*)\"").Groups[1].Value);
    }

    [Fact]
    public void A_copied_text_is_set_in_the_font_and_place_of_its_use_element()
    {
        string document = Document(
            "<svg width=0 height=0 style='font: 20px box'><text id=x x=100 y=50>ab<tspan>c</tspan></text></svg>",
            "<use href='#x' style='font: 30px box; text-anchor: middle; letter-spacing: 5px' />"
        );
        Assert.Equal("47.5,26 82.5,26 117.5,26", Letters(document));
    }

    // Chrome's clip paths take a shape or a text that a use element names, and no group.
    [Theory]
    [InlineData("<use href='#x' x=5 transform='scale(2)' />", "rect matrix(2 0 0 2 30 10)")]
    [InlineData("<use href='#x' /><use href='#x' display=none />", "rect translate(10 5)")]
    [InlineData("<use href='#y' />", "")]
    [InlineData(
        "<text transform='translate(20 0)'>a<tspan>b</tspan></text>",
        "path matrix(1 0 0 1 20 0)|path matrix(1 0 0 1 20 0)"
    )]
    public void A_clip_path_holds_the_bare_shapes(string content, string expected)
    {
        string document = Document(
            "",
            "<defs><rect id=x width=30 height=30 transform='translate(10 5)' /><g id=y><rect /></g>"
                + $"<clipPath id=k>{content}</clipPath></defs><rect clip-path='url(#k)' />"
        );
        string clip = Regex.Match(document, "<clipPath[^>]*>(.*)</clipPath>").Groups[1].Value;
        Assert.Equal(
            expected,
            string.Join(
                '|',
                Regex
                    .Matches(clip, "<(\\w+)([^>]*)>")
                    .Select(match =>
                        match.Groups[1].Value + " " + Regex.Match(match.Groups[2].Value, " transform=\"([^\"]*)").Groups[1].Value
                    )
            )
        );
    }

    [Theory]
    [InlineData("<use href='#gr' />", "linearGradient id=\"g\"")]
    [InlineData("<rect width=20 height=20 fill='url(#g)' />", "linearGradient id=\"g\"")]
    [InlineData("<use href='#cl' />", "clipPath id=\"c\"")]
    [InlineData("<rect width=20 height=20 clip-path='url(#c)' />", "clipPath id=\"c\"")]
    public void A_gradient_or_clip_path_of_another_svg_comes_with_the_drawing(string drawing, string definition)
    {
        Assert.Matches($"<defs><{definition}[^>]*>.*</defs></svg>$", Document(Sprite, drawing));
        // Chrome paints nothing with one in an svg that is not displayed.
        Assert.DoesNotContain(
            definition,
            Document(Sprite.Replace("<svg width=0", "<svg style='display: none' width=0", StringComparison.Ordinal), drawing),
            StringComparison.Ordinal
        );
    }

    // The ids of a shadow tree are its own.
    [Theory]
    [InlineData("<use href='#p' />", "width=\"7\"")]
    [InlineData("<use href='#page' />", null)]
    [InlineData("<rect width=9 height=9 fill='url(#p2)' />", "<linearGradient")]
    public void A_drawing_in_a_shadow_tree_names_what_is_in_the_tree(string drawing, string? expected)
    {
        string document = Document(
            "<svg width=0 height=0><rect id=p width=5 height=5 /><rect id=page width=5 height=5 /></svg>"
                + "<div><template shadowrootmode=closed><svg width=0 height=0><rect id=p width=7 height=7 />"
                + "<linearGradient id=p2><stop stop-color=red /></linearGradient></svg>",
            drawing,
            "</template></div>"
        );
        Assert.DoesNotContain("width=\"5\"", document, StringComparison.Ordinal);
        if (expected is not null)
            Assert.Contains(expected, document, StringComparison.Ordinal);
    }

    [Fact]
    public void Copies_of_copies_end_at_a_number_of_elements()
    {
        string bomb = "<svg width=0 height=0><rect id=u0 width=1 height=1 />";
        for (int i = 1; i <= 30; i++)
            bomb += $"<g id=u{i}><use href='#u{i - 1}' /><use href='#u{i - 1}' /></g>";
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            "<svg width=40 height=40><use href='#u30' /></svg>" + bomb + "</svg>",
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            Assert.InRange(rasterizer.Calls.Sum(call => Regex.Count(call.Item1, "<rect")), 1_000, 100_000);
            Assert.Contains(page.Report.Items, item => item.Message.Contains("draw too much", StringComparison.Ordinal));
        }
    }

    // One large symbol that every svg of a page copies.
    [Fact]
    public void The_copies_of_all_svgs_of_a_page_share_one_limit()
    {
        string sprite =
            "<svg width=0 height=0><g id=big>"
            + string.Concat(Enumerable.Repeat("<rect width=1 height=1 />", 5_000))
            + "</g></svg>";
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load(
            sprite + string.Concat(Enumerable.Repeat("<svg width=4 height=4><use href='#big' /></svg>", 40)),
            rasterizer
        );
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            // Those of the symbol's own svg are no copies.
            Assert.InRange(rasterizer.Calls.Sum(call => Regex.Count(call.Item1, "<rect")), 55_000, 105_000);
            Assert.Contains(page.Report.Items, item => item.Message.Contains("draw too much", StringComparison.Ordinal));
        }
    }

    // The document drawn for an svg of 40 by 40 pixels after what a page starts with.
    private static string Document(string before, string drawing, string after = "")
    {
        var rasterizer = new RecordingRasterizer();
        (WebPage page, ManualWebHost host) = Load($"{before}<svg width=40 height=40>{drawing}</svg>{after}", rasterizer);
        using (page)
        {
            page.Update();
            host.RunUntilIdle();
            return Assert.Single(rasterizer.Calls, call => call.Item2.Width == 40).Item1;
        }
    }
}
