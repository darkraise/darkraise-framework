using Darkraise.Css.Values;

namespace Darkraise.Tests.Css.Values;

[Trait("Category", "Webview")]
public sealed class CssGrammarTests
{
    // Values Chrome accepts that D3 leaves out: 3D transforms, gradient interpolation
    // spaces and the system fonts. Each one fails here, so the page report names it.
    private static readonly HashSet<string> OutsideTheSubset =
    [
        "background-image: linear-gradient(in oklab, red, blue)",
        "transform: rotateX(10deg)",
        "transform: perspective(100px)",
        "rotate: x 90deg",
        "font: menu",
    ];

    [Fact]
    public void Every_case_is_valid_exactly_when_Chrome_says_so_but_the_values_outside_the_subset()
    {
        var disagreements = new List<string>();
        var outside = new HashSet<string>();
        foreach ((string property, string value, bool valid) in CssChromeVerdicts.Cases)
        {
            bool parsed = Parse(property, value).Status == CssDeclarationStatus.Valid;
            if (parsed == valid)
                continue;
            string key = $"{property}: {value}";
            if (valid && OutsideTheSubset.Contains(key))
                outside.Add(key);
            else
                disagreements.Add($"{key} — Chrome {(valid ? "valid" : "invalid")}");
        }
        Assert.True(disagreements.Count == 0, string.Join("\n", disagreements));
        Assert.Equal(OutsideTheSubset.Order(), outside.Order());
    }

    [Theory]
    [InlineData("margin", "1px 2px", "margin-top=1px margin-right=2px margin-bottom=1px margin-left=2px")]
    [InlineData("padding", "1px 2px 3px", "padding-top=1px padding-right=2px padding-bottom=3px padding-left=2px")]
    [InlineData("margin-inline", "auto", "margin-inline-start=auto margin-inline-end=auto")]
    [InlineData("margin-block-start", "1em", "margin-block-start=1em")]
    [InlineData("inline-size", "50%", "inline-size=50%")]
    [InlineData("inset", "0 auto", "top=0px right=auto bottom=0px left=auto")]
    [InlineData("border-top", "dashed 2px", "border-top-width=2px border-top-style=dashed border-top-color=currentcolor")]
    [InlineData("border-inline-width", "1px 3px", "border-inline-start-width=1px border-inline-end-width=3px")]
    [InlineData(
        "border-radius",
        "10px 20px / 5px",
        "border-top-left-radius=10px 5px border-top-right-radius=20px 5px border-bottom-right-radius=10px 5px border-bottom-left-radius=20px 5px"
    )]
    [InlineData("overflow", "hidden", "overflow-x=hidden overflow-y=hidden")]
    [InlineData("overflow", "overlay scroll", "overflow-x=auto overflow-y=scroll")]
    [InlineData("flex", "1", "flex-grow=1 flex-shrink=1 flex-basis=0%")]
    [InlineData("flex", "auto", "flex-grow=1 flex-shrink=1 flex-basis=auto")]
    [InlineData("flex", "none", "flex-grow=0 flex-shrink=0 flex-basis=auto")]
    [InlineData("flex", "0 0 0", "flex-grow=0 flex-shrink=0 flex-basis=0px")]
    [InlineData("flex", "2 30px", "flex-grow=2 flex-shrink=1 flex-basis=30px")]
    [InlineData("white-space", "pre-line", "white-space-collapse=preserve-breaks text-wrap-mode=wrap")]
    [InlineData("white-space", "nowrap preserve", "white-space-collapse=preserve text-wrap-mode=nowrap")]
    [InlineData("text-wrap", "balance", "text-wrap-mode=wrap text-wrap-style=balance")]
    [InlineData("text-wrap", "stable nowrap", "text-wrap-mode=nowrap text-wrap-style=stable")]
    [InlineData("columns", "3", "column-width=auto column-count=3")]
    [InlineData("columns", "auto 12em", "column-width=12em column-count=auto")]
    [InlineData("-webkit-columns", "2 100px", "column-width=100px column-count=2")]
    [InlineData("text-box", "trim-both cap alphabetic", "text-box-trim=trim-both text-box-edge=cap alphabetic")]
    [InlineData("text-box", "text", "text-box-trim=trim-both text-box-edge=text")]
    [InlineData("text-box", "normal", "text-box-trim=none text-box-edge=auto")]
    [InlineData("flex-flow", "wrap", "flex-direction=row flex-wrap=wrap")]
    [InlineData("place-content", "baseline", "align-content=baseline justify-content=start")]
    [InlineData("place-items", "center", "align-items=center justify-items=center")]
    [InlineData("place-self", "start end", "align-self=start justify-self=end")]
    [InlineData("gap", "10px", "row-gap=10px column-gap=10px")]
    [InlineData("grid-gap", "1px 2px", "row-gap=1px column-gap=2px")]
    [InlineData("grid-row", "span 2 / 4", "grid-row-start=span 2 grid-row-end=4")]
    [InlineData("grid-column", "main", "grid-column-start=main grid-column-end=main")]
    [InlineData("grid-column", "2", "grid-column-start=2 grid-column-end=auto")]
    [InlineData("grid-area", "a", "grid-row-start=a grid-column-start=a grid-row-end=a grid-column-end=a")]
    [InlineData("grid-area", "1 / 2", "grid-row-start=1 grid-column-start=2 grid-row-end=auto grid-column-end=auto")]
    [InlineData(
        "grid-template",
        "none / 1fr 1fr",
        "grid-template-rows=none grid-template-columns=1fr 1fr grid-template-areas=none"
    )]
    [InlineData("stroke-width", "2", "stroke-width=2px")]
    [InlineData("stroke-width", "calc(1 + 1)", "stroke-width=2px")]
    [InlineData(
        "grid-template",
        "[top] \"a a\" 40px [mid] [x] \"b c\" / 1fr 2fr",
        "grid-template-rows=[top] 40px [mid x] auto grid-template-columns=1fr 2fr grid-template-areas=\"a a\" \"b c\""
    )]
    [InlineData(
        "grid",
        "auto-flow dense 40px / repeat(3, 1fr)",
        "grid-template-rows=none grid-template-columns=repeat(3, 1fr) grid-template-areas=none grid-auto-rows=40px grid-auto-columns=auto grid-auto-flow=row dense"
    )]
    [InlineData("list-style", "none", "list-style-type=none list-style-position=outside list-style-image=none")]
    [InlineData("list-style", "square inside", "list-style-type=square list-style-position=inside list-style-image=none")]
    [InlineData("background-position", "right 10px top", "background-position-x=(100% + -10px) background-position-y=0%")]
    [InlineData(
        "background",
        "url(a.png) center / cover no-repeat, #fff",
        "background-color=rgb(255, 255, 255) background-image=url(a.png), none background-position-x=50%, 0% "
            + "background-position-y=50%, 0% background-size=cover, auto auto "
            + "background-repeat=no-repeat no-repeat, repeat repeat background-attachment=scroll, scroll "
            + "background-origin=padding-box, padding-box background-clip=border-box, border-box"
    )]
    [InlineData(
        "background",
        "content-box padding-box red",
        "background-color=rgb(255, 0, 0) background-image=none background-position-x=0% background-position-y=0% "
            + "background-size=auto auto background-repeat=repeat repeat background-attachment=scroll "
            + "background-origin=content-box background-clip=padding-box"
    )]
    [InlineData(
        "font",
        "italic bold 12px/1.5 \"Helvetica Neue\", sans-serif",
        "font-style=italic font-variant-caps=normal font-weight=bold font-stretch=normal font-size=12px "
            + "line-height=1.5 font-family=\"Helvetica Neue\", sans-serif font-variant-numeric=normal "
            + "font-variant-ligatures=normal font-variant-alternates=normal font-feature-settings=normal font-variation-settings=normal font-optical-sizing=auto"
    )]
    [InlineData(
        "font-variant",
        "small-caps tabular-nums",
        "font-variant-caps=small-caps font-variant-numeric=tabular-nums font-variant-ligatures=normal font-variant-alternates=normal"
    )]
    [InlineData(
        "text-decoration",
        "underline dotted red",
        "text-decoration-line=underline text-decoration-style=dotted text-decoration-color=rgb(255, 0, 0) text-decoration-thickness=auto"
    )]
    [InlineData("outline", "2px solid", "outline-color=currentcolor outline-style=solid outline-width=2px")]
    [InlineData(
        "animation",
        "spin 1s linear infinite, fade 2s 0.5s both",
        "animation-name=spin, fade animation-duration=1s, 2s animation-timing-function=linear, ease "
            + "animation-delay=0s, 0.5s animation-iteration-count=infinite, 1 animation-direction=normal, normal "
            + "animation-fill-mode=none, both animation-play-state=running, running"
    )]
    [InlineData("display", "inline flex", "display=inline-flex")]
    [InlineData("display", "flow-root inline", "display=inline-block")]
    [InlineData("color", "inherit", "color=inherit")]
    [InlineData(
        "border",
        "initial",
        "border-top-width=initial border-right-width=initial border-bottom-width=initial "
            + "border-left-width=initial border-top-style=initial border-right-style=initial border-bottom-style=initial "
            + "border-left-style=initial border-top-color=initial border-right-color=initial border-bottom-color=initial "
            + "border-left-color=initial border-image-source=initial border-image-slice=initial border-image-width=initial border-image-outset=initial border-image-repeat=initial"
    )]
    public void Shorthands_and_aliases_set_their_longhands(string property, string value, string expected)
    {
        CssParsedDeclaration parsed = Parse(property, value);
        Assert.Equal(CssDeclarationStatus.Valid, parsed.Status);
        Assert.Equal(expected, string.Join(" ", parsed.Values.Select(v => $"{v.Property.Name}={v.Value}")));
    }

    [Theory]
    [InlineData("--accent", "{ x }", "Custom")]
    [InlineData("break-after", "auto", "Valid")]
    [InlineData("page-break-before", "always", "Valid")]
    [InlineData("break-inside", "page", "Invalid")]
    [InlineData("orphans", "0", "Invalid")]
    [InlineData("widows", "3", "Valid")]
    [InlineData("touch-action", "anything at all", "Ignored")]
    [InlineData("float", "left", "Valid")]
    [InlineData("float", "block-start", "Invalid")]
    [InlineData("shape-outside", "circle(50%)", "Unknown")]
    [InlineData("-moz-transform", "none", "Unknown")]
    [InlineData("color", "var(--accent)", "NeedsSubstitution")]
    [InlineData("margin", "0 calc(var(--gap) * 2)", "NeedsSubstitution")]
    [InlineData("width", "", "Invalid")]
    [InlineData("color", "inherit red", "Invalid")]
    public void Declarations_outside_the_grammars_say_why(string property, string value, string status) =>
        Assert.Equal(status, Parse(property, value).Status.ToString());

    [Fact]
    public void An_old_name_is_the_property_it_is_of()
    {
        Assert.Same(CssProperties.Find("overflow-wrap"), CssProperties.Find("word-wrap"));
        Assert.Same(CssProperties.Find("margin-inline-start"), CssProperties.Find("-webkit-margin-start"));
        Assert.Same(CssProperties.Find("border-block-end"), CssProperties.Find("-webkit-border-after"));
    }

    private static CssParsedDeclaration Parse(string property, string value) =>
        CssDeclarationParser.Parse(property, CssDeclarationParser.Components(value));

    [Theory]
    [InlineData("historical-forms", true)]
    [InlineData("styleset(a) historical-forms stylistic(b)", true)]
    [InlineData("historical-forms historical-forms", false)]
    [InlineData("historical-forms styleset(a) historical-forms", false)]
    public void Each_part_of_the_alternate_glyphs_stands_once(string text, bool isValid) =>
        Assert.Equal(isValid, Parse("font-variant-alternates", text).Status == CssDeclarationStatus.Valid);
}
