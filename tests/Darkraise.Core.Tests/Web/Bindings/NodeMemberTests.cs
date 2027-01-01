namespace Darkraise.Tests.Web.Bindings;

// The rest of what nodes and the document answer, siblings put beside each other, and constants a page reads first.
// Each row's answer is Chrome 150's as JSON, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed class NodeMemberTests
{
    private const string Body =
        """<div id=h><p id=p>a<b id=b>x</b></p><p id=q></p></div><div style='opacity:0'><i id=faint>x</i></div><i id=unseen style='visibility:hidden'>x</i><details id=d><summary id=s>s</summary><i id=folded>x</i></details><i id=none hidden>x</i><div id=skips style='content-visibility:hidden'><i id=skipped>x</i></div><i id=bare style='display:contents'>x</i>""";

    [Theory]
    [InlineData(
        "(() => { const l = document.getElementsByName('n'); $('h').innerHTML = '<p name=n></p><a name=N></a>'; const a = [l.length, l[0].tagName, String(l)]; l[0].removeAttribute('name'); return a.concat(l.length) })()",
        """[1,"P","[object NodeList]",0]"""
    )]
    [InlineData(
        "document.getElementsByName()",
        "!TypeError: Failed to execute 'getElementsByName' on 'Document': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "(() => { const c = document.importNode($('p')), d = document.importNode($('p'), true); return [c.outerHTML, d.outerHTML, d.parentNode, d === $('p')] })()",
        """["<p id=\"p\"></p>","<p id=\"p\">a<b id=\"b\">x</b></p>",null,false]"""
    )]
    [InlineData(
        "document.importNode(document)",
        "!NotSupportedError: Failed to execute 'importNode' on 'Document': The node provided is a document, which may not be imported."
    )]
    [InlineData(
        "(() => { const b = $('b'); return [document.adoptNode(b) === b, b.parentNode, $('p').innerHTML] })()",
        """[true,null,"a"]"""
    )]
    [InlineData(
        "(() => { const e = make('div', 'a<b></b>'); e.append('b', '', 'c'); e.lastElementChild.append('x', 'y'); const first = e.childNodes[2], was = e.childNodes.length; e.normalize(); return [was, e.childNodes.length, e.childNodes[2] === first, first.data, e.querySelector('b').childNodes.length] })()",
        """[5,3,true,"bc",1]"""
    )]
    [InlineData(
        "[make('p', '<a id=x class=y>t</a>').isEqualNode(make('p', '<a class=y id=x>t</a>')), make('p', 't').isEqualNode(make('p', 'u')), make('p').isEqualNode(make('q')), make('p').isEqualNode(null), document.createElementNS('u', 'a:x').isEqualNode(document.createElementNS('u', 'b:x'))]",
        "[true,false,false,false,false]"
    )]
    [InlineData(
        "[$('p').compareDocumentPosition($('q')), $('q').compareDocumentPosition($('b')), $('h').compareDocumentPosition($('b')), $('b').compareDocumentPosition($('h')), $('p').compareDocumentPosition($('p')), $('p').compareDocumentPosition(make('i')) & 33, Node.DOCUMENT_POSITION_CONTAINED_BY]",
        "[4,2,20,10,0,33,16]"
    )]
    [InlineData(
        "$('p').compareDocumentPosition(null)",
        "!TypeError: Failed to execute 'compareDocumentPosition' on 'Node': parameter 1 is not of type 'Node'."
    )]
    [InlineData(
        "[...$('h').querySelectorAll('*')].reverse().sort((a, b) => a.compareDocumentPosition(b) & 2 ? 1 : -1).map(e => e.id)",
        """["p","b","q"]"""
    )]
    [InlineData(
        "['p', 'faint', 'unseen', 's', 'folded', 'none', 'bare'].map(id => $(id).checkVisibility()).concat(make('p').checkVisibility())",
        "[true,true,true,true,false,false,false,false]"
    )]
    [InlineData(
        "[$('skips').checkVisibility(), $('skipped').checkVisibility(), $('skipped').offsetHeight > 0]",
        "[true,false,true]"
    )]
    [InlineData(
        "(() => { const e = $('p'), a = []; for (const v of ['until-found', 'UNTIL-FOUND', 'x', '', 0, null, 1]) { e.hidden = v; a.push(e.getAttribute('hidden'), e.hidden); } e.hidden = 'until-found'; a.push(getComputedStyle(e).display, e.offsetHeight, 'onbeforematch' in e); return a })()",
        """["until-found","until-found","until-found","until-found","",true,null,false,null,false,null,false,"",true,"block",0,true]"""
    )]
    [InlineData(
        "[$('faint').checkVisibility({ checkOpacity: true }), $('faint').checkVisibility({ opacityProperty: true }), $('unseen').checkVisibility({ checkVisibilityCSS: true }), $('p').checkVisibility({ checkOpacity: true, visibilityProperty: true })]",
        "[false,false,false,true]"
    )]
    [InlineData(
        "[document.hasFocus(), document.referrer, document.domain, (document.cookie = 'a=1', document.cookie), document.hidden, document.visibilityState, document.characterSet, document.baseURI === location.href, $('b').firstChild.baseURI === location.href]",
        """[true,"","","",false,"visible","UTF-8",true,true]"""
    )]
    [InlineData(
        "[document.doctype.name, document.doctype.publicId, document.doctype.systemId, navigator.language, navigator.languages, navigator.languages === navigator.languages, Object.isFrozen(navigator.languages)]",
        """["html","","","en-US",["en-US"],true,true]"""
    )]
    [InlineData(
        "(() => { const f = make('fieldset', '<input name=a><fieldset name=in><button></button></fieldset><input type=image><p>'); f.name = 'n'; const form = make('form'); form.append(f); return [f.type, f.name, f.form === form, String(f.elements), f.elements.length, f.elements.a === f.elements[0], f.elements === f.elements, make('fieldset').form] })()",
        """["fieldset","n",true,"[object HTMLCollection]",4,true,true,null]"""
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }

    // The nodes given may stand beside the one they are put at, or be it.
    [Theory]
    [InlineData("a.replaceWith(b, a)", "b a i")]
    [InlineData("a.replaceWith(b, 'x')", "b x i")]
    [InlineData("a.replaceWith(a)", "a b i")]
    [InlineData("a.replaceWith(b)", "b i")]
    [InlineData("b.replaceWith(i, a)", "i a")]
    [InlineData("a.after(b)", "a b i")]
    [InlineData("a.after(b, i)", "a b i")]
    [InlineData("a.after(i, b)", "a i b")]
    [InlineData("a.after(a)", "a b i")]
    [InlineData("a.after('x', b)", "a x b i")]
    [InlineData("i.before(b)", "a b i")]
    [InlineData("i.before(b, a)", "b a i")]
    [InlineData("b.before(b, 'x')", "a b x i")]
    [InlineData("a.before(a)", "a b i")]
    public void Siblings_come_where_the_nodes_that_stay_are(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=h><a></a><b></b><i></i></div>",
            "const h = document.getElementById('h'), [a, b, i] = h.children;"
        );
        page.Eval(script);
        Assert.Equal(expected, page.Eval("[...h.childNodes].map(n => n.localName || n.data).join(' ')"));
    }

    [Fact]
    public void Merging_the_texts_of_a_page_takes_its_scripts_time()
    {
        using Scripted.Page page = Scripted.Open("<div id=h></div>", "const h = document.getElementById('h');");
        page.Eval("(() => { for (let i = 0; i < 20000; i++) h.append('ab'); h.normalize(); })()");
        Assert.Equal("1 40000", page.Eval("h.childNodes.length + ' ' + h.firstChild.length"));
    }
}
