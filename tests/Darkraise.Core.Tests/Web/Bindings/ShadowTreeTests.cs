namespace Darkraise.Tests.Web.Bindings;

// Shadow trees and their slots as scripts, styles, events and the layout have them, with Chrome's answers.
[Trait("Category", "Webview")]
public class ShadowTreeTests
{
    private const string Body =
        "<style>body{margin:0;font:16px/20px WebBox}</style><div id=host>t1<b slot=a>x</b><u>y</u><!--c--><s slot=none>z</s></div>";

    private const string Script = """
        const host = document.getElementById('host'), root = host.attachShadow({ mode: 'open' });
        root.innerHTML = '<slot name=a id=sa><i>fa</i></slot><slot id=sd>fd</slot><slot name=a id=sa2></slot>';
        const $ = id => root.getElementById(id), names = nodes => nodes.map(n => n.nodeName).join();
        const failure = f => { try { f(); return 'none'; } catch (e) { return e.name + ': ' + e.message; } };
        """;

    private static string Eval(string source, string body = Body, string script = Script)
    {
        using Scripted.Page page = Scripted.Open(body, script);
        return page.Do(source);
    }

    [Theory]
    [InlineData("names($('sa').assignedNodes())", "B")]
    [InlineData("names($('sd').assignedNodes())", "#text,U")]
    [InlineData("names($('sd').assignedElements())", "U")]
    [InlineData("names($('sa2').assignedNodes())", "")]
    [InlineData("host.querySelector('b').assignedSlot.id", "sa")]
    [InlineData("String(host.querySelector('s').assignedSlot)", "null")]
    [InlineData("host.querySelector('b').slot = ''; names($('sa').assignedNodes({ flatten: true }))", "I")]
    [InlineData("host.querySelector('b').slot = ''; names($('sd').assignedNodes())", "#text,B,U")]
    [InlineData("document.querySelector('#sd') + ',' + document.getElementById('sd')", "null,null")]
    [InlineData("root.querySelectorAll('slot').length + ',' + host.children.length", "3,3")]
    [InlineData(
        "$('sd').getRootNode() === root && $('sd').getRootNode({ composed: true }) === document && $('sd').isConnected",
        "true"
    )]
    [InlineData(
        "[root, root.nodeName, root.mode, root.host === host, root.parentNode].join()",
        "[object ShadowRoot],#document-fragment,open,true,"
    )]
    [InlineData("$('sd').part = 'a b'; $('sd').part.add('c'); $('sd').getAttribute('part')", "a b c")]
    [InlineData("host.innerHTML.includes('slot id') + ',' + host.textContent", "false,t1xyz")]
    public void Slots_show_what_the_host_holds(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData(
        "host.attachShadow({ mode: 'open' })",
        "NotSupportedError: Failed to execute 'attachShadow' on 'Element': Shadow root cannot be created on a host which already hosts a shadow tree."
    )]
    [InlineData(
        "document.createElement('img').attachShadow({ mode: 'open' })",
        "NotSupportedError: Failed to execute 'attachShadow' on 'Element': This element does not support attachShadow"
    )]
    [InlineData(
        "root.append(host)",
        "HierarchyRequestError: Failed to execute 'append' on 'DocumentFragment': The new child element contains the parent."
    )]
    [InlineData(
        "root.cloneNode(true)",
        "NotSupportedError: Failed to execute 'cloneNode' on 'Node': ShadowRoot nodes are not clonable."
    )]
    public void What_a_tree_does_not_take(string source, string expected) =>
        Assert.Equal(expected, Eval($"failure(() => {source})"));

    [Fact]
    public void A_closed_tree_is_told_nowhere()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=h>x</div>",
            "const h = document.getElementById('h'), r = h.attachShadow({ mode: 'closed' }); r.innerHTML = '<i><b id=b>secret</b></i>';"
                + "let seen = []; h.addEventListener('q', e => seen.push(e.composedPath().length, e.target === h));"
                + "r.getElementById('b').dispatchEvent(new Event('q', { bubbles: true, composed: true }));"
        );
        Assert.Equal("null,5,true", page.Do("[String(h.shadowRoot), ...seen].join()"));
        Assert.Equal("x|x|h", page.Do("[h.innerHTML, h.getHTML(), document.elementFromPoint(20, 12).id].join('|')"));
        Assert.Equal("", page.Do("getSelection().selectAllChildren(document.body); String(getSelection()).trim()"));
    }

    [Theory]
    [InlineData("true", "root:deep:8 host:host:8 body:host:8")]
    [InlineData("false", "root:deep:3")]
    public void An_event_leaves_the_tree_when_it_is_composed(string composed, string expected) =>
        Assert.Equal(
            expected,
            Eval(
                "var said = [], say = name => e => said.push(name + ':' + e.target.id + ':' + e.composedPath().length);"
                    + "var deep = $('sa').appendChild(document.createElement('i')); deep.id = 'deep';"
                    + "root.addEventListener('p', say('root')); host.addEventListener('p', say('host')); document.body.addEventListener('p', say('body'));"
                    + $"deep.dispatchEvent(new Event('p', {{ bubbles: true, composed: {composed} }})); said.join(' ')"
            )
        );

    [Fact]
    public void A_change_of_what_a_slot_shows_is_told()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Script
                + "var told = []; root.addEventListener('slotchange', e => told.push(e.target.id)); setTimeout(() => { told.length = 0;"
                + "host.append(document.createElement('em')); host.querySelector('b').remove(); told.push('done'); }, 5);"
        );
        page.Advance(5);
        page.Settle();
        Assert.Equal("done,sd,sa", page.Eval("told.join()"));
    }

    [Theory]
    [InlineData(
        "<label for=i id=l>x</label><input id=i type=checkbox>",
        "r.getElementById('l').click(); r.getElementById('i').checked",
        "true"
    )]
    [InlineData(
        "<label><input id=i type=checkbox><slot></slot></label>",
        "h.firstChild.click(); r.getElementById('i').checked",
        "true"
    )]
    [InlineData(
        "<form id=f><input></form><input form=f>",
        "r.getElementById('f').elements.length + ',' + document.forms.length",
        "2,0"
    )]
    [InlineData("<a id=f href=#z><b>x</b></a>", "r.querySelector('b').click(); location.hash", "#z")]
    [InlineData("<i></i>", "getComputedStyle(h.firstChild).color", "rgb(0, 0, 0)")]
    [InlineData("<i></i>", "getComputedStyle(h.firstChild).textDecorationLine", "underline")]
    public void What_a_tree_names_and_activates_is_its_own(string markup, string source, string expected) =>
        Assert.Equal(
            expected,
            Eval(
                source,
                "<div id=h><u>x</u></div>",
                $"const h = document.getElementById('h'), r = h.attachShadow({{ mode: 'open' }}); r.innerHTML = `{markup}`;"
            )
        );

    [Theory]
    [InlineData("<div id=h><template shadowrootmode=open><p>in</p><slot></slot></template><b>l</b></div>", "true,<b>l</b>")]
    [InlineData("<div id=h><template shadowrootmode=closed><p>in</p></template><b>l</b></div>", "false,<b>l</b>")]
    [InlineData("<div id=h><template shadowrootmode=no></template></div>", "false,<template shadowrootmode=\"no\"></template>")]
    public void Markup_can_bring_a_tree(string body, string expected) =>
        Assert.Equal(expected, Eval("var h = document.getElementById('h'); [!!h.shadowRoot, h.innerHTML].join()", body, ""));

    [Theory]
    [InlineData("innerHTML = m; !!d.firstChild.shadowRoot", "false")]
    [InlineData("setHTMLUnsafe(m); !!d.firstChild.shadowRoot", "true")]
    public void Markup_of_a_script_brings_one_only_when_it_says_so(string source, string expected) =>
        Assert.Equal(
            expected,
            Eval("var d = document.createElement('div'), m = '<p><template shadowrootmode=open>x</template></p>'; d." + source)
        );

    // The host's children stand where their slots are: 100 pixels down, after the tree's own block.
    [Fact]
    public void The_layout_shows_the_tree_with_what_its_slots_hold()
    {
        const string script = """
            const h = document.getElementById('h'), r = h.attachShadow({ mode: 'open', delegatesFocus: true });
            r.innerHTML = '<style>div{height:100px;background:red}::slotted(p){margin:0;height:30px}</style><div id=d></div><slot></slot><input id=f>';
            """;
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0}</style><section id=h><p id=p>x</p><u slot=no id=u>y</u></section>",
            script
        );
        Assert.Equal("100,30", page.Do("var b = document.getElementById('p').getBoundingClientRect(); [b.top, b.height].join()"));
        Assert.Equal("0", page.Do("document.getElementById('u').getBoundingClientRect().height"));
        Assert.Equal("h,d", page.Do("[document.elementFromPoint(5, 50).id, r.elementFromPoint(5, 50).id].join()"));
        Assert.Equal("p", page.Do("document.elementFromPoint(5, 110).id"));
        Assert.Equal("h,f", page.Do("h.focus(); [document.activeElement.id, r.activeElement.id].join()"));
    }

    [Theory]
    [InlineData(":host{outline-offset:7px}", "host", "7px", "outline-offset")]
    [InlineData(":host(.on){outline-offset:7px}", "host", "7px", "outline-offset")]
    [InlineData(":host(.off){outline-offset:7px}", "host", "0px", "outline-offset")]
    [InlineData(":host-context(.dark){outline-offset:7px}", "host", "7px", "outline-offset")]
    [InlineData(":host:has(div){outline-offset:7px}", "host", "7px", "outline-offset")]
    [InlineData("*{outline-offset:7px}", "host", "0px", "outline-offset")]
    [InlineData(":host:hover,:host.on{outline-offset:7px}", "host", "0px", "outline-offset")]
    [InlineData(":host>div{outline-offset:7px}", "inner", "7px", "outline-offset")]
    [InlineData(".dark div{outline-offset:7px}", "inner", "0px", "outline-offset")]
    [InlineData("::slotted(b){outline-offset:7px}", "light", "7px", "outline-offset")]
    [InlineData("div>slot::slotted(*){outline-offset:7px}", "light", "7px", "outline-offset")]
    [InlineData("::slotted(div b){outline-offset:7px}", "light", "0px", "outline-offset")]
    [InlineData("b{outline-offset:7px}", "light", "0px", "outline-offset")]
    [InlineData("slot{letter-spacing:3px}", "light", "3px", "letter-spacing")]
    [InlineData(":host{color:red}", "host", "rgb(1, 1, 1)", "color")]
    [InlineData(":host{color:rgb(2,2,2)!important}", "host", "rgb(2, 2, 2)", "color")]
    [InlineData("div{margin-top:4px}", "inner", "9px", "margin-top")]
    [InlineData("div{margin-top:4px!important}", "inner", "4px", "margin-top")]
    [InlineData("div{outline-offset:var(--v)}", "inner", "11px", "outline-offset")]
    public void Styles_reach_into_a_tree_only_where_they_say_so(string sheet, string element, string expected, string property)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>#h{color:rgb(1,1,1);--v:11px}div{border:1px solid}#h::part(p){margin-top:9px}</style>"
                + "<div class=dark><section id=h class=on><b id=l>x</b></section></div>",
            "const host = document.getElementById('h'), r = host.attachShadow({ mode: 'open' });"
                + $"r.innerHTML = '<style>{sheet}</style><div part=p><slot></slot></div>';"
                + "const inner = r.querySelector('div'), light = document.getElementById('l');"
        );
        Assert.Equal(expected, page.Do($"getComputedStyle({element}).getPropertyValue('{property}')"));
        Assert.Equal("0px", page.Do("getComputedStyle(inner).borderTopWidth"));
    }
}
