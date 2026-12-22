using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Elements and attributes of other namespaces than HTML's. Each row's answer is Chrome 150's as JSON, an exception as
// "!Name: message".
[Trait("Category", "Webview")]
public sealed class NamespaceTests
{
    [Theory]
    [InlineData(
        "[document.createElementNS('http://www.w3.org/2000/svg', 'linearGradient'), document.createElementNS('http://www.w3.org/1999/xhtml', 'p'), document.createElementNS('urn:a', 'b:Foo'), document.createElementNS('', 'Foo'), make('div', '<svg><a/></svg>').firstChild.firstChild].map(e => [e.namespaceURI, e.tagName, e.localName, e.prefix, e.outerHTML, e.cloneNode().namespaceURI])",
        """[["http://www.w3.org/2000/svg","linearGradient","linearGradient",null,"<linearGradient></linearGradient>","http://www.w3.org/2000/svg"],["http://www.w3.org/1999/xhtml","P","p",null,"<p></p>","http://www.w3.org/1999/xhtml"],["urn:a","b:Foo","Foo","b","<b:Foo></b:Foo>","urn:a"],[null,"Foo","Foo",null,"<Foo></Foo>",null],["http://www.w3.org/2000/svg","a","a",null,"<a></a>","http://www.w3.org/2000/svg"]]"""
    )]
    [InlineData(
        "document.createElementNS('http://www.w3.org/2000/svg', 'a b')",
        "!InvalidCharacterError: Failed to execute 'createElementNS' on 'Document': The qualified name provided ('a b') contains the invalid character ' '."
    )]
    [InlineData(
        "document.createElementNS('http://www.w3.org/2000/svg', '1a')",
        "!InvalidCharacterError: Failed to execute 'createElementNS' on 'Document': The qualified name provided ('1a') contains the invalid character '1'."
    )]
    [InlineData(
        "document.createElementNS('http://www.w3.org/2000/svg', '')",
        "!InvalidCharacterError: Failed to execute 'createElementNS' on 'Document': The qualified name provided is empty."
    )]
    [InlineData(
        "document.createElementNS(null, 'a:b')",
        "!NamespaceError: Failed to execute 'createElementNS' on 'Document': The namespace URI provided ('') is not valid for the qualified name provided ('a:b')."
    )]
    [InlineData(
        "document.createElementNS('http://www.w3.org/2000/svg')",
        "!TypeError: Failed to execute 'createElementNS' on 'Document': 2 arguments required, but only 1 present."
    )]
    [InlineData(
        "(() => { const e = document.createElementNS('http://www.w3.org/2000/svg', 'use'); e.setAttributeNS('http://www.w3.org/1999/xlink', 'xlink:href', '#a'); e.setAttributeNS(null, 'viewBox', '0 0 1 1'); const a = [e.outerHTML, e.getAttributeNS('http://www.w3.org/1999/xlink', 'href'), e.getAttribute('xlink:href'), e.getAttributeNS(null, 'viewBox'), e.getAttributeNS(null, 'href'), e.hasAttributeNS('http://www.w3.org/1999/xlink', 'href')]; e.removeAttributeNS('http://www.w3.org/1999/xlink', 'href'); return a.concat(e.outerHTML) })()",
        """["<use xlink:href=\"#a\" viewBox=\"0 0 1 1\"></use>","#a","#a","0 0 1 1",null,true,"<use viewBox=\"0 0 1 1\"></use>"]"""
    )]
    [InlineData(
        """(() => { const d = make('div', '<svg><use xlink:href="#q"/></svg>'); return d.querySelector('use').getAttributeNS('http://www.w3.org/1999/xlink', 'href') })()""",
        "\"#q\""
    )]
    [InlineData(
        "make('p').setAttributeNS(null, 'a:b', 'x')",
        "!NamespaceError: Failed to execute 'setAttributeNS' on 'Element': '' is an invalid namespace for attributes."
    )]
    [InlineData(
        "make('p').setAttributeNS(null, 'a')",
        "!TypeError: Failed to execute 'setAttributeNS' on 'Element': 3 arguments required, but only 2 present."
    )]
    [InlineData(
        "(() => { const e = document.createElementNS('urn:a', 'script'); e.textContent = 'window.ran = 1'; document.body.append(e); return [typeof ran, e instanceof HTMLElement] })()",
        """["undefined",false]"""
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("", FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }

    [Fact]
    public void An_element_of_another_language_is_not_shown()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d></div>",
            """
            const e = document.createElementNS('http://www.w3.org/1998/Math/MathML', 'math');
            e.textContent = 'x';
            document.getElementById('d').append(e);
            """
        );
        Assert.Equal("0", page.Eval("document.getElementById('d').offsetHeight"));
    }
}
