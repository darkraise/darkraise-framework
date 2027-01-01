namespace Darkraise.Tests.Web.Bindings;

// What scripts see of ::first-letter, and where things are after the text before them changed. The answers are Chrome 150's.
[Trait("Category", "Webview")]
public sealed class FirstLetterTests
{
    private const string Body = """
        <style>body{margin:0;font-size:10px;line-height:14px} p{margin:0} .p::first-letter{font-size:30px;color:red;float:left;display:none} .r::first-letter{font-size:20px} .u::first-letter{text-transform:uppercase;width:50px;position:absolute} .on::first-letter{font-size:40px}</style>
        <p id=a class=p>"Ab cd<b id=ab>e</b></p><p id=c class=r>  <i id=ci>Xyz</i> w<b id=cb>e</b></p><p id=d class=u>ab<b id=db>c</b></p><p id=e>ab<b id=eb>c</b></p><p id=f class=r></p><span id=g class=p>ab</span>
        """;

    private const string Names = """
        var $ = id => document.getElementById(id), rects = l => [...l].map(b => [b.x, b.y, b.width, b.height].map(Math.round).join(' ')).join(', ');
        var of = id => rects($(id).getClientRects()), t = $('a').firstChild;
        var style = (id, ...names) => names.map(n => getComputedStyle($(id), '::first-letter')[n]).join('|');
        var range = (a, b) => { var g = document.createRange(); g.setStart(t, a); g.setEnd(t, b); return rects(g.getClientRects()); };
        """;

    [Theory]
    [InlineData("style('a', 'fontSize', 'color', 'float', 'display')", "30px|rgb(255, 0, 0)|left|block")]
    [InlineData("style('d', 'textTransform', 'position', 'width', 'display')", "uppercase|static|auto|inline")]
    [InlineData("style('e', 'fontSize', 'float')", "10px|none")]
    [InlineData("style('g', 'fontSize', 'display', 'width')", "30px|block|auto")]
    [InlineData("of('ab')", "100 2 10 10")]
    [InlineData("of('cb')", "60 19 10 10")]
    [InlineData("range(0, 2)", "0 -8 60 30")]
    [InlineData("range(0, 4)", "0 -8 60 30, 60 2 20 10")]
    [InlineData("range(3, 5)", "70 2 20 10")]
    [InlineData("(getSelection().selectAllChildren($('a')), getSelection().toString())", "\"Ab cde")]
    [InlineData("[$('a').innerText, $('c').innerText].join('/')", "\"Ab cde/Xyz we")]
    public void A_letter_is_part_of_its_text(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Names);
        Assert.Equal(expected, page.Eval(script));
    }

    [Theory]
    [InlineData("t.data = 'z'", "of('ab')", "30 2 10 10")]
    [InlineData("t.data = '(xy'", "of('ab')", "70 2 10 10")]
    [InlineData("t.data = '(xy'; of('ab'); t.insertData(0, 'q')", "of('ab')", "80 2 10 10")]
    [InlineData("$('ci').remove()", "of('cb')", "20 19 10 10")]
    [InlineData("$('e').className = 'on'", "of('eb')", "50 56 10 10")]
    [InlineData("$('e').className = 'on'; of('eb'); $('e').className = ''", "of('eb')", "20 47 10 10")]
    [InlineData("$('f').textContent = 'Hello'", "$('f').getBoundingClientRect().height", "17")]
    [InlineData(
        "$('f').textContent = 'Hello'; of('f'); $('f').prepend(document.createElement('br'))",
        "$('f').getBoundingClientRect().height",
        "28"
    )]
    public void A_changed_text_has_its_letter_again(string change, string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Names);
        page.Eval("of('ab')");
        page.Eval($"((() => {{ {change}; }})())");
        Assert.Equal(expected, page.Eval($"String({script})"));
    }
}
