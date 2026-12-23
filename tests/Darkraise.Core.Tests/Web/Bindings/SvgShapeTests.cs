using System.Globalization;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// The shapes of an inline svg take the pointer, hear events, are hovered and have boxes. The points and the boxes are
// Chrome 150's for the same markup.
[Trait("Category", "Webview")]
public sealed class SvgShapeTests
{
    private const string Reset = "<style>body { margin: 0 } svg { display: block }</style>";

    private const string Shapes =
        Reset
        + """
            <svg id=s width=400 height=400 viewBox="0 0 200 200" style="border:10px solid red;padding:5px">
            <rect id=r x=10 y=10 width=20 height=20 stroke=black stroke-width=4 />
            <g id=g transform="translate(50 10) rotate(90)"><rect id=gr x=0 y=-20 width=10 height=20 /><circle id=gc cx=30 cy=-10 r=5 /></g>
            <path id=pn d="M100 10h20v20h-20z" fill=none stroke=red />
            <path id=pt d="M130 10h20v20h-20z" fill=transparent />
            <line id=l x1=10 y1=50 x2=60 y2=50 stroke=blue stroke-width=10 />
            <polyline id=pl points="70,50 90,50 90,70" fill=none stroke=black />
            <polygon id=pg points="100,50 120,50 110,70" pointer-events=none />
            <rect id=pa x=130 y=50 width=20 height=20 fill=none pointer-events=all />
            <rect id=hv x=160 y=50 width=20 height=20 visibility=hidden />
            <rect id=hp x=160 y=80 width=20 height=20 visibility=hidden pointer-events=painted />
            <path id=eo fill-rule=evenodd d="M10 80h40v40h-40zM20 90h20v20h-20z" />
            <ellipse id=el cx=80 cy=100 rx=20 ry=10 />
            <defs><rect id=df x=110 y=110 width=20 height=20 /></defs>
            <svg id=ns x=10 y=130 width=40 height=40 viewBox="0 0 10 10"><rect id=nr width=20 height=5 /></svg>
            <rect id=rs x=60 y=130 width=20 height=20 fill=none stroke=black stroke-width=4 pointer-events=stroke />
            <rect id=bb x=90 y=130 width=20 height=20 fill=none pointer-events=bounding-box />
            <image id=im x=120 y=130 width=20 height=20 />
            <a id=an href="#q"><rect id=ar x=150 y=130 width=20 height=20 /></a>
            <path id=dg d="M10 180 L60 180 A10 10 0 0 1 60 195 Q 40 170 10 195 z" />
            </svg>
            """;

    private const string Views =
        Reset
        + """
            <svg id=none width=200 height=100 viewBox="0 0 100 100" preserveAspectRatio="none"><rect id=n1 x=90 y=0 width=10 height=10 /></svg>
            <svg id=slice width=200 height=100 viewBox="0 0 100 100" preserveAspectRatio="xMinYMax slice"><rect id=s1 x=0 y=90 width=10 height=10 /></svg>
            <svg id=max width=200 height=100 viewBox="0 0 100 100" preserveAspectRatio="xMaxYMid"><rect id=m1 x=0 y=0 width=10 height=10 /></svg>
            <svg id=un width=200 height=100><rect id=u1 x=50% y=2em width=1in height=10px rx=5 /><circle id=u2 cx=10% cy=50% r=10% /></svg>
            <svg id=tr width=200 height=100><g transform="translate(20,10) scale(2)"><rect id=t1 width=10 height=10 transform="skewX(45)"/><rect id=t2 width=10 height=10 transform="matrix(1 0 0 1 30 0) rotate(90 5 5)"/></g>
            <polyline id=c1 points="100,20 150,20" stroke=red stroke-width=10 stroke-linecap=round /><polyline id=c2 points="100,50 150,50" stroke=red stroke-width=10 stroke-linecap=square /><rect id=c3 x=100 y=70 width=20 height=20 rx=10 /></svg>
            """;

    private const string Styled = """
        <style>body { margin: 0 } svg { display: block }
        #w { width: 40px } #p { x: 10%; y: 25%; width: 50%; height: 2em; font-size: 10px }
        #c { cx: 50px; cy: calc(10px + 10%); r: 10% } #e { rx: 30px; ry: auto; cx: 50% } #i { x: initial } #u { all: unset }
        #t { transform: translate(50%, 10px) } #o { transform: rotate(90deg); transform-origin: 20px 20px } #oa { transform-origin: 20px 20px }
        #f { transform: rotate(90deg); transform-box: fill-box; transform-origin: center } #fc { transform: scale(2); transform-origin: center }
        #g { transform: scale(2); transform-box: fill-box; transform-origin: 100% 100% } #fp { transform-box: fill-box; transform: translate(100%, 50%) }
        #n { transform: none } #m { translate: 10px 20px; rotate: 90deg; scale: 2 } #ns { x: 20px; width: 50%; height: 50% } #nr { width: 50% }
        #gf { transform: translateX(10px) } #im { height: 7px } #l { x: 40px }</style>
        <svg id=s1 width=200 height=200 viewBox="0 0 100 100"><rect id=w x=1 y=2 width=3 height=4 /><rect id=p />
        <circle id=c cx=1 r=1 /><ellipse id=e ry=5 cy=9 /><rect id=i x=10 width=10 height=10 /><rect id=u x=10 width=10 height=10 />
        <rect id=t width=10 height=10 transform="scale(3)" /><rect id=o x=10 y=10 width=10 height=20 />
        <rect id=oa x=10 y=10 width=10 height=20 transform="rotate(90)" /><rect id=f x=30 y=10 width=10 height=20 />
        <rect id=fc x=30 y=10 width=10 height=20 /><g id=g><rect id=g1 x=60 y=60 width=10 height=10 />
        <rect id=g2 x=70 y=70 width=10 height=10 transform="translate(5 0)" /></g><g id=gf><rect id=fp x=5 y=5 width=10 height=20 /></g>
        <rect id=n width=10 height=10 transform="scale(3)" /><rect id=m width=10 height=5 /></svg>
        <svg id=s2 width=200 height=100><svg id=ns width=10 height=10 viewBox="0 0 50 25"><rect id=nr height=5 /></svg>
        <image id=im width=10 height=10 /><line id=l x1=5 x2=10% y2=5 stroke=red /></svg>
        """;

    [Theory]
    [InlineData(
        Shapes,
        "20,20:r 9,9:r 7,7:s 40,12:s 60,15:gr 45,15:s 60,40:gc 65,40:gc 110,20:s 100,20:pn 140,20:pt 30,54:l 30,56:s 9,50:s "
            + "61,50:s 80,50:pl 85,60:s 90,60:pl 110,55:s 140,60:pa 170,60:s 170,90:hp 15,85:eo 30,100:s 80,100:el 62,92:s "
            + "120,120:s 20,140:nr 45,140:nr 55,140:s 20,160:s 70,140:s 60,140:rs 100,140:bb 130,140:im 160,140:ar 30,185:s "
            + "65,187:s 190,190:s"
    )]
    [InlineData(
        Views,
        "none/185,5:n1 none/175,5:none slice/15,95:s1 slice/25,95:slice slice/5,75:slice max/105,5:m1 max/95,5:max un/150,40:u1 "
            + "un/101,33:un un/20,50:u2 un/37,50:un tr/35,20:t1 tr/21,28:tr tr/90,20:t2 tr/97,20:c1 tr/96,16:t2 tr/96,46:c2 "
            + "tr/94,50:tr tr/101,71:tr tr/110,71:c3"
    )]
    [InlineData(Styled, "s1/75,85:g1 s1/165,155:g2 s1/125,105:s1 s1/115,25:t s1/22,38:oa s1/5,75:m s1/65,55:fp s1/25,65:p")]
    public void The_pointer_hits_the_fill_and_the_stroke_of_the_topmost_shape(string body, string expected)
    {
        using Scripted.Page page = Scripted.Open(body);
        // A point of the first page is in units of its viewBox, one of the second in pixels of the svg named.
        string Hit(string row)
        {
            string at = row[..row.IndexOf(':')];
            string[] parts = at.Split('/');
            float[] point = [.. parts[^1].Split(',').Select(number => float.Parse(number, CultureInfo.InvariantCulture))];
            float top = parts.Length == 1 ? 0 : page.View.BoxOf("#" + parts[0])!.Value.Y;
            (float x, float y) = parts.Length == 1 ? (15 + 2 * point[0], 15 + 2 * point[1]) : (point[0], top + point[1]);
            return $"{at}:{page.View.HitTest(x, y)?.Id}";
        }
        Assert.Equal(expected, string.Join(' ', expected.Split(' ').Select(Hit)));
    }

    [Theory]
    [InlineData(
        Shapes,
        "r 35 35 40 40 / 10 10 20 20|g 115 35 40 70 / 0 -20 35 20|gr 115 35 40 20 / 0 -20 10 20|gc 125 85 20 20 / 25 -15 10 10|"
            + "pn 215 35 40 40 / 100 10 20 20|l 35 115 100 0 / 10 50 50 0|pg 215 115 40 40 / 100 50 20 20|hv 335 115 40 40 / 160 50 20 20|"
            + "eo 35 175 80 80 / 10 80 40 40|el 135 195 80 40 / 60 90 40 20|ns 35 275 160 40 / 0 0 20 5|"
            + "rs 135 275 40 40 / 60 130 20 20|im 255 275 40 40 / 120 130 20 20"
    )]
    [InlineData(
        Views,
        "n1 180 0 20 10 / 90 0 10 10|s1 0 180 20 20 / 0 90 10 10|m1 100 200 10 10 / 0 0 10 10|u1 100 332 96 10 / 100 32 96 10|"
            + "u2 4.2 334.2 31.6 31.6 / 4.2 34.2 31.6 31.6|t1 20 410 40 20 / 0 0 10 10|t2 80 410 20 20 / 0 0 10 10|"
            + "c1 100 420 50 0 / 100 20 50 0|c3 100 470 20 20 / 100 70 20 20"
    )]
    [InlineData(
        Styled,
        "w 2 4 80 8 / 1 2 40 4|p 20 50 100 40 / 10 25 50 20|c 80 20 40 40 / 40 10 20 20|e 40 -42 120 120 / 20 -21 60 60|"
            + "i 0 0 20 20 / 0 0 10 10|u 0 0 0 0 / 0 0 0 0|t 100 20 20 20 / 0 0 10 10|o 20 20 40 20 / 10 10 10 20|"
            + "oa 20 20 40 20 / 10 10 10 20|f 50 30 40 20 / 30 10 10 20|fc 20 -60 40 80 / 30 10 10 20|g 70 80 100 80 / 60 60 25 20|"
            + "g1 70 80 40 40 / 60 60 10 10|g2 130 120 40 40 / 70 70 10 10|gf 50 30 20 40 / 15 15 10 20|fp 50 30 20 40 / 5 5 10 20|"
            + "n 0 0 20 20 / 0 0 10 10|m 0 40 20 40 / 0 0 10 5|ns 0 202.5 5 1 / 0 0 25 5|nr 0 202.5 5 1 / 0 0 25 5|"
            + "im 0 200 10 7 / 0 0 10 7|l 5 200 15 5 / 5 0 15 5"
    )]
    public void A_shape_has_a_box_without_its_stroke(string body, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            body,
            "const R = b => [b.x, b.y, b.width, b.height].map(v => +v.toFixed(1)).join(' ');"
                + "const box = id => { const e = document.getElementById(id); return `${id} ${R(e.getBoundingClientRect())} / ${R(e.getBBox())}`; };"
        );
        string ids = string.Join(',', expected.Split('|').Select(row => $"'{row[..row.IndexOf(' ')]}'"));
        Assert.Equal(expected, page.Eval($"[{ids}].map(box).join('|')"));
    }

    [Fact]
    public void A_shape_hears_events_is_hovered_and_takes_the_focus()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body { margin: 0 } .tip { display: none } #a:hover ~ .tip { display: inline }</style>"
                + "<svg id=s width=300 height=100><rect id=a width=50 height=50 tabindex=0 /><rect id=b x=60 width=50 height=50 cursor=pointer /><rect id=t class=tip y=50 width=50 height=50 /></svg>",
            "var log = []; for (const t of ['mouseenter', 'mouseleave', 'focus', 'click']) for (const e of [s, a, b])"
                + " e.addEventListener(t, x => log.push([t, e.id, x.target.id, x.offsetX].join(' ')));"
        );
        WebInteraction.Move(page.View, (20, 20));
        Assert.Equal("50", page.Eval("t.getBoundingClientRect().width"));
        WebInteraction.Move(page.View, (80, 20));
        Assert.Equal(("0", "pointer"), (page.Eval("t.getBoundingClientRect().width"), page.View.Cursor));
        WebInteraction.Click(page.View, (20, 20));
        Assert.Equal(
            "mouseenter s s 20,mouseenter a a 20,mouseleave a a 80,mouseenter b b 80,mouseleave b b 20,mouseenter a a 20,"
                + "focus a a ,click a a 20,click s a 20",
            page.Eval("log")
        );
        Assert.Equal("a", page.Eval("document.activeElement.id"));
    }

    // Past the limit the svg is hit as a whole; no path makes a hit test long.
    [Fact]
    public void A_drawing_of_too_many_points_is_hit_as_a_whole()
    {
        using Scripted.Page page = Scripted.Open(
            Reset
                + "<svg id=s width=100 height=100><path id=p /></svg><svg id=u width=100 height=100><rect id=r width=9 height=9 /></svg>",
            "p.setAttribute('d', 'M0 0' + 'h9v9h-9z'.repeat(300000));"
        );
        Assert.Equal("s", page.View.HitTest(5, 5)?.Id);
        Assert.Equal("0", page.Eval("p.getBoundingClientRect().width"));
        page.Eval("p.setAttribute('d', 'M0 0h9v9h-9z')");
        page.View.Update();
        Assert.Equal(("p", "r"), (page.View.HitTest(5, 5)?.Id, page.View.HitTest(5, 105)?.Id));
    }

    [Theory]
    [InlineData("M1 1L", 0, 0)]
    [InlineData("L5 5", 0, 0)]
    [InlineData("M10-20A6.5 6.5 0 013 13.5z", 21, 34)]
    [InlineData("M1.5.5 5e0 2.5m-1 1h9l", 12, 3)]
    [InlineData("m0 0 10 0 0 10zm20 20h5", 25, 20)]
    [InlineData("M0 0h9e9999", 0, 0)]
    [InlineData("M0 0h5 5 x h20", 10, 0)]
    public void A_path_is_read_up_to_its_first_error(string data, int width, int height)
    {
        using Scripted.Page page = Scripted.Open($"<svg><path id=p d=\"{data}\" /></svg>");
        Assert.Equal($"{width} {height}", page.Eval("[p.getBBox().width, p.getBBox().height].map(v => Math.round(v)).join(' ')"));
    }
}
