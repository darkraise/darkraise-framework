using Darkraise.Scripting;
using Darkraise.Web;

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
    [InlineData(Elements, "r.children.length; r.append(document.createElement('i'));")]
    [InlineData(Elements, "r.childElementCount;")]
    [InlineData(Elements + " var all = r.children;", "all.namedItem('x'); r.id = n;")]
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
    [InlineData(Attached + " last.id = 'x'; r.append(last.cloneNode());", "document.getElementById('x');")]
    [InlineData(Attached + " document.head.replaceChildren();", "document.title;")]
    [InlineData("var c = document.querySelector('p');", "c.matches('.none');")]
    [InlineData("var c = document.querySelector('p');", "c.matches('[class*=none]');")]
    [InlineData("", "document.getElementsByClassName('none').length; document.body.append('');")]
    [InlineData("var s = 'a,'.repeat(40000) + 'a';", "document.querySelector(s);")]
    [InlineData("var s = 'a,'.repeat(40000) + 'a';", "matchMedia(s);")]
    public void Walks_over_the_document_read_the_clock(string setup, string work)
    {
        using Scripted.Page page = Scripted.Open(
            $"<p class='{string.Concat(Enumerable.Repeat("a ", 600_000))}'></p>",
            limits: new WebLimits { LoadingTaskTimeout = TimeSpan.FromSeconds(1) }
        );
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

    // Each step of these loops would otherwise walk the document, and the deadline falls at the tenth reading of the clock.
    [Theory]
    [InlineData("const all = document.getElementsByTagName('i');", "all[k].style.color = k < all.length ? 'red' : '';")]
    [InlineData("const all = document.getElementsByClassName('c');", "all[k].dataset.k = all.length; all[k].className = 'c d';")]
    [InlineData("const all = document.querySelector('div').children;", "all[k].title = all.length;")]
    [InlineData("", "document.getElementById('e' + k).textContent = k;")]
    [InlineData("", "document.querySelector('#e' + k).append(document.createElement('b'));")]
    public void A_loop_over_a_live_list_or_ids_does_not_walk_the_document_at_each_step(string setup, string work)
    {
        using Scripted.Page page = Scripted.Open(
            "<div></div>",
            "for (let k = 0; k < 5000; k++) { const e = document.createElement('i'); e.id = 'e' + k; e.className = 'c'; document.querySelector('div').append(e); }"
        );
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(100);
        ScriptResult result = page.View.Dom!.Engine.Evaluate($"{setup} for (let k = 0; k < 200; k++) {{ {work} }}");
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("$('a').id = 'z'; [name('a'), name('z')]", "null,p")]
    [InlineData(
        "$('a').after(make('i', 'a')); const p = $('a'); [name('a'), (p.remove(), name('a')), (p.remove(), name('a'))]",
        "p,i,i"
    )]
    [InlineData("$('a').before(make('i', 'a')); [name('a'), ($('a').removeAttribute('id'), name('a'))]", "i,p")]
    [InlineData(
        "$('d').innerHTML = '<b id=q><u id=r></u></b>'; [name('a'), name('r'), ($('q').remove(), name('r'))]",
        "null,u,null"
    )]
    [InlineData(
        "const e = make('i', 'n'); e.append(make('b', 'm')); [name('m'), (document.body.append(e), name('m'))]",
        "null,b"
    )]
    [InlineData(
        "$('a').after(make('i', 'a')); [$('d').querySelectorAll('#a').length, document.body.querySelector('#a').localName]",
        "2,p"
    )]
    [InlineData(
        "[$('d').querySelector('#d'), $('d').querySelector('#a').localName, $('a').querySelector('#a')].map(String)",
        "null,p,null"
    )]
    [InlineData(
        "const l = document.getElementsByClassName('x'), n = [l.length]; $('a').className = 'y x'; n.push(l.length); $('a').className = 'xx'; n.concat(l.length)",
        "0,1,0"
    )]
    [InlineData(
        "const l = document.getElementsByClassName('x y'), n = [l.length]; $('a').className = 'x'; n.push(l.length); $('a').classList.add('y'); n.push(l.length); $('a').remove(); n.concat(l.length)",
        "0,0,1,0"
    )]
    [InlineData(
        "const l = $('d').childNodes, n = [l.length]; $('d').append('t'); n.push(l.length); $('d').innerHTML = ''; n.concat(l.length)",
        "1,2,0"
    )]
    [InlineData(
        "const l = $('d').children, n = [typeof l.w]; $('a').setAttribute('name', 'w'); n.concat(l.w.localName)",
        "undefined,p"
    )]
    public void Ids_and_live_lists_follow_the_document(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=d><p id=a></p></div>",
            """
            const $ = id => document.getElementById(id), name = id => $(id)?.localName ?? 'null';
            const make = (tag, id) => { const e = document.createElement(tag); e.id = id; return e; };
            $('a');
            """
        );
        ScriptResult result = page.View.Dom!.Engine.Evaluate(script + ".join()");
        Assert.Null(result.Error);
        Assert.Equal(expected, result.Value.ToString());
    }

    // The style engine keeps the declarations and the custom properties of what a script writes into style attributes,
    // and what each element's style parsed for itself from a custom property.
    [Theory]
    [InlineData("for (let i = 0; i < 1000; i++) part += '--v' + i + ':1;';", "part + '--n:' + n++")]
    [InlineData(
        "part = '--x:' + 'abcdef, '.repeat(4000) + 'serif'; document.body.setAttribute('style', part);",
        "'font-family:var(--x);--n:' + n++"
    )]
    [InlineData(
        "part = '--x:' + '1px 1px, '.repeat(4000) + '1px'; document.body.setAttribute('style', part);",
        "'background-size:var(--x);--n:' + n++"
    )]
    [InlineData(
        "part = '--x:min(' + '1px,1%,'.repeat(4000) + '1px)'; document.body.setAttribute('style', part);",
        "'background:linear-gradient(red var(--x),blue);--n:' + n++"
    )]
    [InlineData("part = 'background-size:' + '1px 1px, '.repeat(4000);", "part + n++ + 'px'")]
    public void Styles_scripts_write_count_as_memory_they_hold(string prepare, string style)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $$"""
            var part = '', n = 0;
            {{prepare}}
            function fill() {
                for (let i = 0; i < 40; i++) {
                    const e = document.createElement('p');
                    e.setAttribute('style', {{style}});
                    document.body.append(e);
                    getComputedStyle(e).color;
                }
            }
            """,
            limits: new WebLimits
            {
                Scripts = new ScriptLimits
                {
                    MaxTaskAllocation = long.MaxValue,
                    MaxLiveBytes = 24 * 1024 * 1024,
                    TaskTimeout = TimeSpan.FromHours(1),
                },
            }
        );
        ScriptError? error = null;
        for (int i = 0; i < 20 && error is null; i++)
            error = page.View.Dom!.Engine.Evaluate("fill()").Error;
        Assert.Equal(ScriptErrorKind.Limit, error?.Kind);
    }

    [Fact]
    public void The_style_texts_of_one_element_are_not_kept_past_a_bound()
    {
        using Scripted.Page page = Scripted.Open("<p id=p></p>", "const p = document.getElementById('p');");
        ScriptResult result = page.View.Dom!.Engine.Evaluate(
            "let s = ''; for (let i = 0; i < 1500; i++) s += '--v' + i + ':1;'; for (let i = 0; i < 100; i++) { p.setAttribute('style', s + '--n:' + i); getComputedStyle(p).color; }"
        );
        Assert.Null(result.Error);
        Assert.InRange(page.View.Styles!.HeldBytes(long.MaxValue), 1, 18 * 1024 * 1024);
    }
}
