using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// getSelection and Range, with Chrome's answers.
[Trait("Category", "Webview")]
public class SelectionTests
{
    private const string Body =
        "<style>body{margin:0;font:16px/20px WebBox}p{margin:0}b{font-weight:400}</style>"
        + "<p id=a>one <b id=b>two</b> three</p><p id=c>four</p><p id=e></p><p id=w style='width:100px'>aaaa bbbb cccc</p>"
        + "<p id=t style='width:100px;transform:translate(30px,10px)'>tttt</p>";

    private const string Script = """
        const $ = (i) => document.getElementById(i), S = getSelection(), r = document.createRange();
        const A = $('a').firstChild, B = $('b').firstChild, C = $('c').firstChild;
        const n = (x) => x === null ? 'null' : x.nodeType === 3 ? `"${x.data}"` : x.id || x.nodeName;
        const st = () => [n(S.anchorNode), S.anchorOffset, n(S.focusNode), S.focusOffset, S.isCollapsed, S.rangeCount, S.type, JSON.stringify(S.toString())].join(' ');
        const rs = (r) => [n(r.startContainer), r.startOffset, n(r.endContainer), r.endOffset, r.collapsed, n(r.commonAncestorContainer), JSON.stringify(r.toString())].join(' ');
        const box = () => { const q = r.getBoundingClientRect(); return [q.x, q.y, q.width, q.height].join(); };
        """;

    [Theory]
    [InlineData("", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.selectAllChildren($('a'))", "a 0 a 3 false 1 Range \"one two three\"")]
    [InlineData("S.selectAllChildren($('b'))", "b 0 b 1 false 1 Range \"two\"")]
    [InlineData("S.selectAllChildren($('e'))", "e 0 e 0 true 1 Caret \"\"")]
    [InlineData("S.selectAllChildren($('b')); S.removeAllRanges()", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.selectAllChildren($('b')); S.empty()", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.collapse(B, 2)", "\"two\" 2 \"two\" 2 true 1 Caret \"\"")]
    [InlineData("S.setPosition($('a'))", "a 0 a 0 true 1 Caret \"\"")]
    [InlineData("S.collapse(B, 2); S.collapse(null)", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.collapse(B, 2); S.extend(A, 1)", "\"two\" 2 \"one \" 1 false 1 Range \"ne tw\"")]
    [InlineData("S.setBaseAndExtent($('a'), 1, C, 2); S.collapseToStart()", "a 1 a 1 true 1 Caret \"\"")]
    [InlineData("S.setBaseAndExtent($('a'), 1, C, 2); S.collapseToEnd()", "\"four\" 2 \"four\" 2 true 1 Caret \"\"")]
    [InlineData("S.setBaseAndExtent(C, 2, $('a'), 1); S.collapseToStart()", "a 1 a 1 true 1 Caret \"\"")]
    [InlineData("S.collapse($('b'), 0); S.collapse(document.createElement('p'), 0)", "b 0 b 0 true 1 Caret \"\"")]
    [InlineData("S.collapse(B, 2); $('b').remove()", "a 1 a 1 true 1 Caret \"\"")]
    [InlineData("r.selectNodeContents($('b')); S.addRange(r)", "b 0 b 1 false 1 Range \"two\"")]
    [InlineData("S.selectAllChildren($('b')); r.selectNodeContents($('c')); S.addRange(r)", "b 0 b 1 false 1 Range \"two\"")]
    [InlineData("r.selectNodeContents($('c')); S.addRange(r); r.setEnd(C, 2)", "c 0 \"four\" 2 false 1 Range \"fo\"")]
    [InlineData("S.selectAllChildren($('b')); S.removeRange(S.getRangeAt(0))", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.selectAllChildren(B)", "\"two\" 0 \"two\" 0 true 1 Caret \"\"")]
    [InlineData("S.extend(document.createElement('p'), 0)", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.collapse(B, 1); S.extend(document.createElement('p'), 5)", "\"two\" 1 \"two\" 1 true 1 Caret \"\"")]
    [InlineData("S.setBaseAndExtent(null, 0, B, 1)", "null 0 null 0 true 0 None \"\"")]
    [InlineData("S.setBaseAndExtent(B, 1, null, 0)", "\"two\" 1 \"two\" 1 true 1 Caret \"\"")]
    // The range that was selected is no longer the selection's, even when the same is selected again.
    [InlineData(
        "r.selectNodeContents(B); S.addRange(r); S.removeAllRanges(); S.setBaseAndExtent(B, 0, B, 3); r.setEnd(C, 2)",
        "\"two\" 0 \"two\" 3 false 1 Range \"two\""
    )]
    [InlineData(
        "S.setBaseAndExtent(C, 2, A, 1); S.getRangeAt(0).setStart(B, 1); S.getRangeAt(0).setEnd(B, 2)",
        "\"two\" 1 \"two\" 2 false 1 Range \"w\""
    )]
    public void What_is_selected(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(expected, page.Eval($"(() => {{ {source}; return st(); }})()"));
    }

    // Between two paragraphs Chrome puts an empty line, which this renderer leaves out of selected text.
    [Fact]
    public void A_selection_over_paragraphs()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal("a 1 \"four\" 2 false 1 Range \"two three\\nfo\"", page.Eval("(S.setBaseAndExtent($('a'), 1, C, 2), st())"));
        Assert.Equal("two threefo", page.Eval("S.getRangeAt(0)"));
        Assert.Equal("two three\nfo", page.View.SelectedText);
    }

    [Theory]
    [InlineData("rs(r)", "#document 0 #document 0 true #document \"\"")]
    [InlineData("rs(new Range())", "#document 0 #document 0 true #document \"\"")]
    [InlineData("(r.selectNodeContents($('a')), rs(r))", "a 0 a 3 false a \"one two three\"")]
    [InlineData("(r.selectNode($('b')), rs(r))", "a 1 a 2 false a \"two\"")]
    [InlineData("(r.selectNode($('b')), r.setStart(C, 1), rs(r))", "\"four\" 1 \"four\" 1 true \"four\" \"\"")]
    [InlineData("(r.setStart(C, 1), r.setEnd(A, 1), rs(r))", "\"one \" 1 \"one \" 1 true \"one \" \"\"")]
    [InlineData("(r.setStart(A, 1), r.setEnd(B, 2), rs(r))", "\"one \" 1 \"two\" 2 false a \"ne tw\"")]
    [InlineData("(r.setStartBefore($('b')), r.setEndAfter($('b')), rs(r))", "a 1 a 2 false a \"two\"")]
    [InlineData("(r.setStart(A, 1), r.setEnd(B, 2), r.collapse(), rs(r))", "\"two\" 2 \"two\" 2 true \"two\" \"\"")]
    [InlineData("(r.setStart(A, 1), r.setEnd(B, 2), r.collapse(true), rs(r))", "\"one \" 1 \"one \" 1 true \"one \" \"\"")]
    [InlineData("(S.collapse(B, 2), S.extend(A, 1), rs(S.getRangeAt(0)))", "\"one \" 1 \"two\" 2 false a \"ne tw\"")]
    [InlineData("(S.collapse(B, 2), S.getRangeAt(0) === S.getRangeAt(0))", "true")]
    [InlineData("(S.addRange(r), S.getRangeAt(0) === r)", "true")]
    [InlineData(
        "(r.selectNode($('b')), (c => (c.collapse(), rs(r) + c.collapsed))(r.cloneRange()))",
        "a 1 a 2 false a \"two\"true"
    )]
    // An end moves with what stands around it.
    [InlineData(
        "(r.setStart(A, 2), r.setEnd($('a').lastChild, 3), A.data = 'changed', r.startOffset + ' ' + r.endOffset)",
        "0 3"
    )]
    [InlineData("(r.setStart($('a'), 1), r.setEnd($('a'), 3), $('a').prepend('x'), r.startOffset + ' ' + r.endOffset)", "2 4")]
    [InlineData("(r.setStart($('a'), 1), r.setEnd($('a'), 3), $('b').remove(), r.startOffset + ' ' + r.endOffset)", "1 2")]
    [InlineData("(r.selectNodeContents(B), $('a').remove(), r.startContainer.nodeName + r.collapsed)", "BODYtrue")]
    public void What_a_range_holds(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(expected, page.Eval(source));
    }

    [Fact]
    public void A_range_in_a_tree_of_its_own_stays_there()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(
            "P 0 P 1 false P \"abc\" 0,0,0,0",
            page.Eval(
                "(() => { const p = document.createElement('p'); p.textContent = 'abc'; r.selectNodeContents(p); $('b').remove(); return rs(r) + ' ' + box(); })()"
            )
        );
    }

    [Theory]
    [InlineData("r.selectNodeContents($('b'))", "64.015625,2,48.015625,16")]
    [InlineData("r.selectNode($('b'))", "64.015625,2,48.015625,16")]
    [InlineData("r.setStart(A, 1), r.setEnd(B, 2)", "16,2,80.03125,16")]
    [InlineData("r.setStart(A, 1), r.setEnd(C, 2)", "0,2,208.046875,36")]
    [InlineData("r.setStartBefore($('a')), r.setEndAfter($('c'))", "0,0,800,40")]
    [InlineData("r.setStart(B, 1), r.collapse(true)", "80.015625,2,0,16")]
    [InlineData("r.selectNodeContents($('w'))", "0,42,64.015625,56")]
    [InlineData("r.setStart($('w').firstChild, 5), r.setEnd($('w').firstChild, 7)", "0,62,32.015625,16")]
    [InlineData("r.setStart($('t').firstChild, 1), r.setEnd($('t').firstChild, 3)", "46,112,32.015625,16")]
    public void The_box_of_a_range(string source, string chrome)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        float[] expected = Numbers(chrome);
        float[] actual = Numbers(page.Eval($"({source}, box())"));
        Assert.Equal(expected.Length, actual.Length);
        // Chrome keeps lengths in 1/64 of a pixel.
        for (int i = 0; i < expected.Length; i++)
            Assert.True(Math.Abs(expected[i] - actual[i]) < 0.06, $"{chrome} is {string.Join(',', actual)}");

        static float[] Numbers(string text) =>
            [.. text.Split(',').Select(part => float.Parse(part, System.Globalization.CultureInfo.InvariantCulture))];
    }

    [Theory]
    [InlineData(
        "S.extend($('a'), 0)",
        "InvalidStateError: Failed to execute 'extend' on 'Selection': This Selection object doesn't have any Ranges."
    )]
    [InlineData("S.getRangeAt(0)", "IndexSizeError: Failed to execute 'getRangeAt' on 'Selection': 0 is not a valid index.")]
    [InlineData(
        "S.getRangeAt()",
        "TypeError: Failed to execute 'getRangeAt' on 'Selection': 1 argument required, but only 0 present."
    )]
    [InlineData(
        "S.collapse(B, 9)",
        "IndexSizeError: Failed to execute 'collapse' on 'Selection': The offset 9 is larger than the node's length (3)."
    )]
    [InlineData(
        "S.collapse(B, -1)",
        "IndexSizeError: Failed to execute 'collapse' on 'Selection': The offset 4294967295 is larger than the node's length (3)."
    )]
    [InlineData(
        "S.setBaseAndExtent($('a'), 9, $('b'), 0)",
        "IndexSizeError: Failed to execute 'setBaseAndExtent' on 'Selection': There is no child at offset 9."
    )]
    [InlineData("S.collapse('x')", "TypeError: Failed to execute 'collapse' on 'Selection': parameter 1 is not of type 'Node'.")]
    [InlineData(
        "S.selectAllChildren('x')",
        "TypeError: Failed to execute 'selectAllChildren' on 'Selection': parameter 1 is not of type 'Node'."
    )]
    [InlineData(
        "S.setBaseAndExtent(B, 2, C, { valueOf() { B.data = ''; return 1; } })",
        "IndexSizeError: Failed to execute 'setBaseAndExtent' on 'Selection': The offset 2 is larger than the node's length (0)."
    )]
    [InlineData(
        "S.selectAllChildren($('b')); S.removeRange(r)",
        "NotFoundError: Failed to execute 'removeRange' on 'Selection': Range not found."
    )]
    [InlineData(
        "S.collapse(document.doctype, 0)",
        "InvalidNodeTypeError: Failed to execute 'collapse' on 'Selection': The node provided is of type 'html'."
    )]
    [InlineData(
        "r.setStart(document.doctype, 0)",
        "InvalidNodeTypeError: Failed to execute 'setStart' on 'Range': The node provided is of type 'html'."
    )]
    [InlineData(
        "r.selectNodeContents(document.doctype)",
        "InvalidNodeTypeError: Failed to execute 'selectNodeContents' on 'Range': The node provided is of type 'html'."
    )]
    [InlineData("document.createRange.call({})", "TypeError: Illegal invocation")]
    [InlineData("document.getSelection.call({})", "TypeError: Illegal invocation")]
    [InlineData("S.addRange({})", "TypeError: Failed to execute 'addRange' on 'Selection': parameter 1 is not of type 'Range'.")]
    [InlineData("new Selection()", "TypeError: Failed to construct 'Selection': Illegal constructor")]
    [InlineData(
        "r.setEnd(B, 7)",
        "IndexSizeError: Failed to execute 'setEnd' on 'Range': The offset 7 is larger than the node's length (3)."
    )]
    [InlineData("r.setStart(null, 7)", "TypeError: Failed to execute 'setStart' on 'Range': parameter 1 is not of type 'Node'.")]
    [InlineData("r.setStart(B)", "TypeError: Failed to execute 'setStart' on 'Range': 2 arguments required, but only 1 present.")]
    [InlineData(
        "r.selectNode(document.createElement('p'))",
        "InvalidNodeTypeError: Failed to execute 'selectNode' on 'Range': the given Node has no parent."
    )]
    public void Wrong_ends_throw(string source, string error)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(error, page.Throws(source));
    }

    [Fact]
    public void One_object_stands_for_the_selection()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(
            "true [object Selection] [object Range]",
            page.Eval(
                "[S === document.getSelection(), Object.prototype.toString.call(S), Object.prototype.toString.call(r)].join(' ')"
            )
        );
    }

    [Fact]
    public void The_users_selection_and_the_scripts_are_one()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        WebInteraction.Click(page.View, WebInteraction.At(page.View, "two", 1), clicks: 2);
        Assert.Equal("\"two\" 0 \"two\" 3 false 1 Range \"two\"", page.Eval("st()"));
        page.View.DispatchKey(new WebKeyEvent("a", WebModifiers.Control));
        Assert.Equal("BODY 0 BODY", page.Eval("st()")[..11]);
        page.Eval("S.setBaseAndExtent(A, 1, A, 2)");
        Assert.Equal("n", page.View.SelectedText);
        Assert.NotNull(page.View.Update());
    }

    [Fact]
    public void A_copy_takes_what_a_script_selected_while_a_field_has_the_focus()
    {
        using Scripted.Page page = Scripted.Open(Body + "<input id=i value=field>", Script);
        page.View.DispatchKey(new WebKeyEvent("a"));
        Assert.Equal("true", page.Eval("($('i').focus(), S.selectAllChildren($('b')), document.execCommand('copy'))"));
        Assert.Equal("two", page.Host.ClipboardText);
        Assert.Equal("true", page.Eval("($('i').select(), document.execCommand('copy'))"));
        Assert.Equal("field", page.Host.ClipboardText);
    }

    [Theory]
    [InlineData("", "two 0 0 i")]
    [InlineData("S.removeAllRanges()", " 0 0 i")]
    [InlineData("$('i').select()", "field 0 5 i")]
    [InlineData("$('i').setSelectionRange(1, 2)", "i 1 2 i")]
    public void The_focused_fields_selection_goes_when_a_script_selects_text(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body + "<input id=i value=field>", Script);
        page.Eval($"(() => {{ $('i').focus(); $('i').select(); S.selectAllChildren($('b')); {source}; }})()");
        Assert.Equal(expected, page.Eval("[S, $('i').selectionStart, $('i').selectionEnd, document.activeElement.id].join(' ')"));
    }

    [Fact]
    public void An_equal_selection_after_a_text_changed_is_painted_and_told()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Script + "var log = 0; document.addEventListener('selectionchange', () => log++);"
        );
        page.Eval("S.setBaseAndExtent(A, 0, A, 3)");
        page.Settle();
        Assert.Equal("1", page.Eval("log"));
        page.Eval("A.data = 'changed '");
        page.Settle();
        Assert.Equal("2", page.Eval("log"));
        Assert.Null(page.View.Update());
        page.Eval("S.setBaseAndExtent(A, 0, A, 3)");
        Assert.NotNull(page.View.Update());
        page.Settle();
        Assert.Equal("3", page.Eval("log"));
    }

    [Fact]
    public void A_change_is_told_once_to_the_document()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Script
                + "var log = []; document.addEventListener('selectionchange', (e) => log.push(n(e.target) + e.bubbles + e.constructor.name));"
        );
        Assert.Equal("", page.Eval("(S.collapse($('a'), 0), S.collapse($('a'), 0), S.selectAllChildren($('a')), log.join())"));
        page.Settle();
        Assert.Equal("#documentfalseEvent", page.Eval("log.join()"));
        page.Eval("S.selectAllChildren($('a'))");
        page.Settle();
        Assert.Equal("1", page.Eval("log.length"));
        WebInteraction.Click(page.View, WebInteraction.At(page.View, "four", 1));
        page.Settle();
        Assert.Equal("2", page.Eval("log.length"));
        page.Eval("document.onselectionchange = () => { log.push('on'); if (log.length < 9) S.collapse(C, log.length % 4); }");
        page.Eval("S.removeAllRanges()");
        for (int i = 0; i < 20; i++)
            page.Advance(5);
        Assert.Equal("true", page.Eval("log.length >= 9 && log.length < 12"));
    }

    [Theory]
    [InlineData("for (;;) document.createRange();")]
    [InlineData("const all = []; for (;;) all.push(document.createRange());")]
    [InlineData("for (;;) { S.selectAllChildren(document.body); S.toString(); }")]
    [InlineData("for (;;) { r.selectNodeContents(document.body); r.toString(); r.getBoundingClientRect(); }")]
    [InlineData("for (let i = 0; i < 3000; i++) document.createRange(); for (;;) { A.data = 'x'; }")]
    public void Ranges_end_at_the_scripts_limits(string source)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(5);
        ScriptErrorKind kind = page.View.Dom!.Engine.Evaluate(source).Error!.Kind;
        Assert.True(kind is ScriptErrorKind.Timeout or ScriptErrorKind.Limit, kind.ToString());
    }
}
