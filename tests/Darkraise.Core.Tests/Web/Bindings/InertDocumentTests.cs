using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

/// <summary>The documents scripts make: DOMParser, document.implementation, XMLSerializer.</summary>
[Trait("Category", "Webview")]
public sealed class InertDocumentTests
{
    private const string Site = "https://site.test/";

    private const string Parse = "const parse = (text, type = 'text/html') => new DOMParser().parseFromString(text, type);";

    [Theory]
    [InlineData("parse('<title>T</title><p id=a>x').title", "T")]
    [InlineData("parse('<p id=a>x').getElementById('a').textContent", "x")]
    [InlineData("parse('<p id=a>x').querySelector('#a').outerHTML", "<p id=\"a\">x</p>")]
    [InlineData("String(document.getElementById('a'))", "null")]
    [InlineData("parse('<p id=a>').body.firstChild.isConnected", "true")]
    [InlineData("[parse('x').readyState, parse('x').contentType, parse('x').characterSet].join()", "complete,text/html,UTF-8")]
    [InlineData("[parse('x').defaultView, parse('x').location, parse('x').cookie === ''].join()", ",,true")]
    [InlineData("parse('x').URL === document.URL", "true")]
    [InlineData("parse('x') instanceof HTMLDocument", "true")]
    [InlineData("parse('<noscript><b>n</b></noscript>').querySelector('b').textContent", "n")]
    [InlineData(
        "const d = parse('<b>1</b>'); document.body.append(d.body.firstChild); document.body.lastChild.outerHTML",
        "<b>1</b>"
    )]
    [InlineData("const d = parse('<b>1</b>'); d.body.firstChild.ownerDocument === d", "true")]
    [InlineData("const n = document.importNode(parse('<b>1</b>').body.firstChild, true); n.ownerDocument === document", "true")]
    [InlineData(
        "const n = document.adoptNode(parse('<b>1</b>').body.firstChild); [n.ownerDocument === document, n.parentNode].join()",
        "true,"
    )]
    [InlineData(
        "const d = parse(''); d.createTextNode('x').ownerDocument === d && d.createElement('b').ownerDocument === d",
        "true"
    )]
    [InlineData(
        "const d = parse('<i></i>'), l = d.getElementsByTagName('i'); d.body.innerHTML = '<i></i><i></i>'; l.length",
        "2"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument('N'); d.documentElement.outerHTML",
        "<html><head><title>N</title></head><body></body></html>"
    )]
    [InlineData(
        "const d = document.implementation.createHTMLDocument(); [d.doctype.name, d.URL, d.title].join()",
        "html,about:blank,"
    )]
    [InlineData("document.implementation === document.implementation", "true")]
    [InlineData(
        "const d = parse('<img><a href=x></a><a></a><script></' + 'script>'); [d.images, d.links, d.scripts, d.forms].map((l) => l.length).join()",
        "1,1,1,0"
    )]
    [InlineData("const d = parse('<a></a>'), l = d.links, n = l.length; d.body.firstChild.href = 'x'; n + l.length * 2", "2")]
    public void A_script_reads_the_document_of_markup(string script, string expected) => Assert.Equal(expected, Run(script));

    [Theory]
    [InlineData("<a><b/></a>", "d.documentElement.nodeName + d.documentElement.firstChild.localName", "ab")]
    [InlineData("<rss><pubDate>now</pubDate></rss>", "d.querySelector('pubDate').textContent", "now")]
    [InlineData("<rss><pubDate>now</pubDate></rss>", "String(d.querySelector('pubdate'))", "null")]
    [InlineData("<rss><pubDate/><pubDate/></rss>", "d.getElementsByTagName('pubDate').length", "2")]
    [InlineData("<r xmlns:dc='urn:d'><dc:who>A</dc:who></r>", "d.getElementsByTagName('dc:who')[0].namespaceURI", "urn:d")]
    [InlineData(
        "<r xmlns:dc='urn:d'><dc:who>A</dc:who></r>",
        "[d.getElementsByTagName('dc:who')[0].prefix, d.querySelector('who').localName].join()",
        "dc,who"
    )]
    [InlineData("<r><![CDATA[a<b]]></r>", "d.documentElement.textContent", "a<b")]
    [InlineData("<r a='1'><!--c--></r>", "d.documentElement.getAttribute('a') + d.documentElement.firstChild.data", "1c")]
    [InlineData("<r/>", "d.createElement('Mixed').tagName", "Mixed")]
    [InlineData(
        "<r/>",
        "[d instanceof XMLDocument, d instanceof HTMLDocument, d.contentType, d.body].join()",
        "true,false,text/xml,"
    )]
    [InlineData("<r><b>1</b><c/></r>", "d.documentElement.innerHTML", "<b>1</b><c/>")]
    [InlineData("<a><b></a>", "d.getElementsByTagName('parsererror').length", "1")]
    [InlineData("<a><b></a>", "d.documentElement.nodeName", "a")]
    [InlineData("", "d.querySelector('parsererror') !== null", "true")]
    [InlineData(
        "<!DOCTYPE r [<!ENTITY e SYSTEM 'file:///etc/passwd'>]><r>&e;</r>",
        "d.querySelector('parsererror') !== null",
        "true"
    )]
    public void A_script_reads_xml(string markup, string script, string expected) =>
        Assert.Equal(expected, Run($"const d = parse(`{markup}`, 'text/xml'); {script}"));

    [Theory]
    [InlineData(
        "parse('<br><p a=\"&lt;&amp;\">x&amp;</p>').body",
        "<body xmlns=\"http://www.w3.org/1999/xhtml\"><br /><p a=\"&lt;&amp;\">x&amp;</p></body>"
    )]
    [InlineData(
        "parse('<svg viewBox=\"0 0 1 1\"><path/></svg>').querySelector('svg')",
        "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1 1\"><path/></svg>"
    )]
    [InlineData(
        "parse('<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>').querySelector('svg')",
        "<svg xmlns=\"http://www.w3.org/2000/svg\"/>"
    )]
    [InlineData(
        "parse('<r xmlns:d=\"urn:d\"><d:a/><d:b>1</d:b></r>', 'text/xml')",
        "<r xmlns:d=\"urn:d\"><d:a/><d:b>1</d:b></r>"
    )]
    [InlineData("parse('<r xmlns:d=\"urn:d\"><d:a/></r>', 'text/xml').documentElement.firstChild", "<d:a xmlns:d=\"urn:d\"/>")]
    [InlineData("parse('<r xmlns=\"urn:r\"><a xmlns=\"\"/></r>', 'text/xml')", "<r xmlns=\"urn:r\"><a xmlns=\"\"/></r>")]
    [InlineData("document.implementation.createDocument('urn:x', 'x:y', null)", "<x:y xmlns:x=\"urn:x\"/>")]
    public void A_node_is_written_as_xml(string node, string expected) =>
        Assert.Equal(expected, Run($"new XMLSerializer().serializeToString({node})"));

    [Theory]
    [InlineData("parse('x', 'text/plain')", "TypeError")]
    [InlineData("document.implementation.createDocument(null, '<', null)", "InvalidCharacterError")]
    public void What_makes_no_document_throws(string script, string expected) =>
        Assert.Equal(expected, Run($"let n = ''; try {{ {script} }} catch (e) {{ n = e.name }} n"));

    [Fact]
    public void A_page_without_a_network_takes_what_a_script_writes_too()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "window.n = 1; document.write('<b>x</b><script>n += document.querySelectorAll(\"b\").length<\\/script>')"
        );
        Assert.Equal("2", page.Eval("n"));
    }

    [Fact]
    public void Nothing_in_it_is_loaded_or_runs()
    {
        FakeNetwork network = new FakeNetwork().Html(
            Site,
            $"<body><script>{Parse}window.ran = '';"
                + "const d = parse('<img src=\"/a.png\" onerror=\"ran += 1\"><script>ran += 2<\\/script><link rel=\"stylesheet\" href=\"/s.css\"><b onclick=\"ran += 3\">x</b>');"
                + "d.querySelector('b').click(); d.body.append(d.createElement('img')); d.body.lastChild.src = '/b.png';"
                + "document.body.append(d.querySelector('script')); console.log('ran:' + ran);</script>"
        );
        using NetworkPage page = network.Page();
        page.Load(new WebNavigation { Address = Site });
        page.Settle();
        Assert.Equal(["ran:"], page.Log);
        Assert.Equal([Site], network.Asked);
    }

    [Theory]
    [InlineData("for (;;) parse('<a>'.repeat(1e4) + '</a>'.repeat(1e4), 'text/xml')")]
    [InlineData(
        "const d = parse('<r/>', 'text/xml'); for (;;) d.documentElement.append(...parse('<r>' + '<a/>'.repeat(1e4) + '</r>', 'text/xml').documentElement.childNodes)"
    )]
    [InlineData(
        "for (let s = parse('<r>' + '<a/>'.repeat(1e5) + '</r>', 'text/xml'); ;) new XMLSerializer().serializeToString(s)"
    )]
    [InlineData("for (const all = []; ;) all.push(document.implementation.createHTMLDocument('x'))")]
    public void Endless_documents_end_with_the_task(string script)
    {
        using Scripted.Page page = Scripted.Open("", Parse + script);
        Assert.Contains(page.ScriptIssues, issue => issue.Severity is PageIssueSeverity.NotShown);
    }

    // The value of a script's last expression.
    private static string Run(string script)
    {
        using Scripted.Page page = Scripted.Open("");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(Parse + script);
        Assert.Null(result.Error);
        return result.Value.ToString();
    }
}
