using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

/// <summary><c>writing-mode</c> and <c>text-orientation</c>, and the sides they give the logical properties, as Chrome 150 has them.</summary>
[Trait("Category", "Webview")]
public sealed class VerticalStyleTests
{
    private static ComputedStyle Of(string html, string id = "x")
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        using var engine = new StyleEngine(document, new CssMedia());
        return engine.GetComputedStyle(document.GetElementById(id)!);
    }

    [Theory]
    [InlineData("writing-mode: vertical-rl", "vertical-rl mixed")]
    [InlineData("writing-mode: vertical-lr", "vertical-lr mixed")]
    [InlineData("writing-mode: tb", "vertical-rl mixed")]
    [InlineData("writing-mode: tb-rl", "vertical-rl mixed")]
    [InlineData("writing-mode: vertical-rl; writing-mode: lr", "horizontal-tb mixed")]
    [InlineData("writing-mode: vertical-rl; writing-mode: rl-tb", "horizontal-tb mixed")]
    [InlineData("writing-mode: vertical-rl; writing-mode: tb-lr", "vertical-rl mixed")]
    [InlineData("-webkit-writing-mode: vertical-rl", "vertical-rl mixed")]
    [InlineData("-epub-writing-mode: vertical-lr", "vertical-lr mixed")]
    [InlineData("-epub-writing-mode: tb-rl", "horizontal-tb mixed")]
    [InlineData("-ms-writing-mode: vertical-rl", "horizontal-tb mixed")]
    [InlineData("text-orientation: upright", "horizontal-tb upright")]
    [InlineData("text-orientation: sideways-right", "horizontal-tb sideways")]
    [InlineData("text-orientation: upright; text-orientation: vertical-right", "horizontal-tb upright")]
    [InlineData("text-orientation: upright; -epub-text-orientation: vertical-right", "horizontal-tb mixed")]
    [InlineData("text-orientation: upright; -webkit-text-orientation: mixed", "horizontal-tb upright")]
    [InlineData("writing-mode: vertical-rl; text-orientation: upright; all: initial", "horizontal-tb mixed")]
    public void Values_are_read_by_all_their_names(string style, string expected)
    {
        ComputedStyle computed = Of($"<p id=x style='{style}'>");

        Assert.Equal(expected, $"{computed.GetPropertyValue("writing-mode")} {computed.GetPropertyValue("text-orientation")}");
    }

    // In the order of the sides: top, right, bottom, left; then width and height.
    [Theory]
    [InlineData("vertical-rl", "ltr", "1px 3px 2px 4px 60px 50px")]
    [InlineData("vertical-rl", "rtl", "2px 3px 1px 4px 60px 50px")]
    [InlineData("vertical-lr", "ltr", "1px 4px 2px 3px 60px 50px")]
    [InlineData("vertical-lr", "rtl", "2px 4px 1px 3px 60px 50px")]
    public void Logical_sides_follow_the_mode_and_the_direction(string mode, string direction, string expected)
    {
        foreach (string orientation in new[] { "mixed", "upright" })
        {
            ComputedStyle style = Of(
                $"<p id=x style='margin-inline: 1px 2px; margin-block: 3px 4px; inline-size: 50px; block-size: 60px;"
                    + $" writing-mode: {mode}; direction: {direction}; text-orientation: {orientation}'>"
            );

            Assert.Equal(
                expected,
                string.Join(
                    ' ',
                    new[] { "margin-top", "margin-right", "margin-bottom", "margin-left", "width", "height" }.Select(
                        style.GetPropertyValue
                    )
                )
            );
        }
    }

    [Theory]
    [InlineData("vertical-rl", "ltr", "start-start", "top-right")]
    [InlineData("vertical-rl", "ltr", "end-end", "bottom-left")]
    [InlineData("vertical-rl", "rtl", "start-start", "bottom-right")]
    [InlineData("vertical-rl", "rtl", "end-start", "bottom-left")]
    [InlineData("vertical-lr", "ltr", "start-end", "bottom-left")]
    [InlineData("vertical-lr", "rtl", "start-start", "bottom-left")]
    public void Logical_corners_follow_them_too(string mode, string direction, string corner, string expected)
    {
        ComputedStyle style = Of($"<p id=x style='border-{corner}-radius: 7px; writing-mode: {mode}; direction: {direction}'>");

        foreach (string physical in new[] { "top-left", "top-right", "bottom-right", "bottom-left" })
            Assert.Equal(physical == expected ? "7px" : "0px", style.GetPropertyValue($"border-{physical}-radius"));
    }

    [Theory]
    [InlineData("<span id=x>", "inline")]
    [InlineData("<span id=x style='writing-mode: horizontal-tb'>", "inline-block")]
    [InlineData("<span id=x style='writing-mode: vertical-lr'>", "inline-block")]
    [InlineData("<b><span id=x style='writing-mode: vertical-rl'>", "inline")]
    [InlineData("<b style='display: contents; writing-mode: horizontal-tb'><span id=x>", "inline-block")]
    [InlineData(
        "<b style='display: contents; writing-mode: horizontal-tb'><span id=x style='writing-mode: vertical-rl'>",
        "inline"
    )]
    public void An_inline_element_of_another_mode_is_an_inline_block(string content, string expected) =>
        Assert.Equal(expected, Of($"<p style='writing-mode: vertical-rl'>{content}").GetPropertyValue("display"));

    // What is in such a box agrees with it, so that its logical sides are those it is laid out with.
    [Theory]
    [InlineData("flex")]
    [InlineData("inline-grid")]
    [InlineData("table")]
    public void Boxes_that_are_laid_out_horizontally_compute_to_it_with_what_they_hold(string display)
    {
        string html =
            $"<div style='writing-mode: vertical-rl'><div id=x style='display: {display}; margin-inline-start: 3px'>"
            + "<p id=y style='margin-block-start: 5px'>";

        Assert.Equal(("horizontal-tb", "3px"), Values(Of(html), "margin-left"));
        Assert.Equal(("horizontal-tb", "5px"), Values(Of(html, "y"), "margin-top"));
        Assert.True(Of(html).KeptHorizontal);
        Assert.False(Of(html, "y").KeptHorizontal);

        static (string, string) Values(ComputedStyle style, string side) =>
            (style.GetPropertyValue("writing-mode"), style.GetPropertyValue(side));
    }

    // No computed value says so, but the report of the next layout does.
    [Fact]
    public void A_mode_that_is_not_applied_asks_for_a_layout()
    {
        HtmlDocument document = HtmlDocument.Parse("<div id=x style='display: flex'>a</div>");
        using var engine = new StyleEngine(document, new CssMedia());
        engine.Update();
        int layouts = engine.Versions.Layout;

        document.GetElementById("x")!.SetAttribute("style", "display: flex; writing-mode: vertical-rl");
        engine.Update();

        Assert.Equal(layouts + 1, engine.Versions.Layout);
    }

    [Fact]
    public void A_cell_has_a_mode_of_its_own() =>
        Assert.Equal(
            "vertical-rl",
            Of("<table><tr><td id=x style='writing-mode: vertical-rl'>").GetPropertyValue("writing-mode")
        );

    [Fact]
    public void A_frame_has_the_sides_of_the_page_that_are_its_own()
    {
        ComputedStyle style = Of(
            "<p id=x style='margin: 1px 2px 3px 4px; width: 5px; height: 6px; min-width: 7px; aspect-ratio: auto 8 / 9; overflow: hidden scroll'>"
        );

        Assert.Equal("2px 3px 4px 1px 6px 5px 7px auto 9 / 8 scroll hidden", Describe(style.In(FrameTop.Right)));
        Assert.Equal("4px 3px 2px 1px 6px 5px 7px auto 9 / 8 scroll hidden", Describe(style.In(FrameTop.Left)));
        Assert.Same(style, style.In(FrameTop.Right).Physical);
        Assert.Same(style.In(FrameTop.Left), style.In(FrameTop.Right).In(FrameTop.Left));

        static string Describe(ComputedStyle style) =>
            string.Join(
                ' ',
                new[] { "margin-top", "margin-right", "margin-bottom", "margin-left", "width", "height", "min-height" }
                    .Concat(["aspect-ratio", "overflow-x", "overflow-y"])
                    .Select(style.GetPropertyValue)
            );
    }

    [Fact]
    public void A_host_without_vertical_text_has_every_style_horizontal()
    {
        HtmlDocument document = HtmlDocument.Parse("<p id=x style='writing-mode: vertical-rl; margin-block-start: 5px'>");
        using var engine = new StyleEngine(document, new CssMedia());
        HtmlElement element = document.GetElementById("x")!;
        Assert.Equal("5px", engine.GetComputedStyle(element).GetPropertyValue("margin-right"));

        engine.AllowsVertical = false;

        ComputedStyle style = engine.GetComputedStyle(element);
        Assert.Equal(("horizontal-tb", "5px"), (style.GetPropertyValue("writing-mode"), style.GetPropertyValue("margin-top")));
        Assert.True(engine.UsesVertical);
    }

    [Theory]
    [InlineData("margin-inline-start: 1px")]
    [InlineData("writing-mode: horizontal-tb")]
    public void A_horizontal_page_has_no_flow_of_its_own(string style)
    {
        HtmlDocument document = HtmlDocument.Parse($"<p style='{style}'>");
        using var engine = new StyleEngine(document, new CssMedia());
        engine.Update();

        Assert.False(engine.HasFlow);
        Assert.False(engine.UsesVertical);
    }
}
