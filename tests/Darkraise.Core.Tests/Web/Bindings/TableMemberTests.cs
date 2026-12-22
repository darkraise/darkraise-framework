namespace Darkraise.Tests.Web.Bindings;

// The members of tables, lists, labels and links, and the document's forms. Each row's answer is Chrome 150's as
// JSON, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed class TableMemberTests
{
    private const string Body =
        """<form id=f name=ff><input id=i><button id=b></button></form><table id=t><caption>c</caption><tbody><tr id=r1><td id=c1>1<td>2</tbody><tfoot><tr id=rf><td>f</tfoot><thead><tr id=rh><th>h</thead><tbody><tr id=r2><td>3</tbody></table><label id=la for=i>a</label><label id=l2>b <input id=j type=checkbox> <input id=k></label><input id=hid type=hidden><ol id=ol start=3 reversed><li id=li value=7>x<li>y</ol>""";

    [Theory]
    [InlineData(
        "[ids($('t').rows), $('t').rows === $('t').rows, $('t').tBodies.length, $('t').tHead.tagName, $('t').tFoot.tagName, $('t').caption.tagName, make('table').tHead]",
        """[["rh","r1","r2","rf"],true,2,"THEAD","TFOOT","CAPTION",null]"""
    )]
    [InlineData(
        "[$('r2').rowIndex, $('r2').sectionRowIndex, $('rf').rowIndex, make('tr').rowIndex, make('tr').sectionRowIndex, $('r1').cells.length, $('r1').cells[1].cellIndex, make('td').cellIndex]",
        "[2,0,3,-1,-1,2,1,-1]"
    )]
    [InlineData(
        "(() => { const x = make('table'), r = x.insertRow(); r.insertCell().textContent = 'q'; r.insertCell(0).textContent = 'p'; x.insertRow(0); return [x.innerHTML, x.rows.length] })()",
        """["<tbody><tr></tr><tr><td>p</td><td>q</td></tr></tbody>",2]"""
    )]
    [InlineData(
        "(() => { const x = make('table', '<thead><tr id=a></thead><tbody><tr id=b><tr id=c></tbody>'); x.insertRow(1).id = 'n'; x.insertRow(-1).id = 'z'; x.tBodies[0].insertRow(1).id = 'm'; return ids(x.rows) })()",
        """["a","n","m","b","c","z"]"""
    )]
    [InlineData(
        "(() => { const x = make('table'); x.append(make('tr'), make('tbody', '<tr id=b>'), make('tr')); x.insertRow(1).id = 'n'; return [x.rows.length, x.innerHTML] })()",
        """[4,"<tr></tr><tbody><tr id=\"n\"></tr><tr id=\"b\"></tr></tbody><tr></tr>"]"""
    )]
    [InlineData(
        "(() => { const x = make('table', '<tr id=a><tr id=b><tr id=c><td>1<th>2<td>3'), r = x.rows[2]; r.deleteCell(1); r.deleteCell(-1); x.deleteRow(0); x.tBodies[0].deleteRow(0); return x.innerHTML })()",
        "\"<tbody><tr id=\\\"c\\\"><td>1</td></tr></tbody>\""
    )]
    [InlineData(
        "make('table').insertRow(3)",
        "!IndexSizeError: Failed to execute 'insertRow' on 'HTMLTableElement': The index provided (3) is greater than the number of rows in the table (0)."
    )]
    [InlineData(
        "make('table').insertRow(-2)",
        "!IndexSizeError: Failed to execute 'insertRow' on 'HTMLTableElement': The index provided (-2) is less than -1."
    )]
    [InlineData(
        "make('tbody').insertRow(3)",
        "!IndexSizeError: Failed to execute 'insertRow' on 'HTMLTableSectionElement': The provided index (3 is outside the range [-1, 0]."
    )]
    [InlineData(
        "make('tr').insertCell(3)",
        "!IndexSizeError: Failed to execute 'insertCell' on 'HTMLTableRowElement': The value provided (3) is outside the range [-1, 0]."
    )]
    [InlineData(
        "make('table').deleteRow(0)",
        "!IndexSizeError: Failed to execute 'deleteRow' on 'HTMLTableElement': The index provided (0) is greater than the number of rows in the table (0)."
    )]
    [InlineData("make('table').deleteRow(-1)", "undefined")]
    [InlineData(
        "make('tbody').deleteRow(0)",
        "!IndexSizeError: Failed to execute 'deleteRow' on 'HTMLTableSectionElement': The provided index (0 is outside the range [-1, 0]."
    )]
    [InlineData(
        "make('tr').deleteCell(0)",
        "!IndexSizeError: Failed to execute 'deleteCell' on 'HTMLTableRowElement': The value provided (0) is outside the range [0, 0)."
    )]
    [InlineData(
        "(() => { const x = make('table'), b = x.createTBody(), h = x.createTHead(); x.createTFoot(); x.createCaption(); const a = [x.innerHTML, x.createTHead() === h, x.createTBody() === b]; x.deleteTHead(); x.deleteTFoot(); x.deleteCaption(); return a.concat(x.innerHTML) })()",
        """["<caption></caption><thead></thead><tbody></tbody><tfoot></tfoot>",true,false,"<tbody></tbody><tbody></tbody>"]"""
    )]
    [InlineData(
        "['0', '5', '2000', '-1', 'x', ' 3 ', '2.5', '70000'].map(v => { const c = make('td'); c.setAttribute('colspan', v); c.setAttribute('rowspan', v); return c.colSpan + '/' + c.rowSpan })",
        """["1/0","5/5","1000/2000","1/1","1/1","3/3","2/2","1000/65534"]"""
    )]
    [InlineData(
        "(() => { const c = make('td'); c.colSpan = -3; c.rowSpan = 2; return c.outerHTML })()",
        "\"<td colspan=\\\"1\\\" rowspan=\\\"2\\\"></td>\""
    )]
    [InlineData(
        "[$('t'), $('t').tBodies[0], $('r1'), $('c1'), $('ol'), $('li'), $('t').caption].map(String)",
        """["[object HTMLTableElement]","[object HTMLTableSectionElement]","[object HTMLTableRowElement]","[object HTMLTableCellElement]","[object HTMLOListElement]","[object HTMLLIElement]","[object HTMLTableCaptionElement]"]"""
    )]
    [InlineData(
        "[$('ol').start, $('ol').reversed, $('li').value, make('ol').start, ($('ol').start = 9, $('ol').getAttribute('start'))]",
        """[3,true,7,1,"9"]"""
    )]
    [InlineData(
        "[ids($('i').labels), $('j').labels.length, $('k').labels.length, $('hid').labels, $('b').labels.length, typeof make('div').labels, $('la').control.id, $('l2').control.id, $('la').form.id, make('label').control]",
        """[["la"],1,0,null,0,"undefined","i","j","f",null]"""
    )]
    [InlineData(
        "(() => { const live = $('k').labels; $('l2').htmlFor = 'k'; const a = [live.length, $('j').labels.length]; $('l2').removeAttribute('for'); return a.concat(live.length) })()",
        "[1,0,0]"
    )]
    [InlineData(
        "['https://u:p@Ex.com:8080/a b/c?q=1#z', 'https://ex.com:443', 'mailto:a@b.c?subject=x', 'data:text/plain,x#y', 'http://[bad'].map(href => { const a = make('a'); a.href = href; return [a.protocol, a.host, a.hostname, a.port, a.pathname, a.search, a.hash, a.origin, a.username, String(a)] })",
        """[["https:","ex.com:8080","ex.com","8080","/a%20b/c","?q=1","#z","https://ex.com:8080","u","https://u:p@ex.com:8080/a%20b/c?q=1#z"],["https:","ex.com","ex.com","","/","","","https://ex.com","","https://ex.com/"],["mailto:","","","","a@b.c","?subject=x","","null","","mailto:a@b.c?subject=x"],["data:","","","","text/plain,x","","#y","null","","data:text/plain,x#y"],[":","","","","","","","","","http://[bad"]]"""
    )]
    [InlineData(
        "(() => { const a = make('a'); a.href = 'https://ex.com/p?x=1#h'; a.hash = 'zz'; a.search = 'q=2 3'; const seen = [a.href]; a.hash = ''; a.search = '?'; return seen.concat(a.href, make('a').protocol, String(make('a'))) })()",
        """["https://ex.com/p?q=2%203#zz","https://ex.com/p",":",""]"""
    )]
    [InlineData(
        "[document.forms.length, document.forms[0].id, document.forms.ff.id, document.forms === document.forms, document.scrollingElement === document.documentElement]",
        """[1,"f","f",true,true]"""
    )]
    [InlineData(
        "(() => { const d = make('div', '<i></i>'), i = d.firstChild, r = i.insertAdjacentElement('beforeBegin', make('b')); i.insertAdjacentElement('AFTEREND', make('u')); i.insertAdjacentElement('afterbegin', make('s')); i.insertAdjacentElement('beforeend', make('q')); i.insertAdjacentText('beforeend', 't<'); return [d.innerHTML, r.tagName, make('i').insertAdjacentElement('beforebegin', make('b'))] })()",
        """["<b></b><i><s></s><q></q>t&lt;</i><u></u>","B",null]"""
    )]
    [InlineData(
        "make('i').insertAdjacentElement('x', make('b'))",
        "!SyntaxError: Failed to execute 'insertAdjacentElement' on 'Element': The value provided ('x') is not one of 'beforeBegin', 'afterBegin', 'beforeEnd', or 'afterEnd'."
    )]
    [InlineData(
        "make('i').insertAdjacentElement('beforeend', 'b')",
        "!TypeError: Failed to execute 'insertAdjacentElement' on 'Element': parameter 2 is not of type 'Element'."
    )]
    [InlineData(
        "(() => { const x = make('table', '<caption>c</caption><colgroup></colgroup><thead id=o></thead><tbody></tbody><tfoot id=q></tfoot><tbody></tbody>'); x.tHead = make('thead'); x.tFoot = make('tfoot'); x.caption = make('caption'); return x.outerHTML })()",
        "\"<table><caption></caption><colgroup></colgroup><thead></thead><tbody></tbody><tbody></tbody><tfoot></tfoot></table>\""
    )]
    [InlineData(
        "(() => { const x = make('table', '<thead></thead><tbody></tbody>'), h = x.tHead; x.tHead = h; x.tFoot = null; x.caption = null; const a = x.innerHTML; x.tHead = null; return [a, x.innerHTML] })()",
        """["<thead></thead><tbody></tbody>","<tbody></tbody>"]"""
    )]
    [InlineData(
        "make('table').tHead = make('div')",
        "!TypeError: Failed to set the 'tHead' property on 'HTMLTableElement': Failed to convert value to 'HTMLTableSectionElement'."
    )]
    [InlineData(
        "make('table').tFoot = make('thead')",
        "!HierarchyRequestError: Failed to set the 'tFoot' property on 'HTMLTableElement': Not a tfoot element."
    )]
    [InlineData(
        "make('table').caption = 'x'",
        "!TypeError: Failed to set the 'caption' property on 'HTMLTableElement': Failed to convert value to 'HTMLTableCaptionElement'."
    )]
    [InlineData("make('tr').deleteCell(-1)", "undefined")]
    [InlineData(
        "(() => { const o = make('output'), l = o.htmlFor; o.setAttribute('for', 'a b'); l.add('c'); l.remove('a'); return [String(l), l.length, l[0], l === o.htmlFor, o.outerHTML] })()",
        """["b c",2,"b",true,"<output for=\"b c\"></output>"]"""
    )]
    [InlineData(
        "(() => { const o = make('output'); o.htmlFor = 'x'; o.className = 'k'; o.classList.add('m'); return o.outerHTML })()",
        "\"<output for=\\\"x\\\" class=\\\"k m\\\"></output>\""
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }
}
