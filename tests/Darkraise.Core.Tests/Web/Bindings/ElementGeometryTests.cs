using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Web.Bindings;

// Boxes, offsets, scrolling and used values, on boxes of set sizes in an 800 by 457 viewport. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementGeometryTests
{
    [Theory]
    [InlineData(
        "JSON.stringify(o.getBoundingClientRect())",
        "{\"x\":20,\"y\":10,\"width\":316,\"height\":116,\"top\":10,\"right\":336,\"bottom\":126,\"left\":20}"
    )]
    [InlineData(
        "JSON.stringify(tr.getBoundingClientRect()) + tr.offsetWidth + '|' + tr.offsetLeft",
        "{\"x\":-50,\"y\":181,\"width\":200,\"height\":100,\"top\":181,\"right\":150,\"bottom\":281,\"left\":-50}100|0"
    )]
    [InlineData(
        "[o.offsetLeft, o.offsetTop, o.offsetWidth, o.offsetHeight, o.clientLeft, o.clientTop, o.clientWidth, o.clientHeight, o.offsetParent.tagName].join()",
        "20,10,316,116,3,3,310,110,BODY"
    )]
    [InlineData(
        "[inn.offsetLeft, inn.offsetTop, inn.offsetWidth, inn.clientWidth, inn.scrollWidth, inn.offsetParent.id].join()",
        "12,12,51,47,47,o"
    )]
    [InlineData("[ab.offsetLeft, ab.offsetTop, ab.offsetParent.id].join()", "30,40,o")]
    [InlineData("[fx.offsetLeft, fx.offsetTop, String(fx.offsetParent)].join()", "5,6,null")]
    [InlineData("[sc.clientWidth, sc.clientHeight, sc.scrollWidth, sc.scrollHeight, sc.scrollTop].join()", "112,72,312,712,0")]
    [InlineData(
        "(sc.scrollTop = 50, sc.scrollLeft = 1e9, [sc.scrollTop, sc.scrollLeft, deep.offsetTop, deep.getBoundingClientRect().top].join())",
        "50,200,336,286"
    )]
    [InlineData("(sc.scrollTop = 50, sc.scrollBy(0, 20), sc.scrollTo({left: 5}), [sc.scrollTop, sc.scrollLeft].join())", "70,5")]
    [InlineData("(sc.scrollTop = -5, sc.scrollTop)", "0")]
    [InlineData("[vis.scrollWidth, vis.scrollHeight, vis.clientHeight].join()", "80,70,20")]
    [InlineData("(vis.scrollTop = 10, vis.scrollTop)", "0")]
    [InlineData(
        "[none.offsetWidth, none.clientHeight, String(none.offsetParent), none.getBoundingClientRect().width].join()",
        "0,0,null,0"
    )]
    [InlineData("[incell.offsetParent.id, incell.offsetTop, td.offsetParent.tagName].join()", "td,0,TABLE")]
    [InlineData(
        "[document.documentElement.clientWidth, document.documentElement.clientHeight, document.documentElement.scrollHeight].join()",
        "800,457,3299"
    )]
    [InlineData(
        "(document.documentElement.scrollTop = 100, [scrollY, document.documentElement.scrollTop, o.offsetTop, o.getBoundingClientRect().top].join())",
        "100,100,10,-90"
    )]
    [InlineData("(end.scrollIntoView(), [scrollY > 2000, Math.round(end.getBoundingClientRect().bottom)].join())", "true,457")]
    [InlineData("(deep.scrollIntoView(), [sc.scrollTop, scrollY, deep.getBoundingClientRect().top].join())", "206,130,0")]
    [InlineData("(deep.scrollIntoView(false), [sc.scrollTop, scrollY].join())", "144,0")]
    [InlineData("(deep.scrollIntoView({block: 'center'}), [sc.scrollTop, scrollY].join())", "175,0")]
    [InlineData("(deep.scrollIntoViewIfNeeded(), [sc.scrollTop, scrollY].join())", "175,0")]
    [InlineData("(deep.scrollIntoViewIfNeeded(false), [sc.scrollTop, scrollY].join())", "144,0")]
    [InlineData("(sc.scrollTop = 150, deep.scrollIntoViewIfNeeded(), [sc.scrollTop, scrollY].join())", "150,0")]
    [InlineData(
        "(deep.scrollIntoView({block: 'nearest'}), deep.scrollIntoView({block: 'nearest'}), [sc.scrollTop, scrollY].join())",
        "144,0"
    )]
    [InlineData(
        "(o.style.width = '100px', [o.offsetWidth, getComputedStyle(o).width, getComputedStyle(inn).paddingLeft, getComputedStyle(sc).height].join())",
        "116,100px,1px,60px"
    )]
    [InlineData("(o.remove(), [o.offsetWidth, o.getBoundingClientRect().width, sc.offsetTop].join())", "0,0,0")]
    [InlineData(
        "(inn.innerHTML = '', o.insertAdjacentHTML('beforeend', '<div style=\"height:33px\"></div>'), o.lastElementChild.offsetTop)",
        "39"
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.OpenBoxes();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }

    private const string ToAllSides =
        "(() => { const o = []; for (const b of ['start', 'end', 'center', 'nearest']) for (const from of [0, 9999]) { "
        + "s.scrollTo(from, from); t.scrollIntoView({ block: b, inline: b }); o.push(s.scrollLeft + ',' + s.scrollTop); } return o.join(' '); })()";

    // Chrome's places.
    [Theory]
    [InlineData(
        "html{scroll-padding:50px 10% 20px 30px}#t{scroll-margin:7px 5px 3px 11px;width:100px;height:40px;position:absolute;left:3000px;top:3000px}",
        "<div style='height:9000px;width:9000px'></div><div id=t></div>",
        "2959,2943 2959,2943 2385,2463 2385,2463 2672,2703 2672,2703 2385,2463 2959,2943"
    )]
    [InlineData(
        "#s{scroll-padding:30px 5px;width:200px;height:200px;overflow:auto;position:relative}#t{scroll-margin-block:4px 9px;width:100px;height:40px;position:absolute;left:600px;top:600px}",
        "<div id=s><div style='width:2000px;height:2000px'></div><div id=t></div></div>",
        "595,566 595,566 505,479 505,479 550,523 550,523 505,479 595,566"
    )]
    [InlineData(
        "body{scroll-padding-top:50px}html{scroll-padding-block:500px}#t{height:40px;position:absolute;left:0;top:3000px}",
        "<div style='height:9000px'></div><div id=t></div>",
        "0,2500 0,2500 0,2540 0,2540 0,2520 0,2520 0,2500 0,2540"
    )]
    public void What_is_scrolled_to_stands_clear_of_scroll_padding(string style, string body, string expected)
    {
        using Scripted.Page page = Scripted.Open($"<style>body{{margin:0}}{style}</style>{body}", "");
        Assert.Equal(
            expected,
            page.Do(
                "var t = document.getElementById('t'), s = document.getElementById('s') || document.scrollingElement; "
                    + ToAllSides
            )
        );
    }

    // An automatic minimum size computes to 0px anywhere but on a flex or grid item in the flow.
    [Theory]
    [InlineData("<div><p id=p>x</p></div>", "0px,0px")]
    [InlineData("<div style='display:flex'><p id=p>x</p></div>", "auto,auto")]
    [InlineData("<div style='display:inline-grid'><div style='display:contents'><p id=p>x</p></div></div>", "auto,auto")]
    [InlineData("<div style='display:flex'><p id=p style='position:absolute'>x</p></div>", "0px,0px")]
    [InlineData("<div style='display:flex'><p id=p style='display:none'>x</p></div>", "0px,0px")]
    [InlineData("<div style='display:flex'><p id=p style='min-height:9px'>x</p></div>", "auto,9px")]
    public void Automatic_minimum_sizes_are_those_of_flex_and_grid_items(string html, string expected)
    {
        using Scripted.Page page = Scripted.Open(html, "");
        Assert.Equal(
            expected,
            page.Eval("(s => [s.minWidth, s.minHeight].join())(getComputedStyle(document.getElementById('p')))")
        );
    }

    // Scripts that place popups take an element for a containing block when its perspective is not "none".
    [Theory]
    [InlineData("", "none,BODY")]
    [InlineData("perspective:none", "none,BODY")]
    [InlineData("perspective:100px", "100px,out")]
    public void Perspective_holds_what_is_positioned_in_it(string style, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            $"<div id=out style='{style}'><p id=p style='position:absolute'>x</p></div>",
            ""
        );
        Assert.Equal(
            expected,
            page.Do(
                "var o = p.offsetParent; [getComputedStyle(document.getElementById('out')).perspective, o.id || o.nodeName].join()"
            )
        );
    }

    // Reading a computed style brings the styles up to date, but not the layout, which is then still made again.
    [Fact]
    public void A_style_read_after_a_change_does_not_hide_it_from_the_layout()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d style='width: 10px; height: 5px; background: red'></div>",
            "const d = document.getElementById('d');"
        );
        Assert.Equal(
            "rgb(0, 0, 0),20px,20",
            page.Eval("(d.style.width = '20px', [getComputedStyle(d).color, getComputedStyle(d).width, d.offsetWidth].join())")
        );
        page.Eval("(d.style.width = '30px', getComputedStyle(d).color)");
        DisplayList frame = page.View.Update()!;
        Assert.Contains(frame.Items.OfType<FillItem>(), fill => fill.Bounds.Width == 30);
    }
}
