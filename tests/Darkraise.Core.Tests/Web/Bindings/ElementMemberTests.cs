namespace Darkraise.Tests.Web.Bindings;

// Attributes, classes, data, markup and templates. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementMemberTests
{
    [Theory]
    [InlineData("m.id + '|' + m.className + '|' + m.classList.length + '|' + m.classList", "m|card wide  card|2|card wide  card")]
    [InlineData("(m.id = 'q', m.getAttribute('id') + document.querySelector('#q').tagName)", "qMAIN")]
    [InlineData("[m.getAttribute('nope'), m.hasAttribute('CLASS'), m.getAttribute('CLASS')].join()", ",true,card wide  card")]
    [InlineData("(m.setAttribute('Data-Y', 5), m.getAttributeNames().join())", "id,class,data-full-name,data-x,data-y")]
    [InlineData(
        "[m.toggleAttribute('hidden'), m.hidden, m.toggleAttribute('hidden', true), m.toggleAttribute('hidden', false), m.hidden].join()",
        "true,true,true,false,false"
    )]
    [InlineData(
        "[m.toggleAttribute('hidden', undefined), m.toggleAttribute('hidden', undefined), m.toggleAttribute('hidden', null)].join()",
        "true,false,false"
    )]
    [InlineData(
        "m.setAttribute('', 'x')",
        "!InvalidCharacterError: Failed to execute 'setAttribute' on 'Element': '' is not a valid attribute name."
    )]
    [InlineData(
        "m.setAttribute('a b', 'x')",
        "!InvalidCharacterError: Failed to execute 'setAttribute' on 'Element': 'a b' is not a valid attribute name."
    )]
    [InlineData(
        "m.setAttribute('x')",
        "!TypeError: Failed to execute 'setAttribute' on 'Element': 2 arguments required, but only 1 present."
    )]
    [InlineData("(m.removeAttribute('data-x'), m.dataset.x + '|' + Object.keys(m.dataset))", "undefined|fullName")]
    [InlineData(
        "[m.dataset.fullName, 'fullName' in m.dataset, m.dataset.nope, delete m.dataset.fullName, m.hasAttribute('data-full-name')].join()",
        "Ada,true,,true,false"
    )]
    [InlineData(
        "(m.dataset.fooBar = 7, m.outerHTML.slice(0, 80))",
        "<main id=\"m\" class=\"card wide  card\" data-full-name=\"Ada\" data-x=\"1\" data-foo-ba"
    )]
    [InlineData(
        "m.dataset['a-b'] = 1",
        "!SyntaxError: Failed to set a named property 'a-b' on 'DOMStringMap': 'a-b' is not a valid property name."
    )]
    [InlineData("JSON.stringify(m.dataset)", "{\"fullName\":\"Ada\",\"x\":\"1\"}")]
    [InlineData("(m.classList.add('a', 'b', 'a'), m.className)", "card wide a b")]
    [InlineData("(m.classList.remove('card', 'zzz'), m.className)", "wide")]
    [InlineData(
        "[m.classList.toggle('wide'), m.classList.toggle('wide'), m.classList.toggle('wide', true), m.classList.toggle('n', false), m.className].join()",
        "false,true,true,false,card wide"
    )]
    [InlineData("[m.classList.replace('wide', 'w2'), m.classList.replace('no', 'x'), m.className].join()", "true,false,card w2")]
    [InlineData(
        "[m.classList.contains('card'), m.classList[0], m.classList[9], m.classList.item(1), m.classList.item(9), m.classList.value].join()",
        "true,card,,wide,,card wide  card"
    )]
    [InlineData("[...m.classList].join() + Array.from(m.classList.entries()).join()", "card,wide0,card,1,wide")]
    [InlineData(
        "m.classList.add('')",
        "!SyntaxError: Failed to execute 'add' on 'DOMTokenList': The token provided must not be empty."
    )]
    [InlineData(
        "m.classList.add('a b')",
        "!InvalidCharacterError: Failed to execute 'add' on 'DOMTokenList': The token provided ('a b') contains HTML space characters, which are not valid in tokens."
    )]
    [InlineData("m.classList === m.classList && m.dataset === m.dataset && m.style === m.style", "true")]
    [InlineData("(m.classList = 'z y', m.className)", "z y")]
    [InlineData("p.innerHTML", "a &amp; b<br>c")]
    [InlineData("p.outerHTML", "<p id=\"p\" title=\"t\">a &amp; b<br>c</p>")]
    [InlineData("m.innerHTML", "<p id=\"p\" title=\"t\">a &amp; b<br>c</p><!--note-->")]
    [InlineData("(p.innerHTML = '<b>x</b>&lt;y', p.childNodes.length + p.textContent)", "2x<y")]
    [InlineData("(p.innerHTML = null, p.childNodes.length)", "0")]
    [InlineData("(p.innerHTML = '<svg><col>a<g/></svg><hr>b', p.innerHTML)", "<svg><col>a<g></g></col></svg><hr>b")]
    [InlineData(
        "(m.innerHTML = '<script>window.ran = 1<\\/script><i>1</i>', String(window.ran) + m.children.length)",
        "undefined2"
    )]
    [InlineData(
        "(() => { const e = document.createElement('style'); e.textContent = '</style>&<'; return e.outerHTML + e.innerHTML })()",
        "<style></style>&<</style></style>&<"
    )]
    [InlineData(
        "(() => { const e = document.createElement('p'); e.title = '\"<>&\\u00a0'; e.textContent = '\"<>&\\u00a0'; return e.outerHTML })()",
        "<p title=\"&quot;&lt;&gt;&amp;&nbsp;\">\"&lt;&gt;&amp;&nbsp;</p>"
    )]
    [InlineData(
        "(() => { const e = document.createElement('table'); e.innerHTML = '<tr><td>x</td></tr>'; return e.innerHTML })()",
        "<tbody><tr><td>x</td></tr></tbody>"
    )]
    [InlineData(
        "(p.insertAdjacentHTML('beforebegin', '<u>1</u>'), p.insertAdjacentHTML('AfterBegin', '<u>2</u>'), p.insertAdjacentHTML('beforeend', '<u>3</u>'), p.insertAdjacentHTML('afterend', '<u>4</u>'), m.innerHTML)",
        "<u>1</u><p id=\"p\" title=\"t\"><u>2</u>a &amp; b<br>c<u>3</u></p><u>4</u><!--note-->"
    )]
    [InlineData(
        "p.insertAdjacentHTML('middle', 'x')",
        "!SyntaxError: Failed to execute 'insertAdjacentHTML' on 'Element': The value provided ('middle') is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'."
    )]
    [InlineData(
        "document.createElement('p').insertAdjacentHTML('afterend', 'x')",
        "!NoModificationAllowedError: Failed to execute 'insertAdjacentHTML' on 'Element': The element has no parent."
    )]
    [InlineData("(p.outerHTML = '<s>1</s><s>2</s>', m.innerHTML)", "<s>1</s><s>2</s><!--note-->")]
    [InlineData(
        "document.documentElement.outerHTML = 'x'",
        "!NoModificationAllowedError: Failed to set the 'outerHTML' property on 'Element': This element's parent is a Document, which may not be modified."
    )]
    [InlineData("(p.innerText = 'x', p.textContent)", "x")]
    [InlineData(
        "[p.title, p.lang, p.dir, p.tabIndex, a.tabIndex, t.tabIndex, (p.tabIndex = 3, p.getAttribute('tabindex'))].join('|')",
        "t|||-1|0|0|3"
    )]
    [InlineData(
        "tpl.innerHTML + tpl.content.childNodes.length + tpl.content.firstChild.tagName + tpl.childNodes.length",
        "<li>item</li>1LI0"
    )]
    [InlineData("(tpl.innerHTML = '<td>1</td>', tpl.content.firstChild.tagName + tpl.content.nodeName)", "TD#document-fragment")]
    [InlineData("tpl.content.cloneNode(true).firstChild.textContent", "item")]
    [InlineData("tpl.cloneNode(true).content.childNodes.length", "1")]
    [InlineData(
        "Object.prototype.toString.call(t) + Object.prototype.toString.call(m) + Object.prototype.toString.call(m.classList) + Object.prototype.toString.call(m.dataset) + Object.prototype.toString.call(m.style) + Object.prototype.toString.call(localStorage)",
        "[object HTMLInputElement][object HTMLElement][object DOMTokenList][object DOMStringMap][object CSSStyleDeclaration][object Storage]"
    )]
    [InlineData("(location.hash = 'a b\"\u00e9', location.hash)", "#a%20b%22%C3%A9")]
    [InlineData("(location.hash = '#', location.hash + '|')", "|")]
    [InlineData(
        "JSON.stringify(document.createElement('p').getBoundingClientRect())",
        "{\"x\":0,\"y\":0,\"width\":0,\"height\":0,\"top\":0,\"right\":0,\"bottom\":0,\"left\":0}"
    )]
    [InlineData(
        "(l => [l.crossOrigin, l.crossOrigin = 'Use-Credentials', l.crossOrigin, l.crossOrigin = 'x', l.crossOrigin, (l.crossOrigin = null, l.outerHTML)].join('|'))(document.createElement('script'))",
        "|Use-Credentials|use-credentials|x|anonymous|<script></script>"
    )]
    [InlineData(
        "(l => (l.relList.add('icon', 'x'), l.fetchPriority = 'no', l.referrerPolicy = 'no-referrer', [l.rel, l.relList.supports('icon'), l.relList === l.relList, l.fetchPriority, l.referrerPolicy, l.integrity].join('|')))(document.createElement('link'))",
        "icon x|true|true|auto|no-referrer|"
    )]
    [InlineData(
        "(f => ['allow-scripts', 'ALLOW-SAME-ORIGIN', 'allow-x'].map(t => f.sandbox.supports(t)))(document.createElement('iframe'))",
        "true,true,false"
    )]
    [InlineData(
        "(r => [r.x, r.y, r.width, r.height])(document.createElementNS('http://www.w3.org/2000/svg', 'svg').createSVGRect())",
        "0,0,0,0"
    )]
    [InlineData(
        "(a => (a.relList = 'noopener', a.rel + a.relList.supports('noopener') + a.relList.supports('icon')))(document.createElement('a'))",
        "noopenertruefalse"
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }

    // Chrome 150's answers for the same page.
    [Theory]
    [InlineData(
        "d.innerHTML",
        "<svg viewBox=\"0 0 1 1\"><title>t</title><linearGradient id=\"g\" gradientUnits=\"userSpaceOnUse\"></linearGradient><foreignObject><p>q</p></foreignObject></svg><p id=\"h\" viewbox=\"1\"></p>"
    )]
    [InlineData(
        "[g.tagName, g.nodeName, g.localName, g.getAttributeNames()].join()",
        "linearGradient,linearGradient,linearGradient,id,gradientUnits"
    )]
    [InlineData(
        "[g.parentNode.tagName, d.querySelector('p').tagName, d.querySelector('title').tagName, h.tagName].join()",
        "svg,P,title,P"
    )]
    [InlineData(
        "(g.remove(), g.tagName + g.outerHTML)",
        "linearGradient<linearGradient id=\"g\" gradientUnits=\"userSpaceOnUse\"></linearGradient>"
    )]
    [InlineData(
        "[g.cloneNode().tagName, document.createElement('linearGradient').tagName].join()",
        "linearGradient,LINEARGRADIENT"
    )]
    [InlineData("(g.innerHTML = '<stop/>', g.firstChild.tagName + g.getAttribute('gradientUnits'))", "stopuserSpaceOnUse")]
    public void Svg_elements_keep_their_names(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d><svg viewBox='0 0 1 1'><title>t</title><linearGradient id=g gradientUnits=userSpaceOnUse></linearGradient><foreignObject><p>q</p></foreignObject></svg><p id=h viewBox=1></p></div>",
            "var g = document.getElementById('g');"
        );
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }
}
