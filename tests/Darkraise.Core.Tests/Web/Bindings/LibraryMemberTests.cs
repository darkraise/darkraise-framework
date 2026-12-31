using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Members that libraries call while they load or mount, with what Chrome 150 answers.
[Trait("Category", "Webview")]
public sealed class LibraryMemberTests
{
    private static string Eval(string body, string script)
    {
        using Scripted.Page page = Scripted.Open(body);
        return page.Eval($"(() => {{ {script} }})()");
    }

    [Theory]
    [InlineData("document.createElement('div') instanceof HTMLDivElement", "true")]
    [InlineData(
        "[...'html,head,body,span,p,h3,ul,pre,q,br,hr,meta,title,canvas,video,source,time'.split(',')].map ? ['span','p','h3','ul','video','col'].map(t => document.createElement(t).constructor.name).join() : 0",
        "HTMLSpanElement,HTMLParagraphElement,HTMLHeadingElement,HTMLUListElement,HTMLVideoElement,HTMLTableColElement"
    )]
    [InlineData("document.createElement('video') instanceof HTMLMediaElement", "true")]
    [InlineData("Object.prototype.toString.call(document.createElement('div'))", "[object HTMLDivElement]")]
    [InlineData(
        "(s => [s instanceof SVGElement, s instanceof SVGGraphicsElement, s instanceof HTMLElement, s.constructor.name, typeof s.style, typeof s.focus, s.onclick, typeof s.offsetWidth].join())(document.querySelector('svg'))",
        "true,true,false,SVGSVGElement,object,function,,undefined"
    )]
    [InlineData(
        "(s => [s.constructor.name, s instanceof SVGGraphicsElement].join())(document.createElementNS('http://www.w3.org/2000/svg', 'linearGradient'))",
        "SVGElement,false"
    )]
    [InlineData(
        "typeof ShadowRoot + (document.body instanceof ShadowRoot) + (document.createDocumentFragment() instanceof ShadowRoot)",
        "functionfalsefalse"
    )]
    [InlineData("(m => m.name + m.content)(Object.assign(document.createElement('meta'), { name: 'a', content: 'b' }))", "ab")]
    public void An_element_has_its_interface(string script, string expected) =>
        Assert.Equal(expected, Eval("<svg width=5 height=5><rect width=5 height=5 /></svg>", "return " + script));

    private const string Attributed = "<div id=a class='x y' data-n=1></div><svg id=s viewBox='0 0 1 1'></svg>";

    [Theory]
    [InlineData(
        "const a = document.querySelector('#a').attributes; return [a.length, a[0].name, a.item(1).value, a['data-n'].value, a.getNamedItem('CLASS').nodeType, a.getNamedItem('zz'), [...a].map(x => x.name)].join('|')",
        "3|id|x y|1|2||id,class,data-n"
    )]
    [InlineData(
        "const e = document.querySelector('#a'); const n = e.getAttributeNode('id'); n.value = 'b'; const same = n === e.attributes[0]; e.removeAttribute('id'); return [same, e.id, n.value, n.ownerElement, n instanceof Attr, n instanceof Node].join('|')",
        "true||b||true|true"
    )]
    [InlineData(
        "const e = document.querySelector('#a'); const n = document.createAttribute('Title'); n.value = 't'; const was = e.setAttributeNode(n); return [was, e.title, e.attributes.length, e.attributes.removeNamedItem('title') === n, e.hasAttribute('title')].join('|')",
        "|t|4|true|false"
    )]
    [InlineData(
        "const e = document.querySelector('#a'); try { document.querySelector('#s').setAttributeNode(e.attributes[0]) } catch (x) { return x.name }",
        "InUseAttributeError"
    )]
    [InlineData(
        "try { document.querySelector('#a').attributes.removeNamedItem('q') } catch (x) { return x.name }",
        "NotFoundError"
    )]
    [InlineData(
        "return Object.keys(document.querySelector('#a').attributes) + '|' + document.querySelector('#s').attributes[1].name + '|' + Array.from(document.querySelector('#s').attributes, a => a.nodeName)",
        "0,1,2|viewBox|id,viewBox"
    )]
    [InlineData(
        "const e = document.querySelector('#a'); for (const { name } of [...e.attributes]) e.removeAttribute(name); return e.outerHTML",
        "<div></div>"
    )]
    public void An_elements_attributes_are_nodes(string script, string expected) =>
        Assert.Equal(expected, Eval(Attributed, script));

    [Theory]
    [InlineData(
        "const e = document.createEvent('HTMLEvents'); e.initEvent('go', true, true); let seen; document.body.addEventListener('go', x => { seen = x.type + x.bubbles + (x === e); x.preventDefault() }); const p = document.querySelector('p'); return [p.dispatchEvent(e), seen].join()",
        "false,gotruetrue"
    )]
    [InlineData(
        "const e = document.createEvent('CustomEvent'); e.initCustomEvent('c', false, false, { a: 1 }); return [e.type, e.detail.a, e instanceof CustomEvent].join()",
        "c,1,true"
    )]
    [InlineData(
        "const e = document.createEvent('MouseEvents'); e.initMouseEvent('click', true, true, window, 0, 1, 2, 3, 4, true, false, false, false, 1, null); return [e.clientX, e.clientY, e.ctrlKey, e.button, e.view === window].join()",
        "3,4,true,1,true"
    )]
    [InlineData("try { document.dispatchEvent(document.createEvent('Event')) } catch (x) { return x.name }", "InvalidStateError")]
    [InlineData("try { document.createEvent('Nothing') } catch (x) { return x.name }", "NotSupportedError")]
    public void An_event_is_made_in_the_old_way(string script, string expected) =>
        Assert.Equal(expected, Eval("<p>a</p>", script));

    private const string Tree = "<div id=r><p>one<b>two</b></p><!--c--><ul><li>three</li><li>four</li></ul></div>";

    [Theory]
    [InlineData(
        "const w = document.createTreeWalker(r, NodeFilter.SHOW_TEXT); const s = []; while (w.nextNode()) s.push(w.currentNode.data); while (w.previousNode()) s.push(w.currentNode.data); return s.join()",
        "one,two,three,four,three,two,one"
    )]
    [InlineData(
        "const w = document.createTreeWalker(r, NodeFilter.SHOW_ELEMENT, { acceptNode: n => n.localName === 'ul' ? NodeFilter.FILTER_REJECT : n.localName === 'p' ? NodeFilter.FILTER_SKIP : 1 }); const s = []; while (w.nextNode()) s.push(w.currentNode.localName); return s.join()",
        "b"
    )]
    [InlineData(
        "const w = document.createTreeWalker(r, 1); return [w.firstChild(), w.nextSibling(), w.lastChild(), w.nextSibling(), w.previousSibling(), w.parentNode(), w.parentNode(), w.parentNode(), w.currentNode].map(n => n && n.localName).join()",
        "p,ul,li,,li,ul,div,,div"
    )]
    [InlineData(
        "const w = document.createTreeWalker(r, 129, null); const s = []; let n; while (n = w.nextNode()) s.push(n.nodeName); return s.join() + w.whatToShow + (w.root === r)",
        "P,B,#comment,UL,LI,LI129true"
    )]
    [InlineData(
        "const i = document.createNodeIterator(r, 4); const s = []; let n; while (n = i.nextNode()) s.push(n.data); while (n = i.previousNode()) s.push(n.data); return s.join()",
        "one,two,three,four,four,three,two,one"
    )]
    [InlineData(
        "const i = document.createNodeIterator(r, 1); const s = []; let n; while (n = i.nextNode()) { s.push(n.localName); if (n.localName === 'p' || n.localName === 'li') n.remove(); } return s.join() + '|' + r.innerHTML",
        "div,p,ul,li,li|<!--c--><ul></ul>"
    )]
    [InlineData(
        "const d = new DOMParser().parseFromString('<i>1</i><script>2</scr' + 'ipt><u>3</u>', 'text/html'); const i = d.createNodeIterator(d.body, 1); const s = []; let n; while (n = i.nextNode()) { s.push(n.localName); if (n.localName === 'script') n.parentNode.removeChild(n); } return s.join() + '|' + d.body.innerHTML",
        "body,i,script,u|<i>1</i><u>3</u>"
    )]
    [InlineData(
        "const w = document.createTreeWalker(r, 1, () => w.nextNode()); try { w.nextNode() } catch (e) { return e.name }",
        "InvalidStateError"
    )]
    public void A_tree_is_walked_with_a_filter(string script, string expected) =>
        Assert.Equal(expected, Eval(Tree, "const r = document.querySelector('#r'); " + script));

    private const string Marked =
        "<main><div id=a hx-on:click=1></div><div id=b data-x=1><b hx-on-load=2>t</b></div><p id=c>two</p><p>three</p></main>";

    [Theory]
    [InlineData(
        "const f = new XPathEvaluator().createExpression('.//*[@*[ starts-with(name(), \"hx-on:\") or starts-with(name(), \"data-hx-on:\") or starts-with(name(), \"hx-on-\") or starts-with(name(), \"data-hx-on-\") ]]').evaluate(document.body); const s = []; let n; while (n = f.iterateNext()) s.push(n.localName + n.id); return s.join()",
        "diva,b"
    )]
    [InlineData(
        "return document.evaluate('//p[2]', document, null, XPathResult.FIRST_ORDERED_NODE_TYPE, null).singleNodeValue.textContent",
        "three"
    )]
    [InlineData(
        "return document.evaluate('count(//p)', document).numberValue + document.evaluate('string(//p[@id=\"c\"])', document, null, 2).stringValue + document.evaluate('//table', document, null, 3).booleanValue",
        "2twofalse"
    )]
    [InlineData(
        "const s = document.evaluate('//div/@id', document, null, 7); return s.snapshotLength + s.snapshotItem(1).value + (s.snapshotItem(1) instanceof Attr) + s.snapshotItem(2)",
        "2btruenull"
    )]
    [InlineData(
        "const s = document.evaluate('//p', document); document.body.append('x'); try { s.iterateNext() } catch (e) { return e.name }",
        "InvalidStateError"
    )]
    [InlineData(
        "return document.evaluate('ancestor::main', document.querySelector('b'), null, 9).singleNodeValue.localName",
        "main"
    )]
    [InlineData(
        "return ['//[', 'foo()', '$v', 'x:y', 'document(1)'].map(x => { try { document.evaluate(x, document) } catch (e) { return e.name } }).join()",
        "SyntaxError,SyntaxError,SyntaxError,NamespaceError,SyntaxError"
    )]
    public void An_expression_finds_nodes(string script, string expected) => Assert.Equal(expected, Eval(Marked, script));

    [Fact]
    public void An_expression_without_an_end_is_stopped()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><div>"
                + string.Concat(Enumerable.Repeat("<p>a</p>", 400))
                + "</div><script>document.evaluate('count(//*[count(//*[count(//*[count(//*) > 1]) > 1]) > 1])', document); console.log('done')</script>",
            host: new ManualWebHost { AdvancePerCheck = TimeSpan.FromMilliseconds(10) }
        );
        Assert.Empty(page.Log);
        Assert.NotEmpty(page.ScriptIssues);
    }

    [Fact]
    public void An_inline_element_has_a_box_for_each_line()
    {
        using Scripted.Page page = Scripted.Open(
            "<div style='width:60px;font-size:10px;line-height:20px'><span>aaaa bbbb cccc</span><p style='width:30px'>x</p></div>"
        );
        Assert.Equal(
            "3 1 0",
            page.Eval(
                "[document.querySelector('span').getClientRects().length, document.querySelector('p').getClientRects()[0].width / 30, document.createElement('p').getClientRects().length].join(' ')"
            )
        );
        Assert.Equal(
            "20,20",
            page.Eval(
                "(r => [r[1].top - r[0].top, r.item(2).top - r[1].top].join())(document.querySelector('span').getClientRects())"
            )
        );
    }

    // What a script hangs on an attribute's node counts to its memory.
    [Fact]
    public void An_attributes_node_counts_to_the_memory()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=a></div>",
            "const held = document.querySelector('#a').attributes[0]; held.all = []; for (;;) held.all.push('x'.repeat(100000) + held.all.length);",
            limits: new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 16 << 20 } }
        );
        Assert.NotEmpty(page.ScriptIssues);
    }
}
