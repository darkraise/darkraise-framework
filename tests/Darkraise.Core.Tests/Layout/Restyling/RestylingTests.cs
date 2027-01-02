using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Restyling;

[Trait("Category", "Webview")]
public class RestylingTests
{
    private const string Sheet = """
        * { font-family: WebBox }
        #root { --tone: rgb(9, 8, 7) }
        .color { color: rgb(200, 0, 0) } .link { color: var(--tone) } .tone { --tone: rgb(1, 200, 3) }
        .back { background: rgb(0, 200, 0) } .grad { background-image: linear-gradient(red, currentColor) }
        .edge { border-color: rgb(0, 0, 200) } .side { border-left-color: transparent } .round { border-radius: 5px }
        .lines { border: 2px solid } .thick { border-top-width: 7px } .out { outline: 2px solid; outline-offset: 1px }
        .shadow { box-shadow: 1px 2px 3px red, inset 0 0 2px; text-shadow: 1px 1px blue }
        .under { text-decoration: underline } .wavy { text-decoration: line-through wavy green }
        .faint { opacity: .5 } .gone { visibility: hidden } .none { display: none } .contents { display: contents }
        .turn { transform: rotate(10deg) } .move { translate: 30px 900px } .far { transform: translateX(3000px) }
        .corner { transform-origin: 0 0 } .rel { position: relative } .abs { position: absolute; left: 3px }
        .top { z-index: 3 } .low { z-index: -1 } .clip { clip-path: inset(2px) } .dark { color-scheme: dark }
        .big { font-size: 20px } .wide { width: 70px } .scroll { overflow: auto; height: 30px } .flex { display: flex }
        .accent { accent-color: rgb(3, 3, 3) } .ignore { pointer-events: none } .still { animation-delay: 1s; cursor: help }
        .quote::before { content: "<<" } .quoted::after { content: attr(title) counters(n, ".") open-quote; color: red } .count { counter-increment: n } .reset { counter-reset: n 3 } .color::before { color: blue }
        .mark::marker { color: rgb(7, 7, 7) } .square { list-style-type: square } .inside { list-style-position: inside }
        .back > .edge { color: rgb(4, 4, 4) } .back + .edge { margin-left: 4px } .faint .big { background: rgb(5, 5, 5) }
        .join { border-collapse: collapse } .button::file-selector-button { color: red; padding: 0 9px }
        b:hover { color: rgb(10, 10, 10) } li:hover { background: rgb(11, 11, 11) } p:hover { padding-top: 3px }
        .drop::backdrop { background: rgb(6, 7, 8) } .hint::placeholder { color: rgb(8, 9, 10) } .fixed { position: fixed; top: 9px }
        .stick { position: sticky; top: 2px } .clipped { background-image: linear-gradient(red, blue); background-clip: text }
        .caps { text-overflow: ellipsis; overflow: hidden; white-space: nowrap; width: 40px } .block { display: inline-block }
        a:focus { outline: 1px solid red } div:focus-within { border-top: 1px solid rgb(12, 12, 12) } td:active { color: red }
        """;

    // The classes and changes that move a box give the containers other sizes.
    private const string Containers = """
        div, li, td, caption, .out { container-type: inline-size } #v2, #j2, .big { container-type: size; min-height: 9px }
        #v1, .back { container-name: v } .tone { container-type: normal }
        @container (width > 45px) { p, span { color: rgb(6, 6, 6) } li { padding-left: 1px } b { font-size: 1.1em } }
        @container v (width < 300px) { div { margin-left: 2px } .edge { container-type: normal } }
        @container (height > 25px) { span { display: inline-block; width: 40cqh } } #i1, #h3, #x2 { font-size: 3cqw }
        @container style(--tone: rgb(1, 200, 3)) { b::before { content: "tone"; padding: 1cqmin } }
        @container not (width > 200px) { .lines { border-color: rgb(5, 6, 6) } i { background: linear-gradient(red 2cqw, blue) } }
        """;

    private const string Body = """
        <div id=root class=lines>
        <p id=p1>one <b id=b1>two <i id=i1>three</i></b> <a id=a1 href="#x">four<wbr id=w1>five</a><br id=br1>six
        <ruby id=ru1>base<rt id=rt1>over <b id=rt2>it</b></rt></ruby></p>
        <ul id=u1><li id=l1>x</li><li id=l2 class=lines>y<ol id=o1><li id=l3>z</li><li id=l4>w</li></ol></li></ul>
        <table id=t1 class=lines><caption id=c1>cap</caption><colgroup id=g1><col id=k1><col id=k2 class=lines></colgroup>
        <tbody id=y1><tr id=r1><td id=d1 class=lines>1</td><td id=d2>2</td></tr><tr id=r2><td id=d3>3</td><td id=d4>4</td></tr></tbody></table>
        <div id=v1 class=lines><div id=v2>inner <span id=s1>text</span></div>tail<div id=v3>deep<div id=v4 class=abs>abs</div></div></div>
        <fieldset id=f1><legend id=e1>legend</legend><button id=n1>press</button><input id=n2 type=button value=go>
        <input id=n3 type=checkbox checked><input id=n4 type=file><input id=n5 value=text><select id=n6><option id=q1>o</select></fieldset>
        <details id=m1><summary id=m2>sum</summary>hidden <b id=m3>part</b></details>
        <svg id=x1 width=20 height=20><circle id=x2 r=5 cx=9 cy=9 /></svg>
        <div id=h1 style="display: grid; grid-template-columns: 1fr 2fr"><b id=h2 style="float: left">x</b><span id=h3>y z</span></div>
        <div id=j1 style="display: flex"><div id=j2 class=scroll>one<br>two<br>three<div id=j3 class=stick>s</div></div><p id=j4>w</p></div>
        <input id=n7 placeholder=hint><textarea id=n8>area</textarea><progress id=n9 value=.5></progress><meter id=n0 value=.3></meter>
        <dialog id=o2 open>dialog <b id=o3>bold</b><ul id=o4><li id=o5>i</li></ul></dialog>
        <div id=z1 class=scroll>a<br>b<br>c<br><span id=z2>d</span></div></div>
        """;

    private static readonly string[] Classes =
    [
        .. Sheet
            .Split(['.', ' ', ':', '>', '+', '{'], StringSplitOptions.RemoveEmptyEntries)
            .Where(word =>
                word.Length > 2 && char.IsAsciiLetterLower(word[0]) && Sheet.Contains($".{word} ") | Sheet.Contains($".{word}:")
            )
            .Distinct(),
    ];

    // Those that move what is painted and nothing else, and those that only paint: most of the changes would drown them out.
    private static readonly string[] Moving = ["turn", "move", "far", "corner"];

    private static readonly string[] Painting =
    [
        "color",
        "link",
        "tone",
        "back",
        "grad",
        "edge",
        "side",
        "round",
        "out",
        "shadow",
        "under",
        "wavy",
        "faint",
        "gone",
        "top",
        "low",
        "clip",
        "dark",
        "accent",
        "ignore",
        "still",
        "mark",
        "button",
        "drop",
        "hint",
        "clipped",
    ];

    private static readonly (string Name, string Value)[] Attributes =
    [
        ("style", "color: rgb(77, 7, 7)"),
        ("style", "background-color: rgb(78, 7, 7); left: 2px"),
        ("style", "translate: 5px"),
        ("style", "margin-top: 6px"),
        ("style", "text-decoration: underline"),
        ("value", "5"),
        ("disabled", ""),
        ("open", ""),
        ("start", "4"),
        ("colspan", "2"),
        ("data-x", "1"),
        ("title", "t"),
        ("width", "33"),
        ("lang", "tr"),
        ("fill", "red"),
        ("r", "3"),
        ("hidden", ""),
    ];

    private sealed class Watched : IDisposable
    {
        private const float Width = 400;
        private const float Height = 300;
        private static readonly CssMedia Media = new() { ViewportWidth = Width, ViewportHeight = Height };

        private readonly ITextMeasurer _measurer = WebUnitLayout.Measurer();
        private StyleVersions _laidOut;

        internal Watched(string html)
        {
            Document = HtmlDocument.Parse(html);
            Styles = new StyleEngine(Document, Media);
            Layout = Run(Styles);
            _laidOut = Styles.Versions;
        }

        internal HtmlDocument Document { get; }
        internal StyleEngine Styles { get; }
        internal DocumentLayout Layout { get; private set; }

        internal (HtmlElement? Hovered, HtmlElement? Active, HtmlElement? Focused) States { get; set; }

        private DocumentLayout Run(StyleEngine styles) =>
            DocumentLayout.Run(
                Document,
                styles,
                _measurer,
                SimpleLineBreaker.Instance,
                Width,
                Height,
                topLayer: Document.GetElementById("o2") is { } dialog ? [dialog] : null
            );

        internal StyleImpact Update()
        {
            Styles.Update();
            StyleVersions now = Styles.Versions;
            StyleVersions old = _laidOut;
            _laidOut = now;
            if (now == old)
                return StyleImpact.None;
            bool movesOverflow = now.Overflow != old.Overflow;
            if (now.Layout == old.Layout && Layout.Restyle(movesOverflow, new LayoutBudget(null)))
                return movesOverflow ? StyleImpact.Overflow : StyleImpact.Paint;
            Layout = Run(Styles);
            return StyleImpact.Layout;
        }

        internal void AssertAsFresh(string change)
        {
            using var styles = new StyleEngine(Document, Media, loadSheet: null, observe: false);
            styles.SetHovered(States.Hovered);
            styles.SetActive(States.Active);
            styles.SetFocused(States.Focused, visible: false);
            DocumentLayout fresh = Run(styles);
            (List<string> expected, List<string> kept) = (Dump(fresh), Dump(Layout));
            if (!expected.SequenceEqual(kept))
                Assert.Fail($"{change}\n{FirstDifference(expected, kept)}");
        }

        private List<string> Dump(DocumentLayout layout)
        {
            List<string> lines = DisplayDump.Of(layout.Paint());
            foreach (HtmlElement element in Document.DescendantElements())
                lines.Add($"{element.Id} {layout.BorderBox(element)}");
            lines.AddRange(layout.Issues.Select(issue => issue.ToString()));
            return lines;
        }

        private static string FirstDifference(List<string> fresh, List<string> kept)
        {
            int at = 0;
            while (at < fresh.Count && at < kept.Count && fresh[at] == kept[at])
                at++;
            return $"line {at}\nfresh {fresh.ElementAtOrDefault(at)}\nkept  {kept.ElementAtOrDefault(at)}";
        }

        public void Dispose() => Styles.Dispose();
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(2, "")]
    [InlineData(3, "")]
    [InlineData(4, "")]
    [InlineData(5, "")]
    [InlineData(6, "div:has(.color) { background: rgb(6, 6, 6) }")]
    [InlineData(7, Containers)]
    [InlineData(8, Containers)]
    [InlineData(9, Containers)]
    public void A_restyled_layout_paints_as_a_fresh_one(int seed, string css)
    {
        using var page = new Watched($"<style>{Sheet}{css}</style>{Body}");
        var random = new Random(seed);
        var made = new int[4];
        for (int i = 0; i < 250; i++)
        {
            string change = $"{seed}/{i}: ";
            for (int n = random.Next(1, 3); n > 0; n--)
                change += Change(page, random) + "; ";
            made[(int)page.Update()]++;
            page.AssertAsFresh(change);
        }
        Assert.True(made[(int)StyleImpact.Paint] > 40 && made[(int)StyleImpact.Overflow] > 0, string.Join(' ', made));
    }

    // A change's effect on an element with every kind of box around it.
    [Theory]
    [InlineData("s1", "class", "color", nameof(StyleImpact.Paint))]
    [InlineData("s1", "class", "gone", nameof(StyleImpact.Paint))]
    [InlineData("p1", "class", "quote", nameof(StyleImpact.Layout))]
    [InlineData("l1", "class", "mark", nameof(StyleImpact.Paint))]
    [InlineData("v3", "class", "move", nameof(StyleImpact.Layout))]
    [InlineData("v3", "style", "translate: 5px", nameof(StyleImpact.Layout))]
    [InlineData("v2", "class", "big", nameof(StyleImpact.Layout))]
    [InlineData("v2", "class", "accent", nameof(StyleImpact.Paint))]
    [InlineData("v2", "class", "nothing", nameof(StyleImpact.None))]
    [InlineData("v2", "style", "font-weight: 400", nameof(StyleImpact.None))]
    [InlineData("v2", "data-x", "1", nameof(StyleImpact.None))]
    [InlineData("d1", "style", "border-color: red", nameof(StyleImpact.Paint))]
    [InlineData("l1", "value", "7", nameof(StyleImpact.Layout))]
    [InlineData("x2", "r", "7", nameof(StyleImpact.Paint))]
    [InlineData("n4", "class", "button", nameof(StyleImpact.Layout))]
    [InlineData("v3", "class", "clipped", nameof(StyleImpact.Paint))]
    public void A_change_asks_for_no_more_than_it_moves(string id, string name, string value, string impact)
    {
        using var page = new Watched($"<style>{Sheet}</style>{Body}");
        page.Document.GetElementById(id)!.SetAttribute(name, value);
        Assert.Equal(impact, page.Update().ToString());
        page.AssertAsFresh($"{name}={value} of {id}");
    }

    [Fact]
    public void A_transform_that_moves_changes_what_overflows_alone()
    {
        using var page = new Watched($"<style>{Sheet}</style><div id=root><p id=p class=corner style='rotate: 1deg'>x</p></div>");
        HtmlElement moved = page.Document.GetElementById("p")!;
        moved.SetAttribute("style", "translate: 900px");
        Assert.Equal(StyleImpact.Overflow, page.Update());
        page.AssertAsFresh("translate");
    }

    // What the page's report says of a background is known from the layout.
    [Fact]
    public void A_gradient_that_is_cut_is_laid_out_once()
    {
        string stops = string.Join(',', Enumerable.Repeat("red", LayoutLimits.MaxGradientStops + 1));
        using var page = new Watched(
            $"<style>{Sheet} .cut {{ background-image: linear-gradient({stops}) }}</style><div id=root><p id=p class=cut>x</p></div>"
        );
        page.Document.GetElementById("root")!.SetAttribute("class", "color");
        Assert.Equal(StyleImpact.Paint, page.Update());
        page.AssertAsFresh("color");
        page.Document.GetElementById("p")!.RemoveAttribute("class");
        Assert.Equal(StyleImpact.Layout, page.Update());
        page.AssertAsFresh("no background");
    }

    // A table's collapsed borders are joined by their colours as it is laid out, a column's too.
    [Theory]
    [InlineData("d1", "border-color: red")]
    [InlineData("k2", "border-color: red")]
    [InlineData("t1", "color: red")]
    public void The_colours_of_collapsed_borders_are_laid_out(string id, string style)
    {
        using var page = new Watched($"<style>{Sheet} #t1 {{ border-collapse: collapse }}</style>{Body}");
        page.Document.GetElementById(id)!.SetAttribute("style", style);
        Assert.Equal(StyleImpact.Layout, page.Update());
        page.AssertAsFresh($"{style} of {id}");
    }

    private static string Change(Watched page, Random random)
    {
        HtmlElement[] elements =
        [
            page.Document.DocumentElement!,
            page.Document.Body!,
            .. page.Document.Body!.DescendantElements(),
        ];
        HtmlElement element = elements[random.Next(elements.Length)];
        switch (random.Next(20))
        {
            case 0:
                page.Styles.SetHovered(element);
                page.States = page.States with { Hovered = element };
                return $"hover {element.Id}";
            case 1:
                page.Styles.SetFocused(element, visible: false);
                page.States = page.States with { Focused = element };
                return $"focus {element.Id}";
            case 2:
                page.Styles.SetActive(element);
                page.States = page.States with { Active = element };
                return $"active {element.Id}";
            case 3 when element.FirstChild is HtmlTextNode text:
                text.Text += "t";
                return $"text of {element.Id}";
            case 4 when element.LocalName is "p" or "b" or "div" or "span":
                HtmlElement added = page.Document.CreateElement("span");
                added.Id = $"n{random.Next(1000, 9999)}";
                added.AppendChild(page.Document.CreateTextNode("new"));
                element.InsertBefore(added, element.FirstChild);
                return $"insert into {element.Id}";
            case 5 when element.LocalName is "span" or "i" or "li":
                element.ParentNode!.RemoveChild(element);
                Forget(page, element);
                return $"remove {element.Id}";
            case < 11:
                (string name, string value) = Attributes[random.Next(Attributes.Length)];
                if (element.HasAttribute(name))
                    element.RemoveAttribute(name);
                else
                    element.SetAttribute(name, value);
                return $"{name}={value} of {element.Id}";
            default:
                string one = random.Next(6) switch
                {
                    0 => Moving[random.Next(Moving.Length)],
                    < 4 => Painting[random.Next(Painting.Length)],
                    _ => Classes[random.Next(Classes.Length)],
                };
                List<string> own =
                [
                    .. (element.GetAttributeValue("class") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries),
                ];
                if (!own.Remove(one))
                    own.Add(one);
                element.SetAttribute("class", string.Join(' ', own));
                return $"class {one} of {element.Id}";
        }
    }

    // The engine drops the states of what is gone, and hands the pointer's to the element it was taken out of.
    private static void Forget(Watched page, HtmlElement gone)
    {
        page.States = (page.Styles.Context.Hovered, page.Styles.Context.Active, page.Styles.Context.Focused);
        Assert.Null(gone.ParentNode);
    }
}
