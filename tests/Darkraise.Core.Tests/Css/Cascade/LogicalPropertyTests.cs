using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

// Which side a logical property is, and what wins where a physical one sets the same: Chrome 150's computed values.
[Trait("Category", "Webview")]
public sealed class LogicalPropertyTests
{
    private static string Values(string html, params string[] properties)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        ComputedStyle style = new StyleEngine(document).GetComputedStyle(document.GetElementById("x")!);
        return string.Join(' ', properties.Select(style.GetPropertyValue));
    }

    private static string Margins(string html) => Values(html, "margin-left", "margin-right");

    [Fact]
    public void Each_is_a_side_of_the_elements_flow()
    {
        (string Logical, string LeftToRight, string RightToLeft)[] sides =
        [
            ("block-start", "top", "top"),
            ("block-end", "bottom", "bottom"),
            ("inline-start", "left", "right"),
            ("inline-end", "right", "left"),
        ];
        (string, string, string)[] others =
        [
            ("inline-size", "width", "width"),
            ("block-size", "height", "height"),
            ("min-inline-size", "min-width", "min-width"),
            ("min-block-size", "min-height", "min-height"),
            ("max-inline-size", "max-width", "max-width"),
            ("max-block-size", "max-height", "max-height"),
            ("border-start-start-radius", "border-top-left-radius", "border-top-right-radius"),
            ("border-start-end-radius", "border-top-right-radius", "border-top-left-radius"),
            ("border-end-start-radius", "border-bottom-left-radius", "border-bottom-right-radius"),
            ("border-end-end-radius", "border-bottom-right-radius", "border-bottom-left-radius"),
        ];
        (string, string, string)[] all =
        [
            .. others,
            .. new[]
            {
                "margin-{0}",
                "padding-{0}",
                "scroll-margin-{0}",
                "scroll-padding-{0}",
                "border-{0}-width",
                "border-{0}-style",
                "border-{0}-color",
            }.SelectMany(pattern =>
                sides.Select(side =>
                    (
                        pattern.Replace("{0}", side.Logical),
                        pattern.Replace("{0}", side.LeftToRight),
                        pattern.Replace("{0}", side.RightToLeft)
                    )
                )
            ),
            .. sides.Select(side => ("inset-" + side.Logical, side.LeftToRight, side.RightToLeft)),
        ];

        Assert.Equal(42, all.Length);
        Assert.Equal(
            all.Length,
            CssProperties.Names.Select(name => CssProperties.Find(name)!).Distinct().Count(p => p.IsLogical)
        );
        foreach ((string logical, string leftToRight, string rightToLeft) in all)
        {
            CssProperty property = CssProperties.Find(logical)!;
            Assert.Same(CssProperties.Find(leftToRight), property.In(default));
            Assert.Same(CssProperties.Find(rightToLeft), property.In(StyleFlow.RightToLeft));
            Assert.NotNull(property.Group);
            Assert.All([leftToRight, rightToLeft], name => Assert.Equal(property.Group, CssProperties.Find(name)!.Group));
            Assert.DoesNotContain(property, CssProperties.Longhands);
        }
    }

    [Theory]
    [InlineData("margin-inline-start:1px;margin-left:2px;margin-right:3px", "2px 3px", "2px 3px")]
    [InlineData("margin-left:2px;margin-right:3px;margin-inline-start:1px", "1px 3px", "2px 1px")]
    [InlineData("margin-inline-start:1px !important;margin-left:2px;margin-right:3px", "1px 3px", "2px 1px")]
    [InlineData("margin-left:2px !important;margin-right:3px !important;margin-inline:1px", "2px 3px", "2px 3px")]
    [InlineData("--a:7px;margin:4px;margin-inline-start:var(--a)", "7px 4px", "4px 7px")]
    [InlineData("--a:7px 8px;margin-inline:var(--a);margin-left:4px", "4px 8px", "4px 7px")]
    [InlineData("margin-inline-start:var(--none);margin-left:2px", "2px 0px", "2px 0px")]
    [InlineData("margin-left:2px;margin-inline-start:var(--none)", "0px 0px", "2px 0px")]
    [InlineData("margin:5px;margin-inline-end:initial", "5px 0px", "0px 5px")]
    [InlineData("margin-inline:1px 2px;all:unset", "0px 0px", "0px 0px")]
    [InlineData("direction:rtl;margin-inline-start:1px", "0px 1px", "0px 1px")]
    [InlineData("margin-inline-start:1px;direction:ltr !important;direction:rtl", "1px 0px", "1px 0px")]
    [InlineData("--d:rtl;margin-inline-start:1px;direction:var(--d)", "0px 1px", "0px 1px")]
    [InlineData("--d:sideways;margin-inline-start:1px;direction:var(--d)", "1px 0px", "0px 1px")]
    [InlineData("margin-inline-start:1px;direction:initial", "1px 0px", "1px 0px")]
    public void The_later_declaration_of_a_side_wins(string declarations, string leftToRight, string rightToLeft)
    {
        // The direction is inherited, not a hint, so that declarations of the direction itself can be seen.
        Assert.Equal(leftToRight, Margins($"<div><i id=x style='{declarations}'></i></div>"));
        Assert.Equal(rightToLeft, Margins($"<div dir=rtl><i id=x style='{declarations}'></i></div>"));
    }

    private const string Layers = """
        @layer a, b;
        @layer a { .l1 { margin-inline-start: 10px; margin-left: 11px; margin-right: 12px } }
        @layer b {
            .l1 { margin-inline-start: revert-layer }
            .l2 { margin-left: 5px; margin-right: 6px; margin-inline-start: 9px }
        }
        .l2 { margin-inline-end: revert-layer }
        dd.l3 { margin-left: 7px; margin-right: 8px; margin-inline-start: revert }
        p.l4 { margin-inline-start: 30px }
        @layer a { p.l4 { margin-left: 40px !important } }
        """;

    [Theory]
    [InlineData("p", "l1", "11px 12px", "11px 12px")]
    [InlineData("p", "l2", "9px 6px", "5px 9px")]
    [InlineData("dd", "l3", "40px 8px", "7px 40px")]
    [InlineData("p", "l4", "40px 0px", "40px 30px")]
    public void Layers_and_revert_go_by_the_side(string tag, string cls, string leftToRight, string rightToLeft)
    {
        Assert.Equal(leftToRight, Margins($"<style>{Layers}</style><{tag} id=x class={cls} dir=ltr></{tag}>"));
        Assert.Equal(rightToLeft, Margins($"<style>{Layers}</style><{tag} id=x class={cls} dir=rtl></{tag}>"));
    }

    [Fact]
    public void An_inherited_value_is_that_of_the_parents_same_physical_side()
    {
        const string Child =
            "<p id=x {0} style='margin-inline-start: inherit; padding-inline-start: inherit; position: absolute; "
            + "inset-inline-start: inherit'></p></div>";
        const string Parent =
            "<div {0} style='margin: 0 20px 0 10px; padding: 0 4px 0 3px; position: absolute; left: 7px; right: 8px'>";
        string[] sides = ["margin-left", "margin-right", "padding-left", "padding-right", "left", "right"];

        Assert.Equal(
            "0px 20px 0px 4px auto 8px",
            Values(
                string.Format(CultureInfo.InvariantCulture, Parent, "")
                    + string.Format(CultureInfo.InvariantCulture, Child, "dir=rtl"),
                sides
            )
        );
        Assert.Equal(
            "10px 0px 3px 0px 7px auto",
            Values(
                string.Format(CultureInfo.InvariantCulture, Parent, "dir=rtl")
                    + string.Format(CultureInfo.InvariantCulture, Child, "dir=ltr"),
                sides
            )
        );
    }

    [Fact]
    public void A_logical_name_reads_the_side_it_is()
    {
        Assert.Equal(
            "3px 0px 3px rtl 6px",
            Values(
                "<p id=x dir=rtl style='margin-right: 3px; border-start-start-radius: 6px'></p>",
                "margin-inline-start",
                "margin-inline-end",
                "-webkit-margin-start",
                "direction",
                "border-top-right-radius"
            )
        );
    }

    [Theory]
    [InlineData("<dl dir=rtl><dd id=x>", "0px 40px 0px 0px")]
    [InlineData("<ul dir=rtl id=x>", "0px 0px 0px 40px")]
    [InlineData("<input id=x type=date dir=rtl>", "0px 0px 0px 1px")]
    [InlineData("<input id=x type=date>", "0px 0px 1px 0px")]
    [InlineData("<input id=x type=checkbox dir=rtl>", "4px 3px 0px 0px")]
    public void The_user_agents_sides_are_chromes(string html, string expected) =>
        Assert.Equal(expected, Values(html, "margin-left", "margin-right", "padding-left", "padding-right"));

    [Theory]
    [InlineData("from{margin-inline-start:0}to{margin-inline-start:100px}", "100px 0px", "0px 100px")]
    [InlineData("to{margin-inline-start:20px;margin-left:60px}", "60px 0px", "60px 20px")]
    [InlineData("to{margin-left:60px;margin-inline-start:20px}", "20px 0px", "60px 20px")]
    public void The_last_keyframe_sets_the_side_too(string frames, string leftToRight, string rightToLeft)
    {
        string css = $"<style>@keyframes k {{ {frames} }} #x {{ animation: k 1s forwards }}</style>";
        Assert.Equal(leftToRight, Margins(css + "<p id=x></p>"));
        Assert.Equal(rightToLeft, Margins(css + "<p id=x dir=rtl></p>"));
    }

    [Theory]
    [InlineData("start", "left", "right")]
    [InlineData("end", "right", "left")]
    [InlineData("left", "left", "left")]
    [InlineData("center", "center", "center")]
    [InlineData("-webkit-center", "-webkit-center", "-webkit-center")]
    public void Match_parent_takes_the_side_the_parent_shows(string align, string leftToRight, string rightToLeft)
    {
        foreach (string value in (ReadOnlySpan<string>)["match-parent", "-webkit-match-parent"])
        {
            string Of(string around, string own) =>
                Values(
                    $"<div dir={around} style='text-align: {align}'><p id=x dir={own} style='text-align: {value}'></p>",
                    "text-align"
                );
            Assert.Equal(leftToRight, Of("ltr", "rtl"));
            Assert.Equal(rightToLeft, Of("rtl", "ltr"));
        }
        Assert.Equal("start", Values("<html id=x dir=rtl style='text-align: match-parent'>", "text-align"));
    }

    [Fact]
    public void A_page_that_turns_every_element_costs_about_twice_the_cascade()
    {
        long Steps(string attribute)
        {
            string row = $"<div {attribute}><p>a</p></div>";
            HtmlDocument document = HtmlDocument.Parse(
                "<style>div { margin-inline-start: 1px; color: red } p { padding-inline-end: 2px }</style>"
                    + string.Concat(Enumerable.Repeat(row, 20_000))
            );
            var counter = new Counter();
            var engine = new StyleEngine(document);
            engine.Context.Meter = counter;
            engine.GetComputedStyle(document.DocumentElement!);
            return counter.Steps;
        }

        long plain = Steps("style='direction:ltr'");
        long turned = Steps("style='direction:rtl'");
        Assert.InRange(turned, plain + 20_000 * 16, 2 * plain + plain / 10);
        Assert.InRange(Steps("dir=rtl"), 1, plain);
    }

    internal sealed class Counter : ISelectorMeter
    {
        internal long Steps { get; private set; }

        public void Step(int count) => Steps += count;

        public void Allocate(long bytes) { }
    }
}
