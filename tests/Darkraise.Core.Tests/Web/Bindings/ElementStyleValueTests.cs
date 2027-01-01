using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// What style and getComputedStyle write: shorthands put together again, values as Chrome serializes them, the used
// values of laid-out boxes, and the declarations by index. Each row's answer is Chrome 150's for the same page.
[Trait("Category", "Webview")]
public sealed class ElementStyleValueTests
{
    private const string Boxes = """
        <style>#p { position: relative; width: 200px; height: 100px } #x { border: 1px solid red; border-radius: 2px 4px; padding: 1px 2px; font: italic 700 12px/2 Arial; flex: 1; gap: 3px; background: url(data:,) 0 0 / cover red; outline: 1px solid blue } #a { position: absolute; left: 10%; top: 5px; width: 20px; height: 30px } #r { position: relative; left: 5% } #s { left: 5%; width: 80px; height: 10px } #h { position: absolute; left: 5%; display: none } #g { display: grid; width: 200px; grid-template-columns: [a] 1fr [b] 2fr repeat(2, 25px [c]); grid-template-rows: 10px; grid-auto-rows: 7px; column-gap: 5px } #n { display: grid; width: 50px } #t { width: 40px; height: 20px; transform: translate(50%, 10px) scale(2); transform-origin: right bottom } #hi { display: none; transform: rotate(0deg) translate(10px, 0); transform-origin: 1px 2px }</style>
        <div id="p"><div id="x"></div><div id="a"></div><div id="r"></div><div id="s"></div><div id="h"></div><div id="g"><i></i><i></i><i></i><i></i><i></i></div><div id="n"></div><div id="t"></div><div id="hi"></div></div>
        """;

    private const string Names =
        "for (const el of document.querySelectorAll('[id]')) window[el.id] = el; var c = getComputedStyle;"
        + "function clip(...v) { return v.map(t => { x.style.clipPath = ''; x.style.clipPath = t; return c(x).clipPath; }).join('|'); }";

    [Theory]
    [InlineData("s.border = '1px solid red'; s.borderColor = 'blue'", "border: 1px solid blue;")]
    [InlineData("s.borderTop = '1px solid red'; s.borderTopWidth = '2px'", "border-top: 2px solid red;")]
    [InlineData("s.marginTop = '1px'; s.marginRight = '1px'; s.marginBottom = '1px'; s.marginLeft = '1px'", "margin: 1px;")]
    [InlineData("s.margin = '1px'; s.color = 'red'; s.marginTop = '2px'", "margin: 2px 1px 1px; color: red;")]
    [InlineData(
        "s.margin = '1px'; s.setProperty('margin-top', '1px', 'important')",
        "margin-top: 1px !important; margin-right: 1px; margin-bottom: 1px; margin-left: 1px;"
    )]
    [InlineData(
        "s.margin = '1px'; s.marginTop = 'inherit'",
        "margin-top: inherit; margin-right: 1px; margin-bottom: 1px; margin-left: 1px;"
    )]
    [InlineData("s.margin = 'initial'", "margin: initial;")]
    [InlineData("s.margin = 'var(--a)'", "margin: var(--a);")]
    [InlineData("s.flex = '1'; s.flexBasis = '10px'", "flex: 1 1 10px;")]
    [InlineData("s.font = '12px Arial'; s.fontSize = '14px'", "font: 14px Arial;")]
    [InlineData("s.background = 'red'; s.backgroundImage = 'url(a.png)'", "background: url(\"a.png\") red;")]
    [InlineData("s.background = 'url(a.png)'; s.backgroundSize = 'cover'", "background: url(\"a.png\") 0% 0% / cover;")]
    [InlineData("s.outline = '1px solid red'; s.outlineColor = 'blue'", "outline: blue solid 1px;")]
    [InlineData("s.listStyle = 'none'; s.listStyleType = 'square'", "list-style: square;")]
    [InlineData("s.alignItems = 'center'; s.justifyItems = 'center'", "place-items: center;")]
    [InlineData("s.rowGap = '1px'; s.columnGap = '2px'", "gap: 1px 2px;")]
    [InlineData("s.overflowX = 'hidden'; s.overflowY = 'hidden'", "overflow: hidden;")]
    [InlineData("s.top = '0'; s.right = '0'; s.bottom = '0'; s.left = '0'", "inset: 0px;")]
    [InlineData("s.gridRow = '1'; s.gridColumn = '2'", "grid-area: 1 / 2;")]
    [InlineData("s.borderRadius = '1px'; s.borderTopLeftRadius = '2px 3px'", "border-radius: 2px 1px 1px / 3px 1px 1px;")]
    [InlineData("s.flexDirection = 'column'; s.flexWrap = 'wrap'", "flex-flow: column wrap;")]
    [InlineData("s.textDecoration = 'underline'; s.textDecorationColor = 'red'", "text-decoration: underline red;")]
    [InlineData("s.cssText = 'margin: 1px !important; margin-top: 2px'", "margin: 1px !important;")]
    [InlineData("s.cssText = 'color: red; all: unset'", "all: unset;")]
    [InlineData("s.all = 'revert'; s.all = '3px'", "all: revert;")]
    [InlineData("s.all = 'var(--x)'", "all: var(--x);")]
    [InlineData("s.all = 'unset'; s.all = ''", "")]
    public void A_style_puts_shorthands_together_again(string change, string expected)
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>", "var s = d.style;");
        Assert.Equal(expected, page.Eval($"((() => {{ {change}; return s.cssText; }})())"));
    }

    [Theory]
    [InlineData("color", "RED", "red")]
    [InlineData("color", "#ABC", "rgb(170, 187, 204)")]
    [InlineData("color", "hsl(120 100% 50% / .5)", "rgba(0, 255, 0, 0.5)")]
    [InlineData("width", "0", "0px")]
    [InlineData("width", ".50EM", "0.5em")]
    [InlineData("width", "calc(1px * 2 + 1em)", "calc(1em + 2px)")]
    [InlineData("width", "min(1px, 2%)", "min(1px, 2%)")]
    [InlineData("width", "calc(1% - 2 * max(1px, 1%))", "calc(1% - (2 * max(1px, 1%)))")]
    [InlineData("margin", "0 0 0 0", "0px")]
    [InlineData("margin", "1px 2px 1px 2px", "1px 2px")]
    [InlineData("background-position", "left 10px top", "left 10px top")]
    [InlineData("background-image", "URL( a.png )", "url(\"a.png\")")]
    [InlineData("background-image", "linear-gradient(to right, RED 0%, blue)", "linear-gradient(to right, red 0%, blue)")]
    [InlineData("box-shadow", "0 0 5px red, inset 1px 1px blue", "red 0px 0px 5px, blue 1px 1px inset")]
    [InlineData("border-radius", "1px 1px / 2px", "1px / 2px")]
    [InlineData("transform", "TranslateX(10PX) rotate(.5turn)", "translateX(10px) rotate(0.5turn)")]
    [InlineData("transition", "none", "none")]
    [InlineData("white-space", "preserve wrap", "pre-wrap")]
    [InlineData("white-space", "preserve-breaks nowrap", "preserve-breaks nowrap")]
    [InlineData("text-wrap", "wrap balance", "balance")]
    [InlineData("text-wrap", "auto", "wrap")]
    [InlineData("font-family", "arial , 'Segoe UI'", "arial, \"Segoe UI\"")]
    [InlineData("font-weight", "BOLD", "bold")]
    [InlineData("transform-origin", "top left", "left top")]
    [InlineData("grid-template-columns", "[a] 1fr minmax(0, 2fr) repeat(auto-fill, 10px)", "")]
    [InlineData("grid-area", "1 / 2", "1 / 2")]
    [InlineData("text-decoration", "UNDERLINE dotted", "underline dotted")]
    [InlineData("content", "'a' \"b\"", "\"a\" \"b\"")]
    [InlineData(
        "background-color",
        "color-mix(in oklch longer hue, currentcolor 20%, red)",
        "color-mix(in oklch longer hue, currentcolor 20%, red)"
    )]
    [InlineData("background-color", "color-mix(in hsl shorter hue, currentcolor, red)", "color-mix(in hsl, currentcolor, red)")]
    [InlineData("line-height", "1.50", "1.5")]
    [InlineData("opacity", "50%", "0.5")]
    [InlineData("z-index", "+3", "3")]
    [InlineData("aspect-ratio", "16/9", "16 / 9")]
    [InlineData("flex", "none", "0 0 auto")]
    [InlineData("flex", "auto", "1 1 auto")]
    [InlineData("overflow", "auto auto", "auto")]
    public void A_value_reads_as_the_browser_writes_it(string property, string value, string expected)
    {
        using Scripted.Page page = Scripted.Open("<div id=d></div>");
        page.View.Document!.GetElementById("d")!.SetAttribute("data-v", value);
        Assert.Equal(
            expected,
            page.Eval($"(d.style.setProperty('{property}', d.dataset.v), d.style.getPropertyValue('{property}'))")
        );
    }

    [Theory]
    [InlineData(
        "[c(x).border, c(x).borderTop, c(x).borderWidth, c(x).borderColor].join('|')",
        "1px solid rgb(255, 0, 0)|1px solid rgb(255, 0, 0)|1px|rgb(255, 0, 0)"
    )]
    [InlineData("[c(x).borderRadius, c(x).padding, c(x).margin, c(x).inset].join('|')", "2px 4px|1px 2px|0px|auto")]
    [InlineData(
        "[c(x).flex, c(x).flexFlow, c(x).gap, c(x).overflow, c(x).placeItems].join('|')",
        "1 1 0%|row nowrap|3px|visible|normal"
    )]
    [InlineData(
        "[c(x).outline, c(x).background, c(x).textDecoration, c(x).listStyle].join('|')",
        "rgb(0, 0, 255) solid 1px|rgb(255, 0, 0) url(\"data:,\") repeat scroll 0px 0px / cover padding-box border-box|none|outside none disc"
    )]
    [InlineData("(x.style.fontVariantNumeric = 'normal', c(x).font)", "italic 700 12px / 24px Arial")]
    [InlineData(
        "(x.style.cssText = 'font: 16px X; font-optical-sizing: none', x.style.fontVariationSettings = '\"opsz\" 9', [x.style.font, c(x).fontOpticalSizing, c(x).fontVariationSettings].join('|'))",
        "|none|\"opsz\" 9"
    )]
    [InlineData("(x.style.borderTopColor = 'blue', c(x).border + '|' + c(x).borderTop)", "|1px solid rgb(0, 0, 255)")]
    [InlineData("[c(x).gridArea, c(x).gridColumn].join('|')", "auto|auto")]
    [InlineData("clip('circle()', 'circle(10px)')", "circle()|circle(10px)")]
    [InlineData(
        "clip('circle(closest-side at 10px 20%)', 'circle(farthest-side at left)')",
        "circle(at 10px 20%)|circle(farthest-side at 0% 50%)"
    )]
    [InlineData(
        "clip('ellipse(10px 20%)', 'ellipse(closest-side 20% at right 10px bottom 20px)')",
        "ellipse(10px 20%)|ellipse(closest-side 20% at calc(100% - 10px) calc(100% - 20px))"
    )]
    [InlineData(
        "clip('polygon(nonzero,0 0,100% 0,50% calc(100% - 10px))', 'polygon(evenodd,0 0,1em 0) content-box')",
        "polygon(0px 0px, 100% 0px, 50% calc(100% - 10px))|polygon(evenodd, 0px 0px, 12px 0px) content-box"
    )]
    [InlineData(
        "clip('rect(1px 2px auto 4px round 3px)', 'xywh(1px 2px 30px 4px)', 'border-box circle(1px)')",
        "inset(1px calc(100% - 2px) 0% 4px round 3px)|inset(2px calc(100% - 31px) calc(100% - 6px) 1px)|circle(1px)"
    )]
    [InlineData(
        "clip('circle(-1px)', 'ellipse(10px)', 'polygon()', 'polygon(0 0,)', 'path(\"\")', 'path(\"L10 10\")')",
        "none|none|none|none|none|none"
    )]
    [InlineData("[c(a).top, c(a).right, c(a).bottom, c(a).left].join()", "5px,160px,65px,20px")]
    [InlineData("[c(a).inset, c(a).width].join()", "5px 160px 65px 20px,20px")]
    [InlineData("[c(r).top, c(r).right, c(r).bottom, c(r).left].join()", "0px,-10px,0px,10px")]
    [InlineData("[c(s).top, c(s).left].join()", "auto,5%")]
    [InlineData("[c(h).top, c(h).left].join()", "auto,5%")]
    [InlineData("c(g).gridTemplateColumns", "[a] 45px [b] 90px 25px [c] 25px [c]")]
    [InlineData("c(g).gridTemplateRows", "10px 7px")]
    [InlineData("[c(n).gridTemplateColumns, c(n).gridTemplateRows].join()", "none,none")]
    [InlineData("c(t).transform", "matrix(2, 0, 0, 2, 20, 10)")]
    [InlineData("c(t).transformOrigin", "40px 20px")]
    [InlineData("[c(s).transform, c(s).transformOrigin].join()", "none,40px 5px")]
    [InlineData("[c(hi).transform, c(hi).transformOrigin].join()", "none,1px 2px")]
    public void A_computed_style_gives_shorthands_and_used_values(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Boxes, Names);
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }

    [Theory]
    [InlineData(
        "[s.length, s[0], s[3], s[4], s.item(4) + '|', 3 in s, 4 in s, s[-1]].join()",
        "4,margin-top,margin-left,,|,true,false,"
    )]
    [InlineData("Array.from(s).join()", "margin-top,margin-right,margin-bottom,margin-left")]
    [InlineData("[...s].join()", "margin-top,margin-right,margin-bottom,margin-left")]
    [InlineData("Object.keys(s).slice(0, 4).join()", "0,1,2,3")]
    [InlineData(
        "[c(d).length > 50, typeof c(d)[0], c(d)[c(d).length], [...c(d)].includes('color'), Array.from(c(d)).length === c(d).length].join()",
        "true,string,,true,true"
    )]
    public void A_style_lists_its_properties_by_index(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d style='margin: 1px'></div>",
            "var c = getComputedStyle, s = d.style;"
        );
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }

    // One long value is written again for every layer or repeated track, which a task pays for before it is made.
    [Theory]
    [InlineData(
        "d.style.backgroundImage = 'none' + ',none'.repeat(9000); d.style.backgroundPositionX = 'min(' + '1px,1%,'.repeat(6000) + '1px)'; getComputedStyle(d).background"
    )]
    [InlineData(
        "d.style.display = 'grid'; d.style.gridTemplateColumns = 'repeat(900, [' + 'abcdefg'.repeat(8000) + '] 1px)'; getComputedStyle(d).gridTemplateColumns"
    )]
    public void Repeated_parts_of_a_value_count_before_they_are_written(string script)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d></div>",
            "",
            limits: new WebLimits
            {
                Scripts = new ScriptLimits { MaxTaskAllocation = 64 * 1024 * 1024, TaskTimeout = TimeSpan.FromHours(1) },
            }
        );
        long before = GC.GetAllocatedBytesForCurrentThread();
        ScriptError? error = page.View.Dom!.Engine.Evaluate(Scripted.Held(script)).Error;
        Assert.True(error?.Kind == ScriptErrorKind.Limit, error?.ToString());
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 256L * 1024 * 1024);
    }

    [Theory]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px 70px;gap:5px'><div id=x style='display:grid;grid-column:span 3;grid-template-columns:subgrid [a b] repeat(2,[c] [d]) [z]'></div></div>",
        "subgrid [a b] [c] [d] [c] | none"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px 70px;gap:5px'><div id=x style='display:grid;grid-column:span 3;grid-template-columns:subgrid [a] repeat(auto-fill,[c] [d]) [z]'></div></div>",
        "subgrid [a] [c] [d] [z] | none"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px 70px;gap:5px'><div id=x style='display:grid;grid-column:span 3;grid-template-columns:subgrid [a] [b] [c] [d] [e] [f]'></div></div>",
        "subgrid [a] [b] [c] [d] | none"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px 70px;gap:5px'><div id=x style='display:block;grid-column:span 3;grid-template-columns:subgrid [] repeat(2, [a] []) repeat(auto-fill,[b])'></div></div>",
        "subgrid [] repeat(2, [a] []) repeat(auto-fill, [b]) | none"
    )]
    [InlineData("<div><div id=x style='display:grid;grid-template:subgrid [a] / subgrid'></div></div>", "none | none")]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px'><div id=x style='display:grid;grid-column:span 2;contain:layout;grid-template:subgrid [a] / subgrid [b]'></div></div>",
        "none | none"
    )]
    [InlineData("<div><div id=x style='grid:auto-flow / subgrid [a]'></div></div>", "subgrid [a] | none")]
    public void The_computed_tracks_of_a_subgrid_are_its_lines(string html, string expected) =>
        Assert.Equal(
            expected,
            Eval(html, "var s = getComputedStyle(x), answer = s.gridTemplateColumns + ' | ' + s.gridTemplateRows")
        );

    [Theory]
    [InlineData("grid:subgrid [a] repeat(3,[c]) / 10px", "grid: subgrid [a] repeat(3, [c]) / 10px;")]
    [InlineData("grid-template:10px / subgrid repeat(auto-fill,[c]) repeat(auto-fill, [c])", "")]
    [InlineData("grid-template-columns:subgrid none", "")]
    [InlineData("grid-template-columns:subgrid repeat(2, [c] 10px)", "")]
    [InlineData("grid-template-columns:subgrid repeat(0, [c])", "")]
    [InlineData("grid-template-columns:SubGrid REPEAT(2, [C])", "grid-template-columns: subgrid repeat(2, [C]);")]
    [InlineData("grid-template-columns:subgrid repeat(9000, [C])", "grid-template-columns: subgrid repeat(9000, [C]);")]
    [InlineData("grid:auto-flow / subgrid [a]", "grid: none / subgrid [a];")]
    [InlineData("grid-template:'a' 10px / subgrid", "")]
    [InlineData("grid-template-rows:subgrid repeat(auto-fit, [a])", "")]
    [InlineData("grid-template-rows:[a] subgrid", "")]
    public void A_subgrid_is_written_as_Chrome_writes_it(string declaration, string expected) =>
        Assert.Equal(expected, Eval($"<div id=x style=\"{declaration}\"></div>", "var answer = x.style.cssText"));

    [Theory]
    [InlineData("t.textContent = 'aaaaaaaa'", "0 128", "0 128")]
    [InlineData("g.style.gridTemplateColumns = '70px auto'", "0 70", "0 70")]
    [InlineData("g.style.gridTemplateColumns = 'auto [n] auto'; u.style.gridColumn = 'n'", "0 32", "32 0")]
    [InlineData("g.style.columnGap = '9px'", "0 41", "0 41")]
    [InlineData("g.style.display = 'block'", "0 0", "0 0")]
    [InlineData("a.style.contain = 'layout'", "0 0", "0 16")]
    public void A_subgrid_follows_a_change_around_it(string change, string first, string second) =>
        Assert.Equal(
            $"0 32 0 32 | {first} {second}",
            Eval(
                "<style>body { margin: 0 } .s { display: grid; grid-column: 1 / -1; grid-template-columns: subgrid }</style>"
                    + "<div id=g style='display:grid;grid-template-columns:auto auto;width:max-content'>"
                    + "<div class=s id=a><b id=t>aa</b><b>c</b></div><div class=s><b id=u>a</b><b>cc</b></div></div>",
                "var places = () => [...document.querySelectorAll('b')].map(b => b.getBoundingClientRect().left).join(' ');"
                    + "var before = places(); "
                    + change
                    + "; var answer = before + ' | ' + places()"
            )
        );

    private static string Eval(string html, string script)
    {
        using Scripted.Page page = Scripted.Open(html, script);
        return page.Eval("answer");
    }
}
