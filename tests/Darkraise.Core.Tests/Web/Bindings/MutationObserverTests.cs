using Darkraise.Scripting;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// MutationObserver as Chrome 150 has it: one record per change, told in a microtask.
[Trait("Category", "Webview")]
public sealed class MutationObserverTests
{
    private const string Script = """
        const $ = id => document.getElementById(id);
        const N = n => n === null ? '-' : n.nodeType === 3 ? "'" + n.data + "'" : n.id || n.nodeName.toLowerCase();
        const L = l => '[' + [...l].map(N).join(' ') + ']';
        const F = r => [r.type, N(r.target)].concat(r.type === 'childList' ? ['+' + L(r.addedNodes), '-' + L(r.removedNodes), N(r.previousSibling), N(r.nextSibling)]
          : r.type === 'attributes' ? [r.attributeName, r.attributeNamespace, r.oldValue] : [r.oldValue]).map(String).join(' ');
        const T = o => o.takeRecords().map(F).join('; ');
        const W = (target, options) => { const o = new MutationObserver(() => {}); o.observe(target, options); return o; };
        const all = { subtree: true, childList: true, attributes: true, characterData: true, attributeOldValue: true, characterDataOldValue: true };
        var log = [];
        """;

    private const string Body =
        "<div id=host><p id=a>one</p><p id=b>two<i id=i>x</i></p><p id=c title=t></p></div><details id=d><summary id=s>S</summary>x</details>";

    private static Scripted.Page Open(WebLimits? limits = null) => Scripted.Open(Body, Script, limits: limits);

    private static void Run(Scripted.Page page, string script)
    {
        Assert.Null(page.View.Dom!.Engine.Evaluate(script).Error);
        page.View.Dom!.Checkpoint();
        page.Settle();
    }

    [Theory]
    [InlineData("$('host').append(document.createElement('u'))", "childList host +[u] -[] c -")]
    [InlineData("$('host').insertBefore($('c'), $('a'))", "childList host +[] -[c] b -; childList host +[c] -[] - a")]
    [InlineData("$('host').append($('i'))", "childList b +[] -[i] 'two' -; childList host +[i] -[] c -")]
    [InlineData("$('b').remove()", "childList host +[] -[b] a c")]
    [InlineData("$('host').textContent = 'new'", "childList host +['new'] -[a b c] - -")]
    [InlineData("$('host').textContent = ''", "childList host +[] -[a b c] - -")]
    [InlineData("$('b').innerHTML = '<b>1</b><s>2</s>'", "childList b +[b s] -['two' i] - -")]
    [InlineData("$('b').outerHTML = '<b>1</b><s>2</s>'", "childList host +[b s] -[b] a c")]
    [InlineData("$('host').replaceChild($('a'), $('b'))", "childList host +[] -[a] - b; childList host +[a] -[b] - c")]
    [InlineData("$('host').replaceChild($('c'), $('a'))", "childList host +[] -[c] b -; childList host +[c] -[a] - b")]
    [InlineData("$('a').replaceWith('x', $('c'))", "childList host +[] -[c] b -; childList host +['x' c] -[a] - b")]
    [InlineData("$('host').replaceChildren($('b'), 'z')", "childList host +[] -[b] a c; childList host +[b 'z'] -[a c] - -")]
    [InlineData("$('host').replaceChildren()", "childList host +[] -[a b c] - -")]
    [InlineData("$('a').insertAdjacentHTML('afterend', '<b>1</b><s>2</s>')", "childList host +[b s] -[] a b")]
    [InlineData("$('a').before($('i'), 'q')", "childList b +[] -[i] 'two' -; childList host +[i 'q'] -[] - a")]
    [InlineData("$('a').firstChild.data = 'uno'", "characterData 'uno' one")]
    [InlineData(
        "$('c').title = 'n'; $('c').setAttribute('TITLE', 'n'); $('c').removeAttribute('title'); $('c').removeAttribute('nope')",
        "attributes c title null t; attributes c title null n; attributes c title null n"
    )]
    [InlineData(
        "$('c').classList.add('k'); $('c').dataset.fooBar = 1; $('c').style.color = 'red'",
        "attributes c class null null; attributes c data-foo-bar null null; attributes c style null null"
    )]
    [InlineData(
        "{ const b = $('b'); b.remove(); b.append('late'); b.firstChild.data = 'later'; }",
        "childList host +[] -[b] a c; childList b +['late'] -[] i -; characterData 'later' two"
    )]
    [InlineData(
        "$('a').append('1', '2'); o.takeRecords(); $('a').normalize()",
        "characterData 'one12' one; childList a +[] -['1'] 'one12' '2'; childList a +[] -['2'] 'one12' -"
    )]
    public void A_change_gives_one_record(string change, string expected)
    {
        using Scripted.Page page = Open();
        Run(page, $"var o = W($('host'), all); {change}; log = T(o);");
        Assert.Equal(expected, page.Eval("log"));
        Assert.Empty(page.ScriptIssues);
    }

    [Theory]
    [InlineData(
        "{ const o = W($('c'), { attributeFilter: ['title', 'id'] }); $('c').lang = 'x'; $('c').title = 'y'; log = T(o); }",
        "attributes c title null null"
    )]
    [InlineData(
        "{ const o = W($('c'), { attributeOldValue: true }); $('c').title = 'y'; log = T(o); }",
        "attributes c title null t"
    )]
    [InlineData(
        "{ const o = W($('host'), { attributes: true, subtree: true }); o.observe($('c'), { attributeOldValue: true }); $('c').title = 'y'; log = T(o); }",
        "attributes c title null t"
    )]
    [InlineData("{ const o = W($('host'), { childList: true }); $('b').append('q'); $('a').title = 1; log = T(o); }", "")]
    [InlineData(
        "{ const o = W($('b'), { childList: true }); o.observe($('b'), { attributes: true }); $('b').append('1'); $('b').title = 1; log = T(o); }",
        "attributes b title null null"
    )]
    [InlineData(
        "{ const o = W($('b'), { childList: true }); $('b').append('1'); o.disconnect(); $('b').append('2'); log = T(o); }",
        ""
    )]
    [InlineData(
        "{ const f = document.createDocumentFragment(); f.append('1', '2'); const o = W(f, { childList: true }); $('a').append(f); log = T(o); }",
        "childList #document-fragment +[] -['1' '2'] - -"
    )]
    [InlineData(
        "{ const o = W($('host'), all); $('b').append('q'); const r = o.takeRecords()[0]; log = [Object.prototype.toString.call(r), r.oldValue, r.attributeName, r.addedNodes === r.addedNodes, r.removedNodes.length, r.addedNodes instanceof NodeList, r instanceof MutationRecord].join(); }",
        "[object MutationRecord],,,true,0,true,true"
    )]
    public void A_watch_hears_what_it_asked_for(string script, string expected)
    {
        using Scripted.Page page = Open();
        Run(page, script);
        Assert.Equal(expected, page.Eval("log"));
    }

    [Theory]
    [InlineData("new MutationObserver()", "Failed to construct 'MutationObserver': 1 argument required, but only 0 present.")]
    [InlineData("new MutationObserver(1)", "Failed to construct 'MutationObserver': parameter 1 is not of type 'Function'.")]
    [InlineData(
        "W($('host'), {})",
        "Failed to execute 'observe' on 'MutationObserver': The options object must set at least one of 'attributes', 'characterData', or 'childList' to true."
    )]
    [InlineData(
        "W($('host'), { subtree: true })",
        "Failed to execute 'observe' on 'MutationObserver': The options object must set at least one of 'attributes', 'characterData', or 'childList' to true."
    )]
    [InlineData("W(1, {})", "Failed to execute 'observe' on 'MutationObserver': parameter 1 is not of type 'Node'.")]
    [InlineData(
        "W($('host'), { attributes: false, attributeOldValue: true })",
        "Failed to execute 'observe' on 'MutationObserver': The options object may only set 'attributeOldValue' to true when 'attributes' is true or not present."
    )]
    [InlineData(
        "W($('host'), { attributes: false, attributeFilter: [] })",
        "Failed to execute 'observe' on 'MutationObserver': The options object may only set 'attributeFilter' when 'attributes' is true or not present."
    )]
    [InlineData(
        "W($('host'), { characterData: false, characterDataOldValue: true })",
        "Failed to execute 'observe' on 'MutationObserver': The options object may only set 'characterDataOldValue' to true when 'characterData' is true or not present."
    )]
    [InlineData(
        "W($('host'), 5)",
        "Failed to execute 'observe' on 'MutationObserver': The provided value is not of type 'MutationObserverInit'."
    )]
    [InlineData(
        "W($('host'), { attributeFilter: 5 })",
        "Failed to execute 'observe' on 'MutationObserver': Failed to read the 'attributeFilter' property from 'MutationObserverInit': The provided value cannot be converted to a sequence."
    )]
    public void Options_that_ask_for_nothing_are_refused(string source, string expected)
    {
        using Scripted.Page page = Open();
        Assert.Equal($"TypeError: {expected}", page.Throws(source));
    }

    [Fact]
    public void Observers_are_told_in_a_microtask_in_the_order_they_were_made()
    {
        using Scripted.Page page = Open();
        Run(
            page,
            """
            const mk = (n, f) => new MutationObserver(function (r, o) { log.push(n + r.length + (this === o)); f && f(); });
            const o1 = mk('first'), o2 = mk('second', () => { throw new Error('bad'); }), o3 = mk('third');
            window.onerror = m => { log.push(m); return true; };
            for (const o of [o3, o2, o1]) o.observe($('a'), { attributes: true });
            Promise.resolve().then(() => log.push('p1'));
            $('a').title = 1; $('a').lang = 2;
            Promise.resolve().then(() => log.push('p2'));
            """
        );
        Assert.Equal("p1 first2true second2true Uncaught Error: bad third2true p2", page.Eval("log.join(' ')"));
        Assert.Empty(page.ScriptIssues);
    }

    [Fact]
    public void A_removed_subtree_is_heard_until_the_observers_are_told()
    {
        using Scripted.Page page = Open();
        Run(
            page,
            """
            const o = new MutationObserver(r => log.push(r.map(F).join('; '))), i = $('i');
            o.observe($('b'), { attributes: true, subtree: true });
            i.remove(); i.title = 1;
            Promise.resolve().then(() => { i.title = 2; log.push('after'); });
            """
        );
        Assert.Equal("attributes i title null null|after", page.Eval("log.join('|')"));
    }

    [Fact]
    public void What_the_user_opens_is_heard()
    {
        using Scripted.Page page = Open();
        Run(page, "new MutationObserver(r => log.push(r.map(F).join('; '))).observe($('d'), { attributes: true });");
        Run(page, "setTimeout(() => $('s').click())");
        Assert.Equal("attributes d open null null", page.Eval("log.join('|')"));
    }

    [Fact]
    public void An_observer_that_changes_what_it_watches_ends_with_its_task()
    {
        using Scripted.Page page = Open(
            new WebLimits { Scripts = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(200) } }
        );
        page.View.Dom!.Engine.Evaluate(
            "new MutationObserver(() => $('a').title += '').observe($('a'), { attributes: true }); $('a').title = 1;"
        );
        page.View.Dom!.Checkpoint();
        Assert.Contains(page.ScriptIssues, issue => issue.Kind == PageIssueKind.Limit);
    }

    // Records nobody takes, and nodes watched and let go, are held by the page.
    [Theory]
    [InlineData(
        "const o = W($('a'), { attributes: true, attributeOldValue: true }); for (let i = 0; i < 1e6; i++) $('a').title = i;"
    )]
    [InlineData(
        "const o = new MutationObserver(() => {}); for (let i = 0; i < 1e6; i++) o.observe(document.createElement('p'), { attributes: true });"
    )]
    [InlineData(
        "const o = W($('host'), { attributes: true, subtree: true }); for (let i = 0; i < 1e6; i++) { const p = document.createElement('p'); $('a').append(p); p.remove(); }"
    )]
    public void What_observers_keep_is_counted(string script)
    {
        using Scripted.Page page = Open(new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 16 * 1024 * 1024 } });
        ScriptResult result = page.View.Dom!.Engine.Evaluate(script);
        Assert.Equal("The scripts hold more than 16 MiB", result.Error?.Message);
    }

    // Read from Chrome 150: what a style has already is no change of it, and its whole text is written once.
    [Theory]
    [InlineData("$('c').style.color = 'red'; $('c').style.color = 'RED'", "attributes c style null null")]
    [InlineData("$('c').style.margin = '1px'; $('c').style.marginTop = '1px'", "attributes c style null null")]
    [InlineData("$('c').style.margin = 'var(--m)'; $('c').style.margin = 'var(--m)'", "attributes c style null null")]
    [InlineData("$('c').style.setProperty('--x', '1'); $('c').style.setProperty('--x', '1')", "attributes c style null null")]
    [InlineData(
        "$('c').style.color = 'red'; $('c').style.setProperty('color', 'red', 'important')",
        "attributes c style null null; attributes c style null color: red;"
    )]
    [InlineData("$('c').style.cssText = 'zzz:1;color:RED'", "attributes c style null null")]
    public void A_style_tells_of_a_change_once(string change, string records)
    {
        using Scripted.Page page = Open();
        Run(page, $"const o = W($('host'), all); {change}; log.push(T(o));");
        Assert.Equal(records, page.Eval("log[0]"));
    }

    [Fact]
    public void An_observer_that_sets_the_style_it_watches_hears_of_it_once()
    {
        using Scripted.Page page = Open();
        Run(
            page,
            "new MutationObserver(() => { log.push(1); $('c').style.color = 'red'; }).observe($('c'), { attributes: true }); $('c').style.color = 'red';"
        );
        Assert.Equal("1", page.Eval("log.length"));
        Assert.Equal("1,1,1", page.Eval("[MutationObserver, ResizeObserver, IntersectionObserver].map(f => f.length)"));
    }
}
