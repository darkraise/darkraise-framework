using System.Globalization;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using static Darkraise.Tests.Web.Page.WebInteraction;

namespace Darkraise.Tests.Web.Selection;

// Where a press and a drag are in the text, and what they select: every expectation is Chromium 159's for the same page, font
// and steps.
[Trait("Category", "Webview")]
public sealed class WebSelectionPlaceTests
{
    private const string Three = "<p>alpha beta gamma</p><p>omega psi chi</p><p>delta eta zeta</p>";

    private const string Columns =
        "<div style='display: flex'><div style='width: 300px'><p>short text</p></div><div style='width: 300px'><p>aa one</p><p>bb two</p><p>cc three</p></div></div><p>after all</p>";

    private const string Table =
        "<table cellspacing=0 cellpadding=0><tr><td style='vertical-align: top; width: 300px'>short text<td><p>aa one</p><p>bb two</p><p>cc three</p></table><p>after all</p>";

    private const string Scroller =
        "<div id=box style='height: 60px; width: 400px; overflow: auto'><p>aa one</p><p>bb two</p><p>cc three</p><p>dd four</p><p>ee five</p></div><p>below text</p>";

    private const string Placed =
        "<div style='position: absolute; left: 100px; top: 100px'>first box</div><div style='position: absolute; left: 300px; top: 100px'>second box</div>";

    private const string Over =
        "<p>covered words here</p><div id=i style='position: absolute; left: 0; top: 0; width: 400px; height: 40px; background: white'>";

    private const string Bar =
        "<div style='position: fixed; left: 0; top: 0; width: 800px; height: 40px'>bar text</div><div style='padding-top: 50px'><p>one two</p><p>three four</p></div>";

    private const string Items = "<ul style='margin: 0'><li>Item one<ul><li>Sub item</li></ul></li></ul>";

    private const string Lines = "<pre style='font: inherit; margin: 0'>one a\ntwo b\n\nthree c\n</pre><p>x</p>";

    private const string Inner = "<p>foo<span style='display: inline-block'>xx yy</span>bar</p>";

    private const string Card = "<div style='padding: 20px; width: 300px'><p>Card title words</p></div><p>x</p>";

    private const string Whole = "<p>pre <span style='user-select: all'>code to copy</span></p><p>post text</p>";

    private const string Link = "<p>one two <a href='#x'>link words</a> tail end</p>";

    private const string Image =
        "<img id=i width=40 height=40 src='data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=='>";

    private const string Code =
        "<pre style='font: inherit; margin: 0; padding: 20px; width: 400px'>first line\nsecond line</pre>";

    private const string Floated = "<div style='float: left; width: 100px; height: 200px'>side bar</div>" + Three;

    private const string Apart = "<style>p { margin-bottom: 30px }</style>";

    // Above the first line is its start, below the last one its end.
    [Theory]
    [InlineData(Three, "click 500/10, shift omega+7", "omega p")]
    [InlineData(Three, "double 500/10", "")]
    [InlineData(Three, "triple 500/10", "alpha beta gamma")]
    [InlineData(Three, "double 500/300", "zeta")]
    [InlineData(Three, "triple 500/300", "delta eta zeta")]
    [InlineData(Three, "down 500/10, move omega+7", "omega p")]
    [InlineData(Three, "down 500/300, move alpha+7", "eta gamma\nomega psi chi\ndelta eta zeta")]
    [InlineData(Three, "down 500/10, move alpha+7", "eta gamma")]
    [InlineData(Three, "down omega+3, move 500/300", "ga psi chi\ndelta eta zeta")]
    [InlineData("<div id=i style='height: 30px'></div>" + Three, "down #i, move alpha+7", "alpha b")]
    [InlineData("<div style='padding: 40px'>" + Three + "</div>", "down 20/50, move alpha+7", "alpha b")]
    [InlineData("<div style='padding: 40px'>" + Three + "</div>", "down omega+7, move 300/5", "alpha beta gamma\nomega p")]
    [InlineData(Apart + Three, "down alpha+2, move 100/38", "pha beta gamma")]
    [InlineData(Apart + Three, "double 100/38", "omega")]
    [InlineData(Apart + Three, "triple 100/38", "omega psi chi")]
    [InlineData(Apart + Floated, "down alpha+2, move 200/38", "pha beta gamma")]
    [InlineData(Floated, "down omega+3, move 300/190", "ga psi chi\ndelta eta zeta")]
    [InlineData(Code, "down second+8, move 100/5", "first line\nsecond l")]
    [InlineData(Code, "down second+8, move 100/75", "ine")]
    public void A_place_beside_the_text_is_on_the_nearest_line(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    // Not in the text of a column beside, nor in what another box covers.
    [Theory]
    [InlineData(Columns, "down short+2, move 100/50", "ort text")]
    [InlineData(Columns, "down short+2, move bb+3", "ort text\naa one\nbb ")]
    [InlineData(Columns, "double 100/50", "")]
    [InlineData(Table, "down short+2, move 100/50", "ort text")]
    [InlineData(
        "<div style='display: grid; grid-template-columns: 100px 100px; gap: 40px'><div>one</div><div>two</div></div><p>after</p>",
        "double 120/10",
        "two"
    )]
    [InlineData(
        Scroller,
        "=document.getElementById('box').scrollTop=40, down three+2, move below+2",
        "ree\ndd four\nee five\nbe"
    )]
    [InlineData(Scroller, "=document.getElementById('box').scrollTop=40, down three+2, move 300/30", "ree\ndd four")]
    [InlineData(Placed, "down first+3, move 250/300", "fir")]
    [InlineData("<div style='position: relative; height: 400px'>" + Placed + "</div>", "double 350/300", "box")]
    [InlineData("<div style='position: relative; height: 400px'>" + Placed + "</div>", "double 290/105", "second")]
    [InlineData(Over + "overlay text</div>", "double overlay+2", "overlay")]
    [InlineData(Over + "overlay text</div>", "down overlay+2, move text+2", "erlay te")]
    [InlineData(Over + "</div>", "double #i", "")]
    [InlineData(Bar, "down three+3, move 300/20", "one two\nthr")]
    [InlineData(
        "<div style='height: 200px'><div style='position: sticky; top: 0; background: white'>Title words</div>"
            + Three
            + "</div><div style='height: 2000px'></div>",
        "=scrollTo(0,30), down Title+2, move words~4",
        "tle words"
    )]
    public void A_place_is_in_the_box_under_the_pointer(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    [Theory]
    [InlineData(
        "<div style='transform: translate(100px, 60px); transform-origin: 0 0'>moved words here</div>",
        "double 216/70",
        "words"
    )]
    [InlineData(
        "<div style='transform: translate(100px, 60px); transform-origin: 0 0'>moved words here</div>",
        "down 136/70, move 240/70",
        "ved wor"
    )]
    [InlineData("<div style='transform: scale(2); transform-origin: 0 0'>small words</div>", "double 240/20", "words")]
    [InlineData(
        "<div style='transform: translate(200px) rotate(90deg); transform-origin: 0 0'>small words</div>",
        "double 190/120",
        "words"
    )]
    [InlineData(
        "<div style='transform: scale(2); transform-origin: 0 0'>small words</div>",
        "down 44/20, move 300/20",
        "mall wor"
    )]
    public void A_transform_moves_the_places_of_its_text(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    // Words go on through inline elements. At the end of a paragraph there is nothing to take, but the last word of the page.
    [Theory]
    [InlineData("<p>say He<b>llo</b>o wor</p>", "double He+1", "Helloo")]
    [InlineData("<p>say He<b>llo</b>o wor</p>", "double llo+1", "Helloo")]
    [InlineData("<p>foo<!-- x -->bar</p>", "double foo+1", "foobar")]
    [InlineData(Inner, "double foo+1", "fooxx")]
    [InlineData(Inner, "double bar+1", "yybar")]
    [InlineData("<p>foo<sup>12</sup>, more</p>", "double foo+1", "foo12")]
    [InlineData("<p>foo<sup>12</sup>, more</p>", "double 12~1", ",")]
    [InlineData("<p>one two, three</p><p>next four</p>", "double one~2", " ")]
    [InlineData("<p>one two, three</p><p>next four</p>", "double two~2", ",")]
    [InlineData("<p>one two, three</p><p>next four</p>", "double three~4", "")]
    [InlineData("<p>one two, three</p><p>next four</p>", "double four~3", "four")]
    [InlineData("<p>one<br><br>two</p><p>x</p>", "double one~2", "")]
    [InlineData("<p>one<br><br>two</p><p>x</p>", "double 100/30", "")]
    [InlineData("<div>one<div>two three</div>four</div>", "double one~2", "")]
    [InlineData(Card, "double 5/5", "Card")]
    [InlineData(Card, "triple 5/5", "Card title words")]
    [InlineData(Card, "double 330/50", "")]
    [InlineData("<p style='width: 170px'>words wrap around here</p><p>x</p>", "double 165/10", "wrap")]
    [InlineData(Items, "double 25/10", "Item")]
    [InlineData("<style>#g::before { content: '>> ' }</style><p id=g>alpha beta</p>", "double 5/10", "alpha")]
    [InlineData(
        "<p>foo <img width=40 height=40 src='data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=='> bar</p>",
        "double bar+1",
        "bar"
    )]
    [InlineData("<p>foo<span style='user-select: none'>-no-</span>bar</p>", "double bar+1", "bar")]
    [InlineData("<p>one   two</p>", "double one~2", " ")]
    [InlineData("<p>one <b>two</b> three</p>", "down two~2, move three+3", " thr")]
    [InlineData("<p>one <b>two</b> three</p>", "double two~2", " ")]
    public void A_double_click_takes_what_follows_the_place_in_its_paragraph(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    // Up to the nearest block, br or preserved line break.
    [Theory]
    [InlineData(Items, "triple Item+2", "Item one")]
    [InlineData(Items, "triple Sub+2", "Sub item")]
    [InlineData("<div>intro text<p>middle part</p>tail text</div>", "triple intro+2", "intro text")]
    [InlineData("<div>intro text<p>middle part</p>tail text</div>", "triple tail+2", "tail text")]
    [InlineData("<div>line one<br>line two</div>", "triple two+1", "line two")]
    [InlineData("<div>line one<br>line two</div>", "triple one+1", "line one")]
    [InlineData(Lines, "triple two+1", "two b")]
    [InlineData(Lines, "triple two+1, shift three+2", "two b\n\nthree c")]
    [InlineData(Lines, "triple 50/50", "")]
    [InlineData(
        "<div>text <span style='display: inline-block'>ib words</span> more</div>",
        "triple more+1",
        "text ib words more"
    )]
    [InlineData(
        "<div>text <span style='display: inline-flex'>ib words</span> more</div>",
        "triple words+1",
        "text ib words more"
    )]
    [InlineData(
        "<div>text <span style='display: inline-flex'><span>ib words</span></span> more</div>",
        "triple words+1",
        "ib words"
    )]
    [InlineData(
        "<div style='display: flex'><span>first part</span><span>second part</span></div>",
        "triple first+1",
        "first part"
    )]
    [InlineData("<table><tr><td>cell <b>b</b> words<td>other</table>", "triple cell+1", "cell b words")]
    [InlineData("<div>text <button>press</button> more</div>", "triple text+1", "text press more")]
    [InlineData("<div>loose <b>text</b> bold<p>block</p></div>", "triple text+1", "loose text bold")]
    [InlineData(
        "<div>loose <b>text</b> bold<p>block</p>tail</div>",
        "triple text+1, shift tail+2",
        "loose text bold\nblock\ntail"
    )]
    public void A_triple_click_takes_the_paragraph(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    [Theory]
    [InlineData(Whole, "click code+6", "code to copy")]
    [InlineData(Whole, "down pre+1, move code+6", "re code to copy")]
    [InlineData(Whole, "click code+6, shift post+6", "code to copy\npost t")]
    [InlineData(
        "<p>pre <span style='user-select: all'>code <i style='user-select: text'>to copy</i></span></p>",
        "click copy+2",
        ""
    )]
    [InlineData(
        "<pre style='user-select: all; font: inherit'>npm install x\nnpm run</pre>",
        "click install+2",
        "npm install x\nnpm run"
    )]
    public void A_click_takes_an_element_with_user_select_all_whole(string html, string steps, string selected) =>
        Assert.Equal(selected, Select(html, steps));

    [Theory]
    [InlineData("double two+1, click link+2", "two")]
    [InlineData("double two+1, click link+2, shift tail+2", "two link words tail")]
    [InlineData("double two+1, double link+2", "two")]
    [InlineData("click one+1, click link+2, shift tail+2", "ne two link words ta")]
    public void A_press_on_a_link_leaves_the_selection(string steps, string selected) =>
        Assert.Equal(selected, Select(Link, steps));

    [Theory]
    [InlineData("<button><b id=i>Bold</b></button>")]
    [InlineData("<button disabled><span id=i>Off</span></button>")]
    [InlineData("<button><svg id=i width=20 height=20></svg></button>")]
    [InlineData(Image)]
    [InlineData("<canvas id=i width=40 height=40></canvas>")]
    [InlineData("<video id=i width=40 height=40></video>")]
    [InlineData("<input type=checkbox id=i>")]
    [InlineData("<select id=i disabled><option>one</select>")]
    public void A_press_on_a_control_or_an_image_leaves_the_selection(string pressed)
    {
        string html = Three + pressed + "<p>last words</p>";
        Assert.Equal("beta", Select(html, "double beta+1, click #i, double #i, shift #i"));
        Assert.Equal("beta", Select(html, "double beta+1, down #i, move last+3"));
    }

    [Theory]
    [InlineData("<svg id=i width=40 height=40></svg>", "las")]
    [InlineData("<progress id=i></progress>", "las")]
    [InlineData("<div id=i style='height: 30px'></div>", "las")]
    [InlineData("<input id=i disabled value=text>", "")]
    public void A_press_on_anything_else_without_text_ends_the_selection(string pressed, string dragged)
    {
        string html = Three + pressed + "<p>last words</p>";
        Assert.Equal("", Select(html, "double beta+1, click #i"));
        Assert.Equal(dragged, Select(html, "double beta+1, down #i, move last+3"));
    }

    // As the ends of a DOM range do.
    [Theory]
    [InlineData("double beta+1, =p[0].firstChild.data='new words that are longer'", "")]
    [InlineData(
        "double beta+1, =p[0].firstChild.data='new words that are longer', shift omega+7",
        "new words that are longer\nomega psi"
    )]
    [InlineData("double beta+1, =p[0].firstChild.data=p[0].firstChild.data", "")]
    [InlineData("triple alpha+1, =p[0].textContent='9:59'", "9:59")]
    [InlineData("triple zeta+1, =p[2].textContent='9:59'", "")]
    [InlineData("all, =p[0].textContent='9:59'", "9:59\nomega psi chi\ndelta eta zeta")]
    [InlineData("all, =p[2].textContent='new'", "alpha beta gamma\nomega psi chi\nnew")]
    [InlineData("all, =p[2].remove()", "alpha beta gamma\nomega psi chi")]
    [InlineData("all, shift omega+7", "alpha beta gamma\nomega p")]
    [InlineData("down alpha+7, move omega+7, =p[1].firstChild.data='other words'", "eta gamma")]
    [InlineData("down alpha+7, move omega+7, =p[0].firstChild.data='al'", "al\nomega p")]
    [InlineData("down alpha+7, move delta+7, =p[1].textContent='mid'", "eta gamma\nmid\ndelta e")]
    [InlineData("down alpha+7, move delta+7, =p[2].remove()", "eta gamma\nomega psi chi")]
    [InlineData("down alpha+7, move delta+7, =p[0].remove()", "omega psi chi\ndelta e")]
    [InlineData("down alpha+7, move omega+7, =p[0].remove(), move delta+7", "omega psi chi\ndelta e")]
    [InlineData("double psi+1, =p[1].remove(), shift delta+7", "delta eta")]
    [InlineData("down omega+7, move delta+7, =p[1].before(p[1].cloneNode(true)), move delta+9", "si chi\ndelta eta")]
    [InlineData("all, =document.body.textContent=''", "")]
    [InlineData("double beta+1, =p[0].append(' delta'), =p[0].normalize()", "beta")]
    [InlineData(
        "=p[0].append(' added'), =p[0].append(' eps'), down beta+0, move eps+2, =p[0].normalize()",
        "beta gamma added ep"
    )]
    public void A_selection_keeps_its_place_as_scripts_change_the_page(string steps, string selected) =>
        Assert.Equal(selected, Select(Three, steps));

    // In plain text the first move selects; only on a link a press that moves a little is still a click.
    [Fact]
    public void A_drag_of_a_few_pixels_selects_and_is_no_click_on_a_label()
    {
        using Scripted.Page page = Scripted.Open(Base + "<label for=c>alpha</label><input type=checkbox id=c>");
        Drag(page.View, (7, 10), (10, 10));
        Assert.Equal("a", page.View.SelectedText);
        Assert.Equal("false", page.Eval("document.getElementById('c').checked"));
    }

    [Fact]
    public void Text_as_deep_as_a_page_goes_can_be_selected()
    {
        string html =
            string.Concat(Enumerable.Repeat("<div>", 250)) + "alpha beta" + string.Concat(Enumerable.Repeat("</div>", 250));
        Assert.Equal("beta", Select(html, "double beta+1"));
        Assert.Equal("alpha beta", Select(html, "triple beta+1"));
    }

    private const string Base = "<style>body { margin: 0; font: 16px/20px sans-serif } p { margin: 0 }</style>";

    // What is selected after steps on a page whose paragraphs are p: "click", "double", "triple", "shift" (a click with Shift
    // held), "down" and "move" with a place, "all" (Ctrl+A) and "=", a script. A place is a quarter into a character of a text
    // ("text+index"), three quarters into it ("text~index"), the middle of an element ("#id") or a point ("x/y").
    private static string Select(string html, string steps)
    {
        using Scripted.Page page = Scripted.Open(Base + html, "var p = document.querySelectorAll('p');");
        WebPage view = page.View;
        foreach (string step in steps.Split(", "))
        {
            if (step == "all")
            {
                Key(view, "a", WebModifiers.Control);
                continue;
            }
            if (step[0] == '=')
            {
                page.Eval(step[1..]);
                view.Update();
                continue;
            }
            int space = step.IndexOf(' ', StringComparison.Ordinal);
            (float X, float Y) at = Place(view, step[(space + 1)..]);
            switch (step[..space])
            {
                case "click":
                    Click(view, at);
                    break;
                case "double":
                    Clicks(view, at, 2);
                    break;
                case "triple":
                    Clicks(view, at, 3);
                    break;
                case "shift":
                    Click(view, at, modifiers: WebModifiers.Shift);
                    break;
                case "down":
                    Down(view, at);
                    break;
                case "move":
                    Move(view, at, WebPointerButton.Primary);
                    break;
                default:
                    throw new ArgumentException($"No step \"{step}\".", nameof(steps));
            }
        }
        return view.SelectedText;
    }

    private static (float X, float Y) Place(WebPage page, string place)
    {
        if (place[0] == '#')
            return Centre(page, place);
        int mark = place.IndexOfAny(['+', '~', '/']);
        int number = int.Parse(place[(mark + 1)..], CultureInfo.InvariantCulture);
        if (place[mark] == '/')
            return (int.Parse(place[..mark], CultureInfo.InvariantCulture), number);
        (float x, float y) = At(page, place[..mark], number);
        return (place[mark] == '~' ? x + 8 : x, y);
    }
}
