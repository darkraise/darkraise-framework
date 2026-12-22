using Darkraise.Scripting;

namespace Darkraise.Tests.Web.Bindings;

// D10 for the document's members: a walk over nodes, or over an attribute's text, counts against the task's time as the
// script's own loops do, and a member called on another kind of node is a TypeError.
[Trait("Category", "Webview")]
public sealed class DocumentLimitTests
{
    // Five thousand siblings of each kind, and a chain five thousand deep.
    private const string Elements =
        "var r = document.createElement('div'); for (let i = 0; i < 5000; i++) r.append(document.createElement('i')); var last = document.createElement('b'); r.append(last);";
    private const string Texts =
        "var r = document.createElement('div'); for (let i = 0; i < 5000; i++) r.append(document.createTextNode('')); var last = document.createElement('b'); r.append(last);";
    private const string TextsAfter =
        "var r = document.createElement('div'), first = document.createElement('b'); r.append(first); for (let i = 0; i < 5000; i++) r.append(document.createTextNode(''));";
    private const string Deep =
        "var r = document.createElement('div'), last = r; for (let i = 0; i < 5000; i++) { const e = document.createElement('i'); last.append(e); last = e; }";
    private const string Attached = Elements + " document.body.append(r);";

    [Theory]
    [InlineData(Elements, "last.matches('u ~ b');")]
    [InlineData(Elements, "last.matches(':first-of-type');")]
    [InlineData(Elements, "last.matches(':nth-child(2)');")]
    [InlineData(Elements, "last.matches(':nth-last-child(2 of b, i)');")]
    [InlineData(Elements, "r.matches(':has(u)');")]
    [InlineData(Elements, "r.matches(':has(> u)');")]
    [InlineData(Elements, "r.querySelector('u');")]
    [InlineData(Elements, "r.querySelectorAll('b');")]
    [InlineData(Elements, "r.getElementsByTagName('b').length; r.append('');")]
    [InlineData(Elements, "r.children.length; r.append('');")]
    [InlineData(Elements, "r.childElementCount;")]
    [InlineData(Elements + " var all = r.children;", "all.namedItem('x');")]
    [InlineData(Texts, "last.matches(':first-child');")]
    [InlineData(Texts, "last.matches('i + b');")]
    [InlineData(Texts, "r.matches(':has(u)');")]
    [InlineData(Texts, "r.matches(':empty');")]
    [InlineData(Texts, "r.querySelector('u');")]
    [InlineData(Texts, "r.getElementsByTagName('b').length; r.append('');")]
    [InlineData(Texts, "r.firstElementChild;")]
    [InlineData(Texts, "last.previousElementSibling;")]
    [InlineData(TextsAfter, "r.lastElementChild;")]
    [InlineData(TextsAfter, "first.nextElementSibling;")]
    [InlineData(TextsAfter, "first.matches(':last-child');")]
    [InlineData(Deep, "last.matches('u i');")]
    [InlineData(Deep, "last.closest('u');")]
    [InlineData(Deep, "last.isConnected;")]
    [InlineData(Deep, "last.getRootNode();")]
    [InlineData(Deep, "document.contains(last);")]
    [InlineData(Deep, "last.append('');")]
    [InlineData(Deep + " document.body.append(r); var t = last.appendChild(document.createTextNode(''));", "t.data = 'x';")]
    [InlineData(Attached, "document.body.append(r);")]
    [InlineData(Attached, "document.getElementById('none');")]
    [InlineData(Attached + " document.head.replaceChildren();", "document.title;")]
    [InlineData("var c = document.querySelector('p');", "c.matches('.none');")]
    [InlineData("var c = document.querySelector('p');", "c.matches('[class*=none]');")]
    [InlineData("", "document.getElementsByClassName('none').length; document.body.append('');")]
    [InlineData("var s = 'a,'.repeat(40000) + 'a';", "document.querySelector(s);")]
    [InlineData("var s = 'a,'.repeat(40000) + 'a';", "matchMedia(s);")]
    public void Walks_over_the_document_read_the_clock(string setup, string work)
    {
        using Scripted.Page page = Scripted.Open($"<p class='{string.Concat(Enumerable.Repeat("a ", 600_000))}'></p>");
        ScriptEngine engine = page.View.Dom!.Engine;
        Assert.Null(engine.Evaluate(setup).Error);
        engine.Evaluate("var n = 0;");
        // The deadline falls at the tenth reading.
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        Assert.Equal(ScriptErrorKind.Timeout, engine.Evaluate($"for (;;) {{ n++; {work} }}").Error?.Kind);
        page.Host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange(engine.Evaluate("n").Value.AsNumber(), 1, 25);
    }

    // What a query builds beside its result is counted before it is made.
    [Theory]
    [InlineData("document.querySelector('*,'.repeat(4000000) + '*');")]
    [InlineData("matchMedia('a,'.repeat(4000000));")]
    [InlineData("document.getElementsByClassName('a '.repeat(8000000)).length;")]
    public void Long_arguments_are_held_to_the_tasks_memory(string work)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(ScriptErrorKind.Limit, page.View.Dom!.Engine.Evaluate(work).Error?.Kind);
    }

    [Theory]
    [InlineData("CharacterData", "data", "document.body")]
    [InlineData("CharacterData", "length", "document.body")]
    [InlineData("CharacterData", "length", "document")]
    [InlineData("CharacterData", "nextElementSibling", "document.body")]
    [InlineData("Element", "childElementCount", "document.createTextNode('')")]
    [InlineData("Element", "tagName", "document")]
    [InlineData("Document", "title", "document.body")]
    [InlineData("Document", "body", "document.body")]
    [InlineData("Node", "nodeType", "{}")]
    [InlineData("NodeList", "length", "document.body")]
    public void Getters_refuse_other_nodes(string type, string name, string self)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "TypeError: Illegal invocation",
            page.Throws($"Object.getOwnPropertyDescriptor({type}.prototype, '{name}').get.call({self})")
        );
    }

    [Theory]
    [InlineData("CharacterData.prototype.remove.call(document)")]
    [InlineData("Element.prototype.append.call(document.createTextNode(''), 'x')")]
    [InlineData("Element.prototype.querySelector.call(document.createTextNode(''), 'x')")]
    [InlineData("Object.getOwnPropertyDescriptor(CharacterData.prototype, 'data').set.call(document.body, 'x')")]
    public void Methods_and_setters_refuse_other_nodes(string call)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal("TypeError: Illegal invocation", page.Throws(call));
    }

    [Fact]
    public void Body_and_head_are_the_root_elements_children()
    {
        using Scripted.Page page = Scripted.Open("<main></main>");
        Assert.Equal(
            "true true",
            page.Eval(
                "[document.body === document.documentElement.lastElementChild, document.head === document.documentElement.firstElementChild].join(' ')"
            )
        );
        Assert.Equal(
            "null null",
            page.Eval("(document.documentElement.replaceChildren(), [document.body, document.head].map(String).join(' '))")
        );
        Assert.Equal(
            "true",
            page.Eval(
                "(() => { const main = document.createElement('main'), body = document.createElement('body'); main.append(document.createElement('body')); document.documentElement.append(main, body); return document.body === body; })()"
            )
        );
    }
}
