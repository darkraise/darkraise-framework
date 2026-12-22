using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Positioned;

[Trait("Category", "Webview")]
public sealed class PositionedLayoutTests
{
    private static LayoutBox BoxOf(DocumentLayout layout, HtmlElement element) =>
        Boxes(layout.Root!).First(b => ReferenceEquals(b.Element, element));

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    private static string MarkerText(DocumentLayout layout, HtmlElement item)
    {
        LayoutBox box = BoxOf(layout, item);
        LayoutBox marker = box.Marker ?? box.Children.First(c => c.IsMarker);
        return marker.Children.Count > 0 ? marker.Children[0].Text : marker.Text;
    }

    [Fact]
    public void Ordered_list_markers_follow_start_value_and_reversed()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<ol start=4><li id=a>a<li id=b value=10>b<li id=c>c</ol><ol reversed><li id=d>d<li id=e>e<li id=f>f</ol>"
        );
        string[] texts = [.. "abcdef".Select(id => MarkerText(layout, document.GetElementById(id.ToString())!))];
        Assert.Equal(["4. ", "10. ", "11. ", "3. ", "2. ", "1. "], texts);
    }

    [Theory]
    [InlineData(1, "decimal-leading-zero", "01")]
    [InlineData(-3, "decimal-leading-zero", "-03")]
    [InlineData(28, "lower-alpha", "ab")]
    [InlineData(26, "upper-alpha", "Z")]
    [InlineData(0, "lower-alpha", "0")]
    [InlineData(1994, "upper-roman", "MCMXCIV")]
    [InlineData(4000, "lower-roman", "4000")]
    [InlineData(14, "lower-roman", "xiv")]
    public void Counters_format_in_their_style_and_fall_back_to_decimal(int n, string style, string expected) =>
        Assert.Equal(expected, ListMarkers.Format(n, style));

    // The absolute boxes after a block go into an anonymous block, which is not their containing block.
    [Fact]
    public void Absolute_boxes_in_an_anonymous_block_use_the_positioned_ancestor()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='position:relative;top:5px;height:300px'><div style='height:300px'></div>"
                + "<i id=a style='position:absolute;left:99px;top:74px;width:2px;height:2px'></i></div>"
        );
        Assert.Equal(new LayoutRect(99, 79, 2, 2), layout.BorderBox(document.GetElementById("a")!));
    }

    [Fact]
    public void Outside_markers_end_before_the_content_and_sit_on_the_first_baseline()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><ul style='margin:0;padding-left:40px'><li id=u>item</li></ul>"
                + "<ol style='margin:0;padding-left:40px'><li id=o>item</li></ol>"
        );
        LayoutBox bullet = BoxOf(layout, document.GetElementById("u")!).Marker!;
        LayoutBox number = BoxOf(layout, document.GetElementById("o")!).Marker!;
        // Chrome: a symbol starts 16 px before the content at 16 px (two thirds of the 13 px ascent, 7 and 1 px), and
        // is 6 px wide; a number's text ends where the content starts.
        Assert.Equal(-16, bullet.X);
        Assert.Equal(6, bullet.Width);
        Assert.Equal(-48, number.X);
        Assert.Equal(48, number.Width);
        Assert.Equal(BoxOf(layout, document.GetElementById("o")!).Lines![0].Baseline, number.Y + number.Baseline);
    }

    [Fact]
    public void An_unknown_counter_style_counts_in_decimal_and_is_reported()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<ol style='list-style-type: armenian'><li id=a>a<li id=b>b</ol>"
        );
        Assert.Equal("2. ", MarkerText(layout, document.GetElementById("b")!));
        LayoutIssue issue = Assert.Single(layout.Issues);
        Assert.Equal("ListStyle armenian 2", $"{issue.Kind} {issue.Subject} {issue.Count}");
    }

    [Fact]
    public void A_canvas_shows_its_fallback_and_an_audio_without_controls_has_no_box()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<p><canvas id=c width=100 height=50><span id=f>fallback</span></canvas><audio id=a src=x.ogg></audio>"
        );
        Assert.Equal(BoxKind.Inline.ToString(), BoxOf(layout, document.GetElementById("c")!).Kind.ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("f")!));
        Assert.Null(layout.BorderBox(document.GetElementById("a")!));
    }

    [Fact]
    public void An_absolute_box_in_a_relative_inline_takes_its_padding_box_and_a_fixed_one_the_viewport()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='position:relative;margin-left:100px;padding-top:50px'>"
                + "abcd <span id=s style='position:relative;padding:4px'>span<b id=a style='position:absolute;left:0;top:0'>x</b></span>"
                + "<i id=f style='position:fixed;right:10px;bottom:20px;width:30px;height:40px'></i></div>",
            width: 800,
            height: 600
        );
        LayoutRect span = layout.BorderBox(document.GetElementById("s")!)!.Value;
        LayoutRect absolute = layout.BorderBox(document.GetElementById("a")!)!.Value;
        Assert.Equal(span.X, absolute.X);
        Assert.Equal(span.Y, absolute.Y);
        Assert.Equal(new LayoutRect(760, 540, 30, 40), layout.BorderBox(document.GetElementById("f")!));
    }

    // Chrome's sizes: a definite height gives the width through the ratio, whatever sizing keyword the width names.
    [Theory]
    [InlineData("left:0;height:100px", 200, 100)]
    [InlineData("left:0;top:50px;bottom:50px", 400, 200)]
    [InlineData("inset:0", 600, 300)]
    [InlineData("left:0;top:0", 40, 20)]
    public void A_keyword_width_gives_way_to_an_aspect_ratio(string style, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div style='position:relative;width:400px;height:300px'>"
                + $"<div id=a style='position:absolute;aspect-ratio:2;width:fit-content;{style}'>"
                + "<i style='display:block;width:40px;height:10px'></i></div></div>"
        );
        Assert.Equal((width, height), Size(layout.BorderBox(document.GetElementById("a")!)!.Value));
    }

    [Fact]
    public void An_image_without_a_known_size_is_an_empty_box_unless_css_sizes_it()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<p><img id=a src=missing.png><img id=b width=100 height=50><img id=c style='width:40px'>"
        );
        Assert.Equal((0f, 0f), Size(layout.BorderBox(document.GetElementById("a")!)!.Value));
        Assert.Equal((100f, 50f), Size(layout.BorderBox(document.GetElementById("b")!)!.Value));
        Assert.Equal((40f, 0f), Size(layout.BorderBox(document.GetElementById("c")!)!.Value));
    }

    // A field stretches between its insets as a box does, on each axis that has both.
    [Theory]
    [InlineData("<input id=x style='position:absolute;inset:10px'>", 280, 80)]
    [InlineData("<textarea id=x style='position:absolute;inset:10px'></textarea>", 280, 80)]
    [InlineData("<select id=x style='position:absolute;inset:10px'></select>", 280, 80)]
    [InlineData("<input id=x style='position:absolute;left:0;right:20px;top:0'>", 280, 20)]
    [InlineData("<input id=x type=checkbox style='position:absolute;inset:0;margin:0'>", 300, 100)]
    public void A_field_stretches_between_its_insets(string field, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<div style='position:relative;width:300px;height:100px'>{field}</div>"
        );
        Assert.Equal((width, height), Size(layout.BorderBox(document.GetElementById("x")!)!.Value));
    }

    // Chrome's static position of a block-level box: its line's top when it is the first thing there, else the next line's.
    [Theory]
    [InlineData("<div id=x style='position:absolute'>q</div>text", 0)]
    [InlineData("<b><div id=x style='position:absolute'>q</div>text</b>", 0)]
    [InlineData("a<div id=x style='position:absolute'>q</div>text", 16)]
    public void An_absolute_box_that_starts_a_line_stays_on_it(string content, float top)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load($"<body style='margin:0'><div>{content}</div>");
        Assert.Equal(top, layout.BorderBox(document.GetElementById("x")!)!.Value.Y);
    }

    private static (float, float) Size(LayoutRect rect) => (rect.Width, rect.Height);
}
