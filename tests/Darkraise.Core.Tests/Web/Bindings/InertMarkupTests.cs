using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// What a script reads as markup, looks through and writes again holds no element that was not there: sites clean markup of
// strangers this way. And nothing in such a document acts on the page.
[Trait("Category", "Webview")]
public sealed class InertMarkupTests
{
    private const string Site = "https://site.test/";

    private const string Parse =
        "const parse = (text, type = 'text/html') => new DOMParser().parseFromString(text, type); const div = document.createElement('div');"
        + " document.body.append(div); const images = (...all) => all.reduce((n, e) => n + e.querySelectorAll('img').length, 0);";

    private static NetworkPage Open()
    {
        NetworkPage page = new FakeNetwork()
            .Html(Site, $"<body><script>var ran = 0; {Parse}</script>")
            .Page();
        page.Load(new WebNavigation { Address = Site });
        return page;
    }

    private static string Eval(string script)
    {
        using NetworkPage page = Open();
        page.Run($"var result = (() => {{ {script} }})();");
        page.Settle();
        return page.Eval("result");
    }

    [Theory]
    [InlineData("<noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript>")]
    [InlineData("<noscript><p title=\"&lt;/noscript&gt;&lt;img onerror=1&gt;\"></p></noscript>")]
    [InlineData("<noscript><style>&lt;/noscript&gt;&lt;img onerror=1&gt;</style></noscript>")]
    [InlineData("<template><noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript></template>")]
    [InlineData("<svg><style>&lt;img onerror=1&gt;</style></svg>")]
    [InlineData("<svg><style>&lt;/style&gt;&lt;/svg&gt;&lt;img onerror=1&gt;</style></svg>")]
    [InlineData("<svg><noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript></svg>")]
    [InlineData("<svg><textarea>&lt;/textarea&gt;&lt;img onerror=1&gt;</textarea></svg>")]
    [InlineData("<svg><xmp>&lt;/xmp&gt;&lt;img onerror=1&gt;</xmp></svg>")]
    [InlineData("<svg><script>&lt;/script&gt;&lt;img onerror=1&gt;</script></svg>")]
    [InlineData(
        "<svg><foreignObject><noscript>&lt;img onerror=1&gt;</noscript></foreignObject></svg>"
    )]
    [InlineData("<math><style>&lt;img onerror=1&gt;</style></math>")]
    [InlineData(
        "<math><mtext><textarea>&lt;/textarea&gt;&lt;img onerror=1&gt;</textarea></mtext></math>"
    )]
    [InlineData("<textarea>&lt;/textarea&gt;&lt;img onerror=1&gt;</textarea>")]
    [InlineData("<title>&lt;/title&gt;&lt;img onerror=1&gt;</title>")]
    [InlineData("<style>&lt;/style&gt;&lt;img onerror=1&gt;</style>")]
    [InlineData("<iframe>&lt;img onerror=1&gt;</iframe>")]
    [InlineData("<noembed>&lt;img onerror=1&gt;</noembed>")]
    public void Markup_stays_the_same_however_often_it_is_read_and_written(string markup)
    {
        string text = markup.Replace("</script>", "<\\/script>", StringComparison.Ordinal);
        Assert.Equal(
            markup + " true 0",
            Eval(
                $"const m = `{text}`; const first = parse('<body>' + m).body, once = first.innerHTML; const second = parse('<body>' + once).body;"
                    + " div.innerHTML = once; return [once, second.innerHTML === once, images(first, second, div)].join(' ');"
            )
        );
    }

    private const string Hidden =
        "const m = '<noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript>';";

    [Theory]
    [InlineData(
        "const t = document.createElement('template'); t.innerHTML = m; return t.innerHTML;"
    )]
    [InlineData(
        "const t = document.createElement('template'); t.innerHTML = m; const n = t.content.firstChild; n.remove(); return n.outerHTML;"
    )]
    [InlineData("return document.importNode(parse('<body>' + m).body, true).innerHTML;")]
    [InlineData(
        "const n = parse('<body>' + m).body.firstChild; div.append(n); return div.innerHTML;"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument(''); d.body.innerHTML = m; return d.body.innerHTML;"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument(''); d.body.insertAdjacentHTML('beforeend', m); return d.body.innerHTML;"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument(''); d.body.append('x'); d.body.innerHTML = '<b></b>'; d.body.firstChild.outerHTML = m; return d.body.innerHTML;"
    )]
    [InlineData(
        "const n = parse('').createElement('noscript'); n.textContent = '</noscript><img onerror=1>'; return n.outerHTML;"
    )]
    public void A_noscript_read_without_scripts_is_written_as_text(string script) =>
        Assert.Equal(
            "<noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript> 0",
            Eval(
                $"{Hidden} const once = (() => {{ {script} }})(); div.innerHTML = once; return once + ' ' + images(div);"
            )
        );

    // Pages read the markup in it to load their pictures late.
    [Fact]
    public void A_noscript_of_the_page_holds_its_markup_as_text() =>
        Assert.Equal(
            "<noscript><img src=x></noscript> <img src=x> 0",
            Eval(
                "div.innerHTML = '<noscript><img src=x></noscript>'; return [div.innerHTML, div.firstChild.textContent, images(div)].join(' ');"
            )
        );

    [Fact]
    public void A_click_in_a_parsed_document_leads_nowhere()
    {
        using NetworkPage page = Open();
        page.Run(
            "const d = parse('<a href=\"javascript:ran++\">a</a><a href=\"/to\"><b>b</b></a><map><area href=\"/to\"></map><label><input type=checkbox>c</label>"
                + "<label for=s>d</label><form action=\"/go\"><button id=s>e</button><input type=image><input name=n value=v></form><button form=f>f</button><form id=f action=\"/go\"></form>');"
                + " d.querySelectorAll('a, b, area, label, button, input').forEach(e => e.click()); for (const f of d.forms) { f.submit(); f.requestSubmit(); }"
                + " var checked = d.querySelector('input').checked;"
        );
        page.Settle();
        page.Settle();
        Assert.Empty(page.Asked);
        Assert.Equal("0", page.Eval("ran"));
    }

    [Theory]
    [InlineData("<r/>", "text/xml", "a:")]
    [InlineData("<r/>", "text/xml", "a:b")]
    [InlineData("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>", "application/xhtml+xml", "a:")]
    [InlineData("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>", "application/xhtml+xml", "a:b")]
    public void An_element_of_an_xml_document_has_the_whole_name_it_was_made_with(
        string markup,
        string type,
        string name
    ) =>
        Assert.Equal(
            $"{name} {name}  <{name}",
            Eval(
                $"const e = parse('{markup}', '{type}').createElement('{name}'); return [e.nodeName, e.localName, e.prefix, e.outerHTML.slice(0, {name.Length + 1})].join(' ');"
            )
        );
}
