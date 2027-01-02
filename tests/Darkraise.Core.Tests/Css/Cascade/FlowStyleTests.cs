using Darkraise.Css;
using Darkraise.Css.Values;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Css.Cascade;

/// <summary>direction, unicode-bidi and the dir attribute, up to the flow of a computed style.</summary>
[Trait("Category", "Webview")]
public sealed class FlowStyleTests
{
    private static (HtmlDocument Document, StyleEngine Engine) Load(string html)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        return (document, new StyleEngine(document));
    }

    private static string Of(StyleEngine engine, HtmlDocument document, string id)
    {
        ComputedStyle style = engine.GetComputedStyle(document.GetElementById(id)!);
        Assert.Equal(style.GetPropertyValue("direction") == "rtl", style.Flow.IsRightToLeft);
        return $"{style.GetPropertyValue("direction")} {style.GetPropertyValue("unicode-bidi")}";
    }

    [Theory]
    [InlineData("direction", "rtl", "rtl")]
    [InlineData("direction", "LTR", "ltr")]
    [InlineData("direction", "auto", null)]
    [InlineData("direction", "rtl rtl", null)]
    [InlineData("unicode-bidi", "plaintext", "plaintext")]
    [InlineData("unicode-bidi", "bidi-override", "bidi-override")]
    [InlineData("unicode-bidi", "-webkit-isolate-override", "isolate-override")]
    [InlineData("unicode-bidi", "-webkit-embed", null)]
    public void The_values_parse(string property, string value, string? expected)
    {
        CssParsedDeclaration parsed = CssDeclarationParser.Parse(property, CssDeclarationParser.Components(value));

        Assert.Equal(expected, parsed.Status == CssDeclarationStatus.Valid ? ((CssKeyword)parsed.Values[0].Value).Name : null);
    }

    [Fact]
    public void Direction_is_inherited_and_unicode_bidi_is_not()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            "<div id=a style='direction: rtl; unicode-bidi: embed'><p id=b></p><p id=c style='direction: ltr'></p></div><p id=d></p>"
        );

        Assert.Equal("rtl embed", Of(engine, document, "a"));
        Assert.Equal("rtl normal", Of(engine, document, "b"));
        Assert.Equal("ltr normal", Of(engine, document, "c"));
        Assert.Equal("ltr normal", Of(engine, document, "d"));
    }

    [Theory]
    [InlineData("all: initial")]
    [InlineData("all: unset")]
    [InlineData("all: var(--x)")]
    public void All_leaves_both_out(string declarations)
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            $"<style>#a {{ --x: initial; direction: rtl; unicode-bidi: plaintext }} div {{ {declarations} }}</style><div id=a></div>"
        );

        Assert.Equal("rtl plaintext", Of(engine, document, "a"));
        Assert.DoesNotContain(
            CssProperties.Find("all")!.Longhands,
            property => property == FlowProperties.Direction || property == FlowProperties.UnicodeBidi
        );
    }

    [Theory]
    [InlineData("<p id=x dir=rtl></p>", "rtl isolate")]
    [InlineData("<p id=x dir=RTL></p>", "rtl isolate")]
    [InlineData("<section dir=rtl><p id=x dir=ltr></p></section>", "ltr isolate")]
    [InlineData("<section dir=rtl><p id=x></p></section>", "rtl normal")]
    [InlineData("<section dir=rtl><p id=x dir=sideways></p></section>", "rtl normal")]
    [InlineData("<p id=x dir=auto></p>", "ltr isolate")]
    [InlineData("<bdi id=x></bdi>", "ltr isolate")]
    [InlineData("<bdo id=x dir=rtl></bdo>", "rtl isolate-override")]
    [InlineData("<svg><text id=x dir=rtl></text></svg>", "ltr isolate")]
    public void The_dir_attribute_and_the_user_agent_sheet_say_both(string html, string expected)
    {
        (HtmlDocument document, StyleEngine engine) = Load(html);

        Assert.Equal(expected, Of(engine, document, "x"));
    }

    [Fact]
    public void Any_rule_of_the_page_wins_over_the_attribute()
    {
        (HtmlDocument document, StyleEngine engine) = Load("<style>* { direction: ltr }</style><p id=x dir=rtl></p>");

        Assert.Equal("ltr isolate", Of(engine, document, "x"));
    }

    [Fact]
    public void A_changed_attribute_restyles_the_element_and_what_is_in_it()
    {
        (HtmlDocument document, StyleEngine engine) = Load("<div id=a><p id=b></p></div>");
        Assert.Equal("ltr normal", Of(engine, document, "b"));
        Assert.False(engine.HasFlow);

        document.GetElementById("a")!.SetAttribute("dir", "rtl");
        Assert.Equal("rtl isolate", Of(engine, document, "a"));
        Assert.Equal("rtl normal", Of(engine, document, "b"));
        Assert.True(engine.HasFlow);

        document.GetElementById("a")!.RemoveAttribute("dir");
        Assert.Equal("ltr normal", Of(engine, document, "a"));
        Assert.Equal("ltr normal", Of(engine, document, "b"));
    }

    [Fact]
    public void A_keyframe_changes_neither()
    {
        (HtmlDocument document, StyleEngine engine) = Load(
            """
            <style>@keyframes k { to { direction: rtl; unicode-bidi: embed; margin-top: 3px } } #x { animation: k 1s forwards }</style>
            <p id=x></p>
            """
        );

        Assert.Equal("ltr normal", Of(engine, document, "x"));
        Assert.Equal("3px", engine.GetComputedStyle(document.GetElementById("x")!).GetPropertyValue("margin-top"));
    }
}
