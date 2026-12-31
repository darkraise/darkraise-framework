using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Shadow trees with files of the network, the keyboard, the pointer and the text selection.
[Trait("Category", "Webview")]
public sealed class WebPageShadowTreeTests
{
    private const string Site = "https://site.test/";

    private static NetworkPage Open(FakeNetwork network, string html)
    {
        NetworkPage page = network.Html(Site, html).Page();
        page.Load(new WebNavigation { Address = Site });
        page.Settle();
        return page;
    }

    [Fact]
    public void A_link_in_a_shadow_tree_styles_it_alone()
    {
        FakeNetwork network = new FakeNetwork().Give("https://site.test/s.css", "text/css", "p { color: rgb(1, 2, 3) }");
        using NetworkPage page = Open(
            network,
            "<!doctype html><p id=out>x</p><div id=h><template shadowrootmode=open><link rel=stylesheet href=s.css><p>y</p></template></div><script></script>"
        );

        Assert.Equal(
            "rgb(1, 2, 3) rgb(0, 0, 0)",
            page.Eval("[h.shadowRoot.querySelector('p'), out].map(e => getComputedStyle(e).color).join(' ')")
        );
        Assert.Equal("1 0", page.Eval("h.shadowRoot.styleSheets.length + ' ' + document.styleSheets.length"));
    }

    [Theory]
    [InlineData("href=s.css", "p { color: red; }")]
    [InlineData("href=https://cdn.test/s.css crossorigin", "p { color: red; }")]
    [InlineData(
        "href=https://cdn.test/s.css",
        "SecurityError: Failed to read the 'cssRules' property from 'CSSStyleSheet': Cannot access rules"
    )]
    public void The_rules_of_another_origin_are_told_only_when_it_allows_it(string link, string expected)
    {
        FakeNetwork network = new FakeNetwork()
            .Give("https://site.test/s.css", "text/css", "p { color: red }")
            .Give("https://cdn.test/s.css", "text/css", "p { color: red }", headers: ("Access-Control-Allow-Origin", "*"));
        using NetworkPage page = Open(network, $"<!doctype html><link id=l rel=stylesheet {link}><p>x<script></script>");

        Assert.Equal(
            expected,
            page.Eval("(() => { try { return l.sheet.cssRules[0].cssText; } catch (e) { return e.name + ': ' + e.message; } })()")
        );
        Assert.Equal("rgb(255, 0, 0)", page.Eval("getComputedStyle(document.querySelector('p')).color"));
    }

    private const string Tree =
        "<style>body{margin:0;font:16px/20px WebBox}p{margin:0}</style><input id=first><section id=h><p id=light>light <a id=link href=#x>text</a></p></section>"
        + "<section id=shut></section><input id=last>";

    private const string Script =
        "h.attachShadow({mode:'open'}).innerHTML = '<style>p{margin:0}</style><p>before</p><button id=b>go</button><slot></slot><p>after</p>';"
        + "shut.attachShadow({mode:'closed'}).innerHTML = '<p>secret</p>'; h.shadowRoot.querySelector('#b').onclick = e => clicked = 1; var clicked = 0;";

    [Fact]
    public void Tab_goes_through_a_tree_and_what_its_slots_show()
    {
        using Scripted.Page page = Scripted.Open(Tree, Script);
        var stops = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            WebInteraction.Key(page.View, "Tab");
            page.Settle();
            stops.Add(
                page.Eval("document.activeElement.id + '/' + (h.shadowRoot.activeElement ? h.shadowRoot.activeElement.id : '')")
            );
        }
        Assert.Equal("first/ h/b link/ last/", string.Join(' ', stops));
    }

    [Fact]
    public void The_user_selects_the_text_as_it_is_shown_and_a_script_reads_none_of_the_trees()
    {
        using Scripted.Page page = Scripted.Open(Tree, Script);
        Assert.Null(page.View.FocusedElement);
        WebInteraction.Key(page.View, "a", WebModifiers.Control);
        page.Settle();
        Assert.Equal(
            "before\ngo\nlight text\nafter\nsecret",
            page.View.SelectedText.Replace("\n\n", "\n", StringComparison.Ordinal)
        );
        Assert.Equal("light text", page.Eval("String(getSelection()).trim()"));
        Assert.Equal("false", page.Eval("String(getSelection().anchorNode.getRootNode() !== document)"));
    }

    [Fact]
    public void A_click_in_a_tree_reaches_its_button()
    {
        using Scripted.Page page = Scripted.Open(Tree, Script);
        (float x, float y) at = (
            float.Parse(
                page.Eval("h.shadowRoot.querySelector('#b').getBoundingClientRect().left + 3"),
                System.Globalization.CultureInfo.InvariantCulture
            ),
            float.Parse(
                page.Eval("h.shadowRoot.querySelector('#b').getBoundingClientRect().top + 3"),
                System.Globalization.CultureInfo.InvariantCulture
            )
        );
        WebInteraction.Click(page.View, at);
        page.Settle();
        Assert.Equal("1 h", page.Eval("clicked + ' ' + document.activeElement.id"));
    }
}
