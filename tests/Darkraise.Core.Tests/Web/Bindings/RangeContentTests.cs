namespace Darkraise.Tests.Web.Bindings;

// What a Range compares, makes and changes, the text methods it works with and getElementsByTagNameNS, as Chrome 150 has them.
[Trait("Category", "Webview")]
public sealed class RangeContentTests
{
    private const string Body =
        "<div id=\"h\"><p id=\"p\">Hello <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note--></div>";

    private const string Names = """
        var r = document.createRange(), h = document.getElementById('h'), p = h.firstChild, b = p.children[0], u = h.children[1];
        const at = () => [r.startContainer.nodeName, r.startOffset, r.endContainer.nodeName, r.endOffset].join();
        const html = (f) => { var d = document.createElement('div'); d.append(f); return d.innerHTML; };
        """;

    [Theory]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(b.firstChild,1);html(r.cloneContents())+'|'+h.innerHTML+'|'+at()",
        "llo <b id=\"b\">b</b>|<p id=\"p\">Hello <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|#text,2,#text,1"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(b.firstChild,1);html(r.extractContents())+'|'+h.innerHTML+'|'+at()",
        "llo <b id=\"b\">b</b>|<p id=\"p\">He<b id=\"b\">ig</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,1"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(b.firstChild,1);r.deleteContents();h.innerHTML+'|'+at()",
        "<p id=\"p\">He<b id=\"b\">ig</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,1"
    )]
    [InlineData(
        "r.setStart(b.firstChild,1);r.setEnd(u.children[1].firstChild,1);html(r.extractContents())+'|'+h.innerHTML+'|'+at()",
        "<p id=\"p\"><b id=\"b\">ig</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul>|<p id=\"p\">Hello <b id=\"b\">b</b></p><ul id=\"u\"><li></li></ul><!--note-->|DIV,1,DIV,1"
    )]
    [InlineData(
        "r.setStart(b.firstChild,1);r.setEnd(u,1);r.deleteContents();h.innerHTML+'|'+at()",
        "<p id=\"p\">Hello <b id=\"b\">b</b></p><ul id=\"u\"><li>2</li></ul><!--note-->|DIV,1,DIV,1"
    )]
    [InlineData(
        "r.setStart(p,1);r.setEnd(p,2);html(r.extractContents())+'|'+h.innerHTML+'|'+at()",
        "<b id=\"b\">big</b>|<p id=\"p\">Hello  world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,1"
    )]
    [InlineData(
        "r.setStart(p,1);r.setEnd(h,3);html(r.extractContents())+'|'+h.innerHTML+'|'+at()",
        "<p id=\"p\"><b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|<p id=\"p\">Hello </p>|DIV,1,DIV,1"
    )]
    [InlineData(
        "r.setStart(p.firstChild,1);r.setEnd(p.firstChild,3);html(r.extractContents())+'|'+h.innerHTML+'|'+at()",
        "el|<p id=\"p\">Hlo <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|#text,1,#text,1"
    )]
    [InlineData(
        "r.setStart(p.firstChild,1);r.setEnd(p.firstChild,3);r.deleteContents();h.innerHTML+'|'+at()",
        "<p id=\"p\">Hlo <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|#text,1,#text,1"
    )]
    [InlineData("r.setStart(h.lastChild,1);r.setEnd(h.lastChild,3);html(r.cloneContents())", "<!--ot-->")]
    [InlineData("r.setStart(p.firstChild,3);html(r.cloneContents())+'|'+r.cloneContents().childNodes.length", "|0")]
    [InlineData(
        "r.setStart(p.firstChild,2);r.insertNode(document.createElement('i'));h.innerHTML+'|'+at()+'|'+p.childNodes.length",
        "<p id=\"p\">He<i></i>llo <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|#text,2,P,2|5"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(p.firstChild,4);r.insertNode(document.createElement('i'));h.innerHTML+'|'+at()+'|'+r",
        "<p id=\"p\">He<i></i>llo <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|#text,2,#text,2|ll"
    )]
    [InlineData(
        "r.setStart(p.firstChild,0);r.insertNode(document.createElement('i'));p.childNodes.length+'|'+at()",
        "5|#text,0,P,2"
    )]
    [InlineData(
        "r.setStart(p,1);r.insertNode(b);h.innerHTML+'|'+at()",
        "<p id=\"p\">Hello <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,2"
    )]
    [InlineData(
        "r.setStart(u,1);var f=document.createDocumentFragment();f.append('x',document.createElement('i'));r.insertNode(f);u.innerHTML+'|'+at()",
        "<li>1</li>x<i></i><li>2</li>|UL,1,UL,3"
    )]
    [InlineData(
        "r.setStart(h.lastChild,1);r.insertNode(document.createElement('i'))",
        "! HierarchyRequestError: Failed to execute 'insertNode' on 'Range': Nodes of type 'I' may not be inserted inside nodes of type '#comment'."
    )]
    [InlineData(
        "r.setStart(b,0);r.insertNode(p)",
        "! HierarchyRequestError: Failed to execute 'insertNode' on 'Range': The new child element contains the parent."
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(p.firstChild,4);r.surroundContents(document.createElement('mark'));h.innerHTML+'|'+at()",
        "<p id=\"p\">He<mark>ll</mark>o <b id=\"b\">big</b> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,2"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(p.lastChild,2);r.surroundContents(document.createElement('mark'));h.innerHTML+'|'+at()",
        "<p id=\"p\">He<mark>llo <b id=\"b\">big</b> w</mark>orld</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,2"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.setEnd(b.firstChild,1);r.surroundContents(document.createElement('mark'))",
        "! InvalidStateError: Failed to execute 'surroundContents' on 'Range': The Range has partially selected a non-Text node."
    )]
    [InlineData(
        "r.selectNode(b);r.surroundContents(document.createTextNode('x'))",
        "! HierarchyRequestError: Failed to execute 'surroundContents' on 'Range': This node type does not support this method."
    )]
    [InlineData(
        "r.selectNode(b);r.surroundContents(document.createDocumentFragment())",
        "! InvalidNodeTypeError: Failed to execute 'surroundContents' on 'Range': The node provided is of type '#document-fragment'."
    )]
    [InlineData(
        "r.selectNode(b);var m=document.createElement('mark');m.innerHTML='old';r.surroundContents(m);h.innerHTML+'|'+at()",
        "<p id=\"p\">Hello <mark><b id=\"b\">big</b></mark> world</p><ul id=\"u\"><li>1</li><li>2</li></ul><!--note-->|P,1,P,2"
    )]
    [InlineData(
        "r.selectNode(b);[r.comparePoint(p,0),r.comparePoint(p,1),r.comparePoint(b.firstChild,1),r.comparePoint(p,2),r.comparePoint(p,3),r.comparePoint(u,0)].join()",
        "-1,0,0,0,1,1"
    )]
    [InlineData(
        "r.selectNode(b);[r.isPointInRange(p,0),r.isPointInRange(p,1),r.isPointInRange(b.firstChild,1),r.isPointInRange(p,3),r.isPointInRange(document.createElement('i'),0)].join()",
        "false,true,true,false,false"
    )]
    [InlineData(
        "r.selectNode(b);r.comparePoint(document.createElement('i'),0)",
        "! WrongDocumentError: Failed to execute 'comparePoint' on 'Range': The node provided and the Range are not in the same tree."
    )]
    [InlineData(
        "r.selectNode(b);r.comparePoint(p,9)",
        "! IndexSizeError: Failed to execute 'comparePoint' on 'Range': There is no child at offset 9."
    )]
    [InlineData(
        "r.selectNode(b);r.isPointInRange(p,9)",
        "! IndexSizeError: Failed to execute 'isPointInRange' on 'Range': There is no child at offset 9."
    )]
    [InlineData(
        "r.selectNode(b);[p,b,b.firstChild,p.firstChild,p.lastChild,u,h,document,document.createElement('i')].map(n=>r.intersectsNode(n)).join()",
        "true,true,true,false,false,false,true,true,false"
    )]
    [InlineData("r.setStart(p,1);[p,b,p.firstChild].map(n=>r.intersectsNode(n)).join()", "true,false,false")]
    [InlineData(
        "r.selectNode(b);var q=document.createRange();q.selectNodeContents(p);[0,1,2,3].map(n=>r.compareBoundaryPoints(n,q)).join()",
        "1,1,-1,-1"
    )]
    [InlineData(
        "r.selectNode(b);[Range.START_TO_START,Range.START_TO_END,r.END_TO_END,Range.END_TO_START].join()+r.compareBoundaryPoints(4,r)",
        "! NotSupportedError: Failed to execute 'compareBoundaryPoints' on 'Range': The comparison method provided must be one of 'START_TO_START', 'START_TO_END', 'END_TO_END', or 'END_TO_START'."
    )]
    [InlineData(
        "r.compareBoundaryPoints(0,{})",
        "! TypeError: Failed to execute 'compareBoundaryPoints' on 'Range': parameter 2 is not of type 'Range'."
    )]
    [InlineData(
        "var q=document.createRange();q.selectNode(document.createElement('div').appendChild(document.createElement('i')));r.compareBoundaryPoints(0,q)",
        "! WrongDocumentError: Failed to execute 'compareBoundaryPoints' on 'Range': The source range is in a different document than this range."
    )]
    [InlineData("r.selectNode(b);html(r.createContextualFragment('<i>1</i><td>2</td>'))", "<i>1</i>2")]
    [InlineData("r.selectNodeContents(u);html(r.createContextualFragment('<li>1<li>2'))", "<li>1</li><li>2</li>")]
    [InlineData(
        "var t=document.createElement('table');t.innerHTML='<tr><td>1</table>';r.selectNodeContents(t.rows[0]);html(r.createContextualFragment('<td>1<td>2'))",
        "<td>1</td><td>2</td>"
    )]
    [InlineData("html(r.createContextualFragment('<body><i>1</i>'))", "<i>1</i>")]
    [InlineData(
        "r.selectNode(b);r.createContextualFragment()",
        "! TypeError: Failed to execute 'createContextualFragment' on 'Range': 1 argument required, but only 0 present."
    )]
    [InlineData("b.firstChild.splitText(1).data+'|'+b.childNodes.length", "ig|2")]
    [InlineData(
        "r.setStart(b.firstChild,1);r.setEnd(b.firstChild,3);b.firstChild.splitText(2);at()+'|'+b.childNodes.length",
        "#text,1,#text,1|2"
    )]
    [InlineData("r.setStart(b,1);b.firstChild.splitText(2);at()", "B,2,B,2")]
    [InlineData(
        "b.firstChild.splitText(4)",
        "! IndexSizeError: Failed to execute 'splitText' on 'Text': The offset 4 is larger than the Text node's length."
    )]
    [InlineData("var t=document.createTextNode('abc');t.splitText(1).data+t.data", "bca")]
    [InlineData(
        "var t=b.firstChild;[t.substringData(1,9),t.appendData('x'),t.insertData(1,'-'),t.deleteData(0,1),t.replaceData(1,1,'II'),t.data].join()",
        "ig,,,,,-IIgx"
    )]
    [InlineData(
        "b.firstChild.insertData(9,'x')",
        "! IndexSizeError: Failed to execute 'insertData' on 'CharacterData': The offset 9 is greater than the node's length (3)."
    )]
    [InlineData(
        "b.firstChild.substringData(-1,2)",
        "! IndexSizeError: Failed to execute 'substringData' on 'CharacterData': The offset 4294967295 is greater than the node's length (3)."
    )]
    [InlineData("b.append('a','b');b.firstChild.wholeText+b.lastChild.wholeText", "bigabbigab")]
    [InlineData("h.lastChild.substringData(1,2)+typeof h.lastChild.splitText", "otundefined")]
    [InlineData(
        "h.getElementsByTagNameNS('*','li').length+','+h.getElementsByTagNameNS('http://www.w3.org/1999/xhtml','*').length+','+h.getElementsByTagNameNS(null,'li').length+','+h.getElementsByTagNameNS('','p').length",
        "2,5,0,0"
    )]
    [InlineData(
        "h.innerHTML='<svg><path/><linearGradient/></svg>';[h.getElementsByTagNameNS('http://www.w3.org/2000/svg','*').length,h.getElementsByTagNameNS('http://www.w3.org/2000/svg','linearGradient').length,document.getElementsByTagNameNS('http://www.w3.org/2000/svg','path')[0].localName].join()",
        "3,1,path"
    )]
    [InlineData(
        "r.selectNode(b);r.getClientRects().length+','+(r.getClientRects()[0].width==b.getBoundingClientRect().width)",
        "2,true"
    )]
    [InlineData("r.setStart(b.firstChild,1);r.getClientRects().length+','+r.getClientRects().item(1)", "1,null")]
    [InlineData(
        "h.innerHTML='aaaa <b>bbbb</b> cc<div>dd<i>ee</i></div>ff';r.selectNodeContents(h);var U=[...r.getClientRects()],D=h.children[1].getBoundingClientRect().width;U.map(q=>q.width==D?'div':Math.round(q.width/U.at(-1).width*2)).join()",
        "5,4,4,3,div,2,2,2"
    )]
    [InlineData(
        "h.innerHTML='<div style=\"width:0\">xx<b>aa bbb</b>c</div>';r.selectNode(h.querySelector('b'));var U=[...r.getClientRects()];U.map(q=>(q.top>U[0].top)+':'+Math.round(q.width*2/U[0].width)).join()",
        "false:2,true:3,false:2,true:3"
    )]
    [InlineData(
        "h.innerHTML='<b><i>a</i></b><b>c</b>';r.selectNodeContents(h);var U=[...r.getClientRects()];U.map(q=>q.left>U[0].left).join()",
        "false,false,true,true"
    )]
    [InlineData(
        "r.setStart(p.firstChild,2);r.collapse(true);r.insertNode(document.createDocumentFragment());at()+','+p.childNodes.length",
        "#text,2,P,1,4"
    )]
    [InlineData("r.setStart(h,1);r.setEnd(h,2);r.insertNode(u);at()", "DIV,1,DIV,2")]
    [InlineData("r.setStart(h,0);r.collapse(true);r.insertNode(document.createDocumentFragment());at()", "DIV,0,DIV,0")]
    [InlineData("Object.prototype.toString.call(r.getClientRects())", "[object DOMRectList]")]
    [InlineData("typeof reportError+reportError.length", "function1")]
    public void A_script_gets_what_Chrome_gives(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body);
        string script =
            $"(() => {{ try {{ {Names} {(source.Contains(';') ? source.Insert(source.LastIndexOf(';') + 1, "return ") : "return " + source)} }} catch (e) {{ return `! ${{e.name}}: ${{e.message}}`; }} }})()";
        Assert.Equal(expected, page.Eval(script));
    }
}
