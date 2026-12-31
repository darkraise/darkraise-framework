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
        NetworkPage page = new FakeNetwork().Html(Site, $"<body><script>var ran = 0; {Parse}</script>").Page();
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
    [InlineData("<svg><foreignObject><noscript>&lt;img onerror=1&gt;</noscript></foreignObject></svg>")]
    [InlineData("<math><style>&lt;img onerror=1&gt;</style></math>")]
    [InlineData("<math><mtext><textarea>&lt;/textarea&gt;&lt;img onerror=1&gt;</textarea></mtext></math>")]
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

    // Text that looks like a tag stays text in the page, whatever made the noscript.
    [Theory]
    [InlineData("const d = parse(''); const n = d.createElement('noscript'); n.textContent = T; div.append(n);")]
    [InlineData(
        "const d = parse(''); const n = d.createElement('noscript'); n.textContent = T; div.append(document.importNode(n, true));"
    )]
    [InlineData(
        "const d = parse('<html xmlns=\"http://www.w3.org/1999/xhtml\"><noscript/></html>', 'application/xhtml+xml');"
            + " const n = d.documentElement.firstChild; n.textContent = T; div.append(n);"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument(''); const n = d.createElement('noscript'); n.textContent = T;"
            + " const b = d.createElement('b'); b.append(n); div.append(b);"
    )]
    public void A_noscript_of_another_document_is_written_as_text(string moves)
    {
        Assert.Equal(
            "0 0",
            Eval(
                "const T = '</noscript><img onerror=1>'; "
                    + moves
                    + " const before = images(div); div.innerHTML = div.innerHTML; return before + ' ' + images(div);"
            )
        );
    }

    // What is put beside a template is in the page, where scripts run and a noscript holds text.
    [Theory]
    [InlineData("t.insertAdjacentHTML('beforebegin', m)", 0, 0)]
    [InlineData("t.insertAdjacentHTML('afterend', m)", 0, 0)]
    [InlineData("t.outerHTML = m", 0, 0)]
    [InlineData("t.insertAdjacentHTML('beforeend', m)", 0, 1)]
    [InlineData("t.innerHTML = m", 0, 1)]
    [InlineData("t.innerHTML = '<b></b>'; t.content.firstChild.outerHTML = m", 0, 1)]
    [InlineData("t.innerHTML = '<b></b>'; t.content.firstChild.insertAdjacentHTML('afterend', m)", 0, 1)]
    public void Markup_is_read_for_the_place_it_goes_to(string puts, int inPage, int inTemplate)
    {
        Assert.Equal(
            $"{inPage} {inTemplate}",
            Eval(
                "const m = '<noscript><img></noscript>'; const t = document.createElement('template'); div.append(t); "
                    + puts
                    + "; return images(div) + ' ' + images(t.content);"
            )
        );
    }

    private const string Hidden = "const m = '<noscript>&lt;/noscript&gt;&lt;img onerror=1&gt;</noscript>';";

    [Theory]
    [InlineData("const t = document.createElement('template'); t.innerHTML = m; return t.innerHTML;")]
    [InlineData(
        "const t = document.createElement('template'); t.innerHTML = m; const n = t.content.firstChild; n.remove(); return n.outerHTML;"
    )]
    [InlineData("return document.importNode(parse('<body>' + m).body, true).innerHTML;")]
    [InlineData("const n = parse('<body>' + m).body.firstChild; div.append(n); return div.innerHTML;")]
    [InlineData("const d = document.implementation.createHTMLDocument(''); d.body.innerHTML = m; return d.body.innerHTML;")]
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
            Eval($"{Hidden} const once = (() => {{ {script} }})(); div.innerHTML = once; return once + ' ' + images(div);")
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

    private const string Acting =
        "const t = document.createElement('template'); const m = '<img src=/pic.png onerror=ran++><input type=image src=/pic.png onerror=ran++>"
        + "<details open ontoggle=ran++></details><button onclick=ran++>b</button><a href=/to>a</a>';";

    [Theory]
    [InlineData("t.innerHTML = m; return t.content;")]
    [InlineData("t.innerHTML = '<div></div>'; t.content.firstChild.innerHTML = m; return t.content;")]
    [InlineData("t.innerHTML = '<div></div>'; t.content.firstChild.outerHTML = m; return t.content;")]
    [InlineData("t.innerHTML = '<div></div>'; t.content.firstChild.insertAdjacentHTML('afterend', m); return t.content;")]
    [InlineData("t.insertAdjacentHTML('beforeend', m); return t.content;")]
    [InlineData("div.innerHTML = '<template>' + m + '</template>'; return div.firstChild.content;")]
    [InlineData("t.innerHTML = m; return t.cloneNode(true).content;")]
    [InlineData(
        "t.innerHTML = '<template></template>'; t.content.firstChild.innerHTML = m; return t.content.firstChild.content;"
    )]
    [InlineData("const c = document.adoptNode(t.content); t.innerHTML = m; return c;")]
    [InlineData("div.innerHTML = '<p>'; t.content.append(div.firstChild); t.content.firstChild.innerHTML = m; return t.content;")]
    [InlineData("const c = document.getElementById('own').content; c.firstChild.innerHTML = m; return c;")]
    [InlineData(
        "t.innerHTML = m; t.content.querySelectorAll('img, input').forEach(e => e.setAttribute('src', '/other.png')); return t.content;"
    )]
    public void Markup_in_a_template_acts_once_it_is_in_the_page(string script)
    {
        FakeNetwork network = new FakeNetwork().Html(
            Site,
            $"<body><template id=own><p></p></template><script>var ran = 0; {Parse}</script>"
        );
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Site });

        page.Run(
            $"var content = (() => {{ {Acting} {script} }})(); content.querySelectorAll('button, a, img, input').forEach(e => e.click());"
        );
        page.Settle();
        page.Settle();

        Assert.Empty(page.Asked);
        Assert.Equal([Site], network.Asked);
        Assert.Equal(
            "0,5,false",
            page.Eval(
                "[ran, content.querySelectorAll('img, input, details, button, a').length, content.ownerDocument === document].join()"
            )
        );

        page.Run("div.replaceChildren(document.importNode(content, true)); div.querySelector('button').click();");
        page.Settle();
        page.Settle();
        Assert.Equal("4", page.Eval("ran"));
        Assert.Equal(2, network.Asked.Distinct().Count());

        page.Run("div.replaceChildren(content); div.querySelector('button').click();");
        page.Settle();
        page.Settle();
        Assert.Equal("7,0,true", page.Eval("[ran, content.childNodes.length, div.firstChild.ownerDocument === document].join()"));
        page.Run("div.querySelector('a').click()");
        page.Settle();
        Assert.Equal(Site + "to", page.Next.Address);
    }

    [Fact]
    public void A_field_in_a_template_follows_its_markup() =>
        Assert.Equal(
            "a b c true",
            Eval(
                "const t = document.createElement('template'); t.innerHTML = '<input value=a><select><option>x<option>c</select>';"
                    + " const [field, select] = t.content.children, first = field.value; field.setAttribute('value', 'b'); select.value;"
                    + " select.options[1].setAttribute('selected', '');"
                    + " return [first, field.value, select.value, t.content.ownerDocument.defaultView === null].join(' ');"
            )
        );

    // What a script hangs on the document of the templates counts, though no template holds anything.
    [Fact]
    public void The_document_of_the_templates_counts_to_the_heap()
    {
        using NetworkPage page = Open();
        page.Run("document.createElement('template').content.ownerDocument.kept = new Uint8Array(40_000_000);");
        Assert.InRange(page.View.Dom!.Engine.Realm.Heap.LiveBytes(), 40_000_000, long.MaxValue);
    }

    [Theory]
    [InlineData("<r/>", "text/xml", "a:")]
    [InlineData("<r/>", "text/xml", "a:b")]
    [InlineData("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>", "application/xhtml+xml", "a:")]
    [InlineData("<html xmlns=\"http://www.w3.org/1999/xhtml\"/>", "application/xhtml+xml", "a:b")]
    public void An_element_of_an_xml_document_has_the_whole_name_it_was_made_with(string markup, string type, string name) =>
        Assert.Equal(
            $"{name} {name}  <{name}",
            Eval(
                $"const e = parse('{markup}', '{type}').createElement('{name}'); return [e.nodeName, e.localName, e.prefix, e.outerHTML.slice(0, {name.Length + 1})].join(' ');"
            )
        );
}
