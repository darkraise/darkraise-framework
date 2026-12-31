namespace Darkraise.Tests.Web.Bindings;

// customElements and the reactions of the elements it defines, with Chrome's answers.
[Trait("Category", "Webview")]
public class CustomElementTests
{
    private const string Body = "<x-up id=u1 a=1 b=2><x-up id=u2></x-up></x-up><div id=box></div>";

    private const string Script = """
        let log = []; const take = () => { const l = log.join(' '); log = []; return l; };
        const box = document.getElementById('box'), u1 = document.getElementById('u1');
        class XUp extends HTMLElement {
            static observedAttributes = ['a', 'c'];
            constructor() { super(); log.push('new' + this.id + (this.isConnected ? '+' : '-')); }
            connectedCallback() { log.push('in' + this.id); }
            disconnectedCallback() { log.push('out' + this.id); }
            adoptedCallback(old, now) { log.push('adopted' + (old === document) + (now === document)); }
            attributeChangedCallback(name, old, now) { log.push(`attr${this.id}:${name},${old ?? ''},${now ?? ''}`); }
        }
        const wasDefined = u1.matches(':defined');
        customElements.define('x-up', XUp);
        const defined = take();
        window.addEventListener('error', e => { log.push('E:' + e.message); e.preventDefault(); });
        const failure = f => { try { f(); return 'none'; } catch (e) { return e.name + ': ' + e.message; } };
        """;

    [Theory]
    [InlineData("[wasDefined, u1.matches(':defined'), u1 instanceof XUp, u1.constructor.name].join()", "false,true,true,XUp")]
    [InlineData("defined", "newu1+ attru1:a,,1 inu1 newu2+ inu2")]
    [InlineData("customElements.get('x-up') === XUp && customElements.getName(XUp)", "x-up")]
    [InlineData("String(customElements.get('x-none'))", "undefined")]
    [InlineData("u1.setAttribute('a', 3); u1.setAttribute('b', 3); u1.removeAttribute('a'); take()", "attru1:a,1,3 attru1:a,3,")]
    [InlineData("u1.toggleAttribute('c'); take()", "attru1:c,,")]
    [InlineData("box.append(u1); take()", "outu1 inu1 outu2 inu2")]
    [InlineData("u1.remove(); take()", "outu1 outu2")]
    [InlineData("new XUp().outerHTML + take()", "<x-up></x-up>new-")]
    [InlineData("document.createElement('X-UP') instanceof XUp && take()", "new-")]
    [InlineData("box.innerHTML = '<x-up id=q a=5></x-up>'; take()", "newq+ attrq:a,,5 inq")]
    [InlineData("box.innerHTML = '<x-up></x-up>'; take(); box.innerHTML = ''; take()", "out")]
    [InlineData("var c = u1.cloneNode(); [c instanceof XUp, take()].join()", "true,newu1- attru1:a,,1")]
    [InlineData("var t = document.createElement('template'); t.innerHTML = '<x-up a=1></x-up>'; take()", "")]
    [InlineData(
        "document.implementation.createHTMLDocument('').adoptNode(u1); take()",
        "outu1 adoptedtruefalse outu2 adoptedtruefalse"
    )]
    [InlineData("var d = document.createElement('div'); d.innerHTML = '<x-up a=7></x-up>'; take()", "new- attr:a,,7")]
    [InlineData(
        "var other = document.implementation.createHTMLDocument(''); u1.innerHTML = ''; take(); other.body.append(u1); take()",
        "outu1 adoptedtruefalse"
    )]
    [InlineData(
        "var other = document.implementation.createHTMLDocument(''), f = document.createDocumentFragment(); u1.innerHTML = ''; f.append(u1); take(); other.body.append(f); take() + (f.ownerDocument === document) + (u1.ownerDocument === other)",
        "adoptedtruefalsetruetrue"
    )]
    public void What_happens_to_an_element_calls_it_back(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(expected, page.Do(source));
    }

    // What the constructor of the outer element defines takes over its own elements alone, and the inner ones wait for theirs.
    [Fact]
    public void An_element_is_taken_over_before_those_in_it()
    {
        using Scripted.Page page = Scripted.Open(
            "<x-item id=a><x-item id=b></x-item></x-item><x-part id=c></x-part>",
            """
            const log = [];
            class Part extends HTMLElement { constructor() { super(); log.push('part ' + this.id); } }
            customElements.define('x-item', class extends HTMLElement {
                constructor() { super(); if (!customElements.get('x-part')) customElements.define('x-part', Part); log.push('new ' + this.id); }
                connectedCallback() { log.push('in ' + this.id); }
            });
            """
        );
        Assert.Equal("part c,new a,in a,new b,in b", page.Do("log.join()"));
    }

    [Fact]
    public void An_element_is_told_that_the_fieldset_around_it_is_disabled()
    {
        using Scripted.Page page = Scripted.Open(
            "<form><fieldset id=set disabled><x-in></x-in></fieldset></form>",
            """
            const log = [];
            customElements.define('x-in', class extends HTMLElement {
                static formAssociated = true;
                formDisabledCallback(is) { log.push(is); }
            });
            const e = document.querySelector('x-in');
            """
        );
        Assert.Equal(
            "true,false,true,false,true",
            page.Do(
                "set.disabled = false; set.disabled = true; document.body.append(e); e.setAttribute('disabled', ''); e.setAttribute('disabled', 1); log.join()"
            )
        );
    }

    private const string Define = "Failed to execute 'define' on 'CustomElementRegistry': ";

    [Theory]
    [InlineData(
        "customElements.define('x-up', class extends HTMLElement {})",
        "NotSupportedError: " + Define + "the name \"x-up\" has already been used with this registry"
    )]
    [InlineData(
        "customElements.define('x-two', XUp)",
        "NotSupportedError: " + Define + "this constructor has already been used with this registry"
    )]
    [InlineData(
        "customElements.define('xup', class extends HTMLElement {})",
        "SyntaxError: " + Define + "\"xup\" is not a valid custom element name"
    )]
    [InlineData(
        "customElements.define('font-face', class extends HTMLElement {})",
        "SyntaxError: " + Define + "\"font-face\" is not a valid custom element name"
    )]
    [InlineData("customElements.define('x-n', () => {})", "TypeError: " + Define + "constructor argument is not a constructor")]
    [InlineData("new HTMLElement()", "TypeError: Failed to construct 'HTMLElement': Illegal constructor")]
    [InlineData("new (class extends HTMLElement {})()", "TypeError: Failed to construct 'HTMLElement': Illegal constructor")]
    [InlineData(
        "document.createElement('div').attachInternals()",
        "NotSupportedError: Failed to execute 'attachInternals' on 'HTMLElement': Unable to attach ElementInternals to non-custom elements."
    )]
    public void What_cannot_be_defined_or_made(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(expected, page.Do($"failure(() => {source})"));
    }

    [Theory]
    [InlineData("var b = new XBtn(); [b.outerHTML, b.localName].join()", "<button is=\"x-btn\"></button>,button")]
    [InlineData("document.createElement('button', { is: 'x-btn' }) instanceof XBtn", "true")]
    [InlineData(
        "box.innerHTML = '<button is=x-btn>k</button>'; [box.firstChild instanceof XBtn, take()].join()",
        "true,btn btnin"
    )]
    [InlineData("box.innerHTML = '<button is=x-none></button>'; box.firstChild.matches(':defined')", "false")]
    [InlineData("document.createElement('x-btn').matches(':defined')", "false")]
    public void A_built_in_element_can_be_extended(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Script
                + "class XBtn extends HTMLButtonElement { constructor() { super(); log.push('btn'); } connectedCallback() { log.push('btnin'); } }"
                + "customElements.define('x-btn', XBtn, { extends: 'button' });"
        );
        Assert.Equal(expected, page.Do(source));
    }

    [Theory]
    [InlineData("constructor() { super(); throw new Error('no'); }", "false E:Uncaught Error: no")]
    [InlineData("constructor() { return document.createElement('p'); }", "false E:Uncaught ")]
    public void A_constructor_that_fails_leaves_an_undefined_element(string constructor, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Do(
            $"customElements.define('x-bad', class extends HTMLElement {{ {constructor} }}); var bad = document.createElement('x-bad');"
        );
        Assert.StartsWith(expected, page.Do("[bad.matches(':defined'), take()].join(' ')"));
    }

    [Fact]
    public void WhenDefined_waits_for_the_name()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Script
                + "class Late extends HTMLElement {} customElements.whenDefined('x-late').then(c => log.push(c.name));"
                + "setTimeout(() => { log.push('then'); customElements.define('x-late', Late); }, 5);"
        );
        Assert.Equal("", page.Eval("take()"));
        page.Advance(5);
        page.Settle();
        Assert.Equal("then Late", page.Eval("take()"));
    }

    [Theory]
    [InlineData("[...new FormData(form)].join(';')", "n,v")]
    [InlineData("e.inside.form === form", "true")]
    [InlineData("form.elements.length", "1")]
    [InlineData("e.inside.states.add('on'); e.matches(':state(on)') + ',' + e.matches(':state(off)')", "true,false")]
    [InlineData(
        "e.inside.setValidity({ valueMissing: true }, 'need', e); [form.checkValidity(), e.inside.validationMessage, e.matches(':invalid')].join()",
        "false,need,true"
    )]
    public void An_element_can_be_a_field_of_a_form(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<form id=form><x-in id=e name=n></x-in></form>",
            "customElements.define('x-in', class extends HTMLElement { static formAssociated = true; "
                + "constructor() { super(); this.inside = this.attachInternals(); this.inside.setFormValue('v'); } });"
        );
        Assert.Equal(expected, page.Do(source));
    }

    [Fact]
    public void Elements_that_make_each_other_without_end_do_not_end_the_process()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=box></div>",
            "customElements.define('x-a', class extends HTMLElement { connectedCallback() { this.append(document.createElement('x-a')); } });"
                + "try { document.getElementById('box').append(document.createElement('x-a')); } catch (e) {} var after = 1;"
        );
        Assert.Equal("true", page.Do("document.querySelectorAll('x-a').length > 10"));
    }
}
