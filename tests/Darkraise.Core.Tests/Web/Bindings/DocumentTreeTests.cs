using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// The node tree of the DOM surface: interfaces, wrappers, navigation, mutation and its errors, text, clones and the
// live and static lists.
[Trait("Category", "Webview")]
public sealed class DocumentTreeTests
{
    private const string Body =
        "<div id=a class='x y'><p id=p1>One</p><!--c--><p id=p2>Two <b>bold</b></p></div><span id=s></span>";

    private const string Names =
        "var a = document.getElementById('a'), p1 = document.getElementById('p1'), p2 = document.getElementById('p2'), s = document.getElementById('s');\n";

    private static Scripted.Page Open(string script = "", WebLimits? limits = null) =>
        Scripted.Open(Body, Names + script, limits: limits);

    // What a browser shows instead of a frame or without scripts is text, whose open tags do not reach past it.
    [Fact]
    public void Fallback_markup_makes_no_elements()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><head><noscript><style>p { color: red }</style></noscript><title>t</title></head>
            <body><iframe><p>a</iframe><noembed><b></noembed><noframes><b></noframes><noscript><p>b</noscript><p id=p>x</p><script>
            const p = document.getElementById('p'), d = document.createElement('div');
            d.innerHTML = '<noscript><i></noscript><u></u>';</script>
            """
        );
        Assert.Equal("BODY rgb(0, 0, 0)", page.Eval("p.parentNode.tagName + ' ' + getComputedStyle(p).color"));
        Assert.Equal(
            "<p>a|<b>|<b>|<p>b",
            page.Eval(
                "['iframe', 'noembed', 'noframes', 'body > noscript'].map(s => document.querySelector(s).innerHTML).join('|')"
            )
        );
        Assert.Equal("t,2,<i>", page.Eval("[document.title, d.children.length, d.firstChild.textContent]"));
    }

    [Fact]
    public void Each_node_has_one_wrapper_with_its_interfaces()
    {
        using Scripted.Page page = Open();
        Assert.Equal("true", page.Eval("document.body === document.body && document.body.firstChild === a"));
        Assert.Equal(
            "true",
            page.Eval(
                "document.body.childNodes === document.body.childNodes && document.body.children === document.body.children"
            )
        );
        Assert.Equal(
            "true",
            page.Eval(
                "a instanceof HTMLElement && a instanceof Element && a instanceof Node && a instanceof EventTarget && !(a instanceof Text)"
            )
        );
        Assert.Equal(
            "true",
            page.Eval("document instanceof HTMLDocument && document instanceof Document && window instanceof EventTarget")
        );
        Assert.Equal(
            "[object HTMLDivElement] [object Text] [object Comment] [object HTMLDocument] [object NodeList] [object HTMLCollection]",
            page.Eval(
                "[a, p1.firstChild, a.childNodes[1], document, a.childNodes, a.children].map(o => Object.prototype.toString.call(o)).join(' ')"
            )
        );
        Assert.Equal("TypeError: Failed to construct 'Node': Illegal constructor", page.Throws("new Node()"));
        Assert.Equal(
            "1 3 8 9 10 11",
            page.Eval(
                "[Node.ELEMENT_NODE, Node.TEXT_NODE, Node.COMMENT_NODE, document.DOCUMENT_NODE, Node.DOCUMENT_TYPE_NODE, Node.DOCUMENT_FRAGMENT_NODE].join(' ')"
            )
        );
        Assert.Equal(
            "x 11 c",
            page.Eval("[new Text('x').data, new DocumentFragment().nodeType, new Comment('c').data].join(' ')")
        );
        Assert.Equal(
            "TypeError: Illegal invocation",
            page.Throws("Object.getOwnPropertyDescriptor(Node.prototype, 'firstChild').get.call({})")
        );
    }

    [Fact]
    public void Nodes_name_and_place_themselves_as_in_a_browser()
    {
        using Scripted.Page page = Open();
        Assert.Equal(
            "1 DIV div|3 #text|8 #comment|9 #document|10 html|11 #document-fragment",
            page.Eval(
                "[a, p1.firstChild, a.childNodes[1], document, document.doctype, document.createDocumentFragment()].map(n => n.nodeType + ' ' + n.nodeName + (n.tagName ? ' ' + n.localName : '')).join('|')"
            )
        );
        Assert.Equal(
            "null #document HTML",
            page.Eval(
                "[document.documentElement.parentElement, document.documentElement.parentNode.nodeName, document.body.parentElement.tagName].map(String).join(' ')"
            )
        );
        Assert.Equal(
            "true true true null c true true null 2 2 3",
            page.Eval(
                "[a.firstElementChild === p1, a.lastElementChild === p2, a.firstChild === p1, p1.previousSibling, p1.nextSibling.data, p1.nextElementSibling === p2, a.childNodes[1].nextElementSibling === p2, p2.nextElementSibling, a.childElementCount, a.children.length, a.childNodes.length].map(String).join(' ')"
            )
        );
        Assert.Equal(
            "true false true true",
            page.Eval("[a.contains(p2.lastChild), p2.contains(a), a.contains(a), a.isConnected].join(' ')")
        );
        Assert.Equal(
            "false DIV null",
            page.Eval(
                "(() => { const d = document.createElement('div'); const e = document.createElement('span'); d.append(e); return [e.isConnected, e.getRootNode().tagName, document.ownerDocument]; })().map(String).join(' ')"
            )
        );
        Assert.Equal("true", page.Eval("a.ownerDocument === document && a.getRootNode() === document"));
    }

    [Fact]
    public void Mutations_move_nodes_and_are_laid_out()
    {
        using Scripted.Page page = Open(
            """
            const d = document.createElement('DIV');
            d.appendChild(document.createTextNode('made'));
            document.body.insertBefore(d, null);
            s.appendChild(p1);
            a.prepend('first ', document.createElement('i'));
            a.append('last');
            p2.before('b1', 'b2');
            p2.after(document.createElement('hr'));
            document.body.replaceChild(document.createElement('em'), s);
            """
        );
        Assert.Equal("DIV,EM,SCRIPT,DIV", page.Eval("Array.from(document.body.children, e => e.tagName).join()"));
        Assert.Equal("first |I|c|b1|b2|P|HR|last", page.Eval("Array.from(a.childNodes, n => n.tagName || n.data).join('|')"));
        Assert.Equal("made", page.Eval("document.body.children[3].textContent"));
        page.View.Update();
        Assert.NotNull(page.View.Layout!.BorderBox(page.View.Document!.Body!.Children.ElementAt(3)));

        Assert.Equal(
            "x|y 0",
            page.Eval(
                "(() => { const f = document.createDocumentFragment(); f.append('x', 'y'); a.replaceChildren(f); return Array.from(a.childNodes, n => n.data).join('|') + ' ' + f.childNodes.length; })()"
            )
        );
        Assert.Equal(
            "true 0",
            page.Eval(
                "(() => { const e = a.firstChild; const r = a.removeChild(e); return [r === e, (e.remove(), 0)]; })().join(' ')"
            )
        );
        Assert.Equal(
            "DIV tail",
            page.Eval(
                "(() => { const e = document.body.children[1]; const w = document.createElement('u'); e.replaceWith(w, 'tail'); return w.previousElementSibling.tagName + ' ' + w.nextSibling.data; })()"
            )
        );
        Assert.Equal("true", page.Eval("(() => { const n = a.firstChild; a.insertBefore(n, n); return a.firstChild === n; })()"));
    }

    [Fact]
    public void Invalid_mutations_throw_what_chrome_throws()
    {
        using Scripted.Page page = Open();
        Assert.Equal(
            "HierarchyRequestError: Failed to execute 'appendChild' on 'Node': The new child element contains the parent.",
            page.Throws("p1.appendChild(a)")
        );
        Assert.Equal(
            "NotFoundError: Failed to execute 'removeChild' on 'Node': The node to be removed is not a child of this node.",
            page.Throws("a.removeChild(s)")
        );
        Assert.Equal(
            "NotFoundError: Failed to execute 'insertBefore' on 'Node': The node before which the new node is to be inserted is not a child of this node.",
            page.Throws("a.insertBefore(document.createElement('i'), s)")
        );
        Assert.Equal(
            "HierarchyRequestError: Failed to execute 'appendChild' on 'Node': Nodes of type '#text' may not be inserted inside nodes of type '#document'.",
            page.Throws("document.appendChild(document.createTextNode('x'))")
        );
        Assert.Equal(
            "HierarchyRequestError: Failed to execute 'appendChild' on 'Node': Only one element on document allowed.",
            page.Throws("document.appendChild(document.createElement('div'))")
        );
        Assert.Equal(
            "HierarchyRequestError: Failed to execute 'appendChild' on 'Node': This node type does not support this method.",
            page.Throws("p1.firstChild.appendChild(document.createElement('i'))")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'appendChild' on 'Node': parameter 1 is not of type 'Node'.",
            page.Throws("a.appendChild('x')")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'appendChild' on 'Node': 1 argument required, but only 0 present.",
            page.Throws("a.appendChild()")
        );
        Assert.Equal(
            "[object DOMException] HierarchyRequestError 3 8",
            page.Eval(
                "(() => { const r = []; try { p1.appendChild(a); } catch (e) { r.push(Object.prototype.toString.call(e), e.name, e.code); } try { a.removeChild(s); } catch (e) { r.push(e.code); } return r.join(' '); })()"
            )
        );
        Assert.Equal("2", page.Eval("a.children.length"));
    }

    [Fact]
    public void Text_content_reads_and_replaces()
    {
        using Scripted.Page page = Open();
        Assert.Equal("OneTwo bold", page.Eval("a.textContent"));
        Assert.Equal(
            "null c 3",
            page.Eval("[document.textContent, a.childNodes[1].nodeValue, p1.firstChild.length].map(String).join(' ')")
        );
        Assert.Equal(
            "<b>x</b>|1|null",
            page.Eval(
                "(() => { p2.textContent = '<b>x</b>'; return [p2.firstChild.data, p2.childNodes.length, p2.firstElementChild]; })().map(String).join('|')"
            )
        );
        Assert.Equal("0", page.Eval("(() => { p2.textContent = ''; return p2.childNodes.length; })()"));
        Assert.Equal("0", page.Eval("(() => { p1.textContent = null; return p1.childNodes.length; })()"));
        Assert.Equal(
            "new",
            page.Eval(
                "(() => { const t = s.appendChild(document.createTextNode('old')); t.data = 'new'; return s.textContent; })()"
            )
        );
        Assert.Equal("null", page.Eval("(() => { a.nodeValue = 'ignored'; return a.nodeValue; })()"));
        page.View.Update();
        Assert.Contains(page.View.Frame!.Items.OfType<Darkraise.Layout.Painting.TextRunItem>(), run => run.Text == "new");
    }

    [Fact]
    public void Clones_are_shallow_or_deep_and_detached()
    {
        using Scripted.Page page = Open();
        Assert.Equal(
            "DIV 0 null",
            page.Eval(
                "(() => { const c = a.cloneNode(); return [c.tagName, c.childNodes.length, c.parentNode]; })().map(String).join(' ')"
            )
        );
        Assert.Equal(
            "3 OneTwo bold false true",
            page.Eval(
                "(() => { const c = a.cloneNode(true); return [c.childNodes.length, c.textContent, c.isConnected, c.firstChild !== p1]; })().join(' ')"
            )
        );
        Assert.Equal(
            "NotSupportedError: Failed to execute 'cloneNode' on 'Node': Documents cannot be cloned.",
            page.Throws("document.cloneNode()")
        );
    }

    [Fact]
    public void Live_lists_follow_the_document_and_static_ones_do_not()
    {
        using Scripted.Page page = Open(
            "var nodes = a.childNodes, kids = a.children, ps = document.getElementsByTagName('P'), found = document.querySelectorAll('p');"
        );
        Assert.Equal("3 2 2 2", page.Eval("[nodes.length, kids.length, ps.length, found.length].join(' ')"));
        Assert.Equal(
            "4 3 3 2",
            page.Eval("(a.append(document.createElement('p')), [nodes.length, kids.length, ps.length, found.length].join(' '))")
        );
        Assert.Equal(
            "One,Two bold,|One,Two bold|P|undefined|null|Two bold",
            page.Eval(
                "[Array.from(kids, e => e.textContent).join(), [...found].map(e => e.textContent).join(), found.item(0).tagName, found[9], found.item(9), kids.namedItem('p2').textContent].map(String).join('|')"
            )
        );
        Assert.Equal(
            "0:One 1:Two bold|0,1|true",
            page.Eval(
                "(() => { const r = []; found.forEach((e, i) => r.push(i + ':' + e.textContent)); return [r.join(' '), [...found.keys()].join(), NodeList.prototype.forEach === Array.prototype.forEach]; })().join('|')"
            )
        );
        Assert.Equal(
            "0,1|false|1",
            page.Eval("[Object.keys(found).join(), delete found[0], (found[0] = 5, found[0] === 5 ? 0 : 1)].join('|')")
        );
    }

    [Fact]
    public void Nodes_scripts_make_are_counted_while_made_and_while_held()
    {
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxTaskAllocation = 8 * 1024 * 1024 } };
        using Scripted.Page page = Open("for (;;) document.createElement('div');", limits);
        PageReportItem limit = Assert.Single(page.ScriptIssues);
        Assert.Equal((PageIssueKind.Limit, "The script allocated more than 8 MiB in one task"), (limit.Kind, limit.Message));

        Darkraise.Scripting.Runtime.Heap heap = page.View.Dom!.Realm.Heap;
        long before = heap.LiveBytes();
        page.Eval(
            "(() => { window.kept = []; for (let i = 0; i < 500; i++) { const d = document.createElement('div'); d.appendChild(document.createTextNode('x'.repeat(1000))); kept.push(d.cloneNode(true)); } return 0; })()"
        );
        Assert.InRange(heap.LiveBytes() - before, 500L * 2000, long.MaxValue);
    }
}
