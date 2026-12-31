using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Containers that take another size under the page's scripts, transitions and observers. The values and events are Chrome 150's.
[Trait("Category", "Webview")]
public sealed class WebContainerTests
{
    private const string Script = """
        const log = [];
        for (const t of ['transitionrun', 'transitionstart', 'transitionend', 'transitioncancel', 'animationstart', 'animationend', 'animationcancel'])
          document.addEventListener(t, e => log.push([e.target.id, t, e.propertyName || e.animationName, e.pseudoElement].join(' ').trim()));
        const take = () => log.splice(0).join('|'), $ = id => document.getElementById(id);
        const cs = (e, p, s) => getComputedStyle(e, s)[p];
        """;

    private const string Resizing = "#c { container-type: inline-size; width: 200px } #c.w { width: 400px } ";

    private static Scripted.Page Open(string css)
    {
        Scripted.Page page = Scripted.Open($"<style>{css}</style><div id=c><p id=x>x</p></div>", Script, animates: true);
        page.View.Update();
        return page;
    }

    private static void Run(Scripted.Page page, int milliseconds)
    {
        page.View.Update();
        for (int i = 0; i < milliseconds; i += 25)
        {
            page.Host.Advance(TimeSpan.FromMilliseconds(25));
            page.View.Update();
        }
    }

    [Theory]
    [InlineData(
        "#x { opacity: 1; transition: opacity .1s linear } @container (width > 300px) { #x { opacity: .5 } }",
        "",
        "x transitionrun opacity|x transitionstart opacity|x transitionend opacity",
        "0.5"
    )]
    [InlineData(
        "#x::before { content: 'a'; opacity: 1; transition: opacity .1s linear } @container (width > 300px) { #x::before { opacity: .5 } }",
        "::before",
        "x transitionrun opacity ::before|x transitionstart opacity ::before|x transitionend opacity ::before",
        "0.5"
    )]
    [InlineData(
        "@keyframes k { to { opacity: 0 } } @container (width > 300px) { #x { animation: k .1s linear } }",
        "",
        "x animationstart k|x animationend k",
        "1"
    )]
    public void A_container_that_grows_moves_what_is_in_it(string css, string pseudo, string events, string opacity)
    {
        using Scripted.Page page = Open(Resizing + css);
        page.Eval("$('c').className = 'w'");
        Run(page, 250);
        Assert.Equal((events, opacity), (page.Eval("take()"), page.Eval($"cs($('x'), 'opacity', '{pseudo}')")));
    }

    // The element's own class and the answer of its container change it in one frame: it moves once, to where they lead.
    [Fact]
    public void A_transition_leads_to_the_style_that_the_last_layout_leaves()
    {
        using Scripted.Page page = Open(
            Resizing
                + "#x { opacity: 1; transition: opacity .1s linear } #x.b { opacity: .2 } @container (width > 300px) { #x.b { opacity: .6 } }"
        );
        page.Eval("$('c').className = 'w', $('x').className = 'b'");
        Run(page, 50);
        Assert.InRange(
            double.Parse(page.Eval("cs($('x'), 'opacity')"), System.Globalization.CultureInfo.InvariantCulture),
            0.6,
            1
        );
        Run(page, 200);
        Assert.Equal(
            ("x transitionrun opacity|x transitionstart opacity|x transitionend opacity", "0.6"),
            (page.Eval("take()"), page.Eval("cs($('x'), 'opacity')"))
        );
    }

    // The container answers back what the class changed: nothing moves.
    [Fact]
    public void A_style_the_container_puts_back_does_not_move()
    {
        using Scripted.Page page = Open(
            Resizing
                + "#x { opacity: 1; transition: opacity .1s linear } #x.b { opacity: .2 } @container (width > 300px) { #x.b { opacity: 1 } }"
        );
        page.Eval("$('c').className = 'w', $('x').className = 'b'");
        Run(page, 200);
        Assert.Equal(("", "1"), (page.Eval("take()"), page.Eval("cs($('x'), 'opacity')")));
    }

    [Fact]
    public void The_first_styles_of_a_page_do_not_move()
    {
        using Scripted.Page page = Open(
            Resizing + "#x { opacity: 1; transition: opacity .1s linear } @container (width > 100px) { #x { opacity: .5 } }"
        );
        Run(page, 150);
        Assert.Equal(("", "0.5"), (page.Eval("take()"), page.Eval("cs($('x'), 'opacity')")));
    }

    [Fact]
    public void An_animation_is_cancelled_with_the_answer_that_gave_it()
    {
        using Scripted.Page page = Open(
            Resizing + "@keyframes k { to { opacity: 0 } } @container (width > 300px) { #x { animation: k .1s linear } }"
        );
        page.Eval("$('c').className = 'w'");
        Run(page, 50);
        page.Eval("$('c').className = ''");
        Run(page, 50);
        Assert.Equal("x animationstart k|x animationcancel k", page.Eval("take()"));
    }

    [Fact]
    public void A_container_that_moves_is_asked_in_each_frame()
    {
        using Scripted.Page page = Open(
            Resizing + "#c { transition: width .1s linear } #x { width: 10px } @container (width > 300px) { #x { width: 20px } }"
        );
        page.Eval("$('c').className = 'w'");
        Assert.Equal("10px", page.Eval("cs($('x'), 'width')"));
        Run(page, 250);
        Assert.Equal(
            ("c transitionrun width|c transitionstart width|c transitionend width", "20px"),
            (page.Eval("take()"), page.Eval("cs($('x'), 'width')"))
        );
    }

    [Fact]
    public void A_transition_of_a_container_unit_runs_from_what_was_shown()
    {
        using Scripted.Page page = Open(Resizing + "#x { width: 10cqw; transition: width .1s linear }");
        page.Eval("$('c').className = 'w'");
        Assert.Equal("20px", page.Eval("cs($('x'), 'width')"));
        Run(page, 250);
        Assert.Equal(
            ("x transitionrun width|x transitionstart width|x transitionend width", "40px"),
            (page.Eval("take()"), page.Eval("cs($('x'), 'width')"))
        );
    }

    [Fact]
    public void Scripts_and_observers_see_the_styles_of_the_size_just_given()
    {
        using Scripted.Page page = Open(Resizing + "#x { width: 50cqw } @container (width > 300px) { #x { height: 33px } }");
        page.Eval(
            "new ResizeObserver(es => es.forEach(e => log.push(e.contentRect.width + 'x' + e.contentRect.height))).observe($('x'))"
        );
        page.Settle();
        page.Eval("take()");
        page.Eval("$('c').className = 'w'");
        Assert.Equal("200px 33px 200", page.Eval("[cs($('x'), 'width'), cs($('x'), 'height'), $('x').offsetWidth].join(' ')"));
        page.Settle();
        Assert.Equal("200x33", page.Eval("take()"));
        page.Eval("$('c').style.width = '250px'");
        Assert.Equal("125px 125", page.Eval("[cs($('x'), 'width'), $('x').offsetWidth].join(' ')"));
        page.Settle();
        Assert.StartsWith("125x", page.Eval("take()"));
    }

    [Fact]
    public void An_element_becomes_a_container_and_ceases_to_be_one_within_a_script()
    {
        using Scripted.Page page = Open("#x { color: rgb(1, 1, 1) } @container (width > 100px) { #x { color: rgb(2, 2, 2) } }");
        Assert.Equal(
            "rgb(2, 2, 2) rgb(1, 1, 1)",
            page.Eval(
                "['inline-size', ''].map(type => { $('c').style.containerType = type; return cs($('x'), 'color'); }).join(' ')"
            )
        );
    }

    [Fact]
    public void Zooming_asks_the_containers_again()
    {
        using Scripted.Page page = Open(
            "body { margin: 0 } #c { container-type: inline-size } #x { width: 10cqw } @container (width < 500px) { #x { height: 40px } }"
        );
        string width = page.Eval("innerWidth / 10 + 'px'");
        Assert.Equal(width, page.Eval("cs($('x'), 'width')"));
        page.View.Zoom = 2;
        page.View.Update();
        Assert.Equal(page.Eval("innerWidth / 10 + 'px'"), page.Eval("cs($('x'), 'width')"));
        Assert.NotEqual(width, page.Eval("cs($('x'), 'width')"));
        Assert.Equal(page.Eval("innerWidth < 500"), page.Eval("cs($('x'), 'height') == '40px'"));
    }
}
