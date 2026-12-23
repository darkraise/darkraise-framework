using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Dispatch as a script sees it (DOM §2.9), each answer Chrome 150's.
[Trait("Category", "Webview")]
public sealed class EventDispatchTests
{
    private const string Body =
        "<div id=d><button id=k>k</button><input id=c type=checkbox></div><script>const $ = id => document.getElementById(id);</script>";

    private const string On =
        "var out = []; const d = $('d'), k = $('k'), c = $('c'), on = (el, t, f, o) => el.addEventListener(t, f, o);";

    [Theory]
    [InlineData(
        "const e = new Event('x'); out.push(e.bubbles, e.cancelable, e.isTrusted, e.defaultPrevented, e.eventPhase, String(e.target), e.returnValue, typeof e.timeStamp)",
        "false,false,false,false,0,null,true,number"
    )]
    [InlineData(
        "on(d, 'x', e => e.preventDefault()); out.push(d.dispatchEvent(new Event('x', { cancelable: true })), d.dispatchEvent(new Event('x')))",
        "false,true"
    )]
    [InlineData(
        "on(d, 'y', e => { e.preventDefault(); out.push(e.defaultPrevented); }, { passive: true }); d.dispatchEvent(new Event('y', { cancelable: true }))",
        "false"
    )]
    [InlineData(
        "d.onkeyup = () => false; const e = new Event('keyup', { cancelable: true }); d.dispatchEvent(e); out.push(e.defaultPrevented)",
        "true"
    )]
    [InlineData(
        "on(window, 'w', e => out.push(e.detail.a, e.target.id)); k.dispatchEvent(new CustomEvent('w', { detail: { a: 1 }, bubbles: true }))",
        "1,k"
    )]
    [InlineData(
        "on(d, 'o', () => out.push('once'), { once: true }); d.dispatchEvent(new Event('o')); d.dispatchEvent(new Event('o'))",
        "once"
    )]
    [InlineData(
        "out.push(new Event('x', { composed: true }).composed, new Event('x').composed, new Event('x', null).bubbles, Event.AT_TARGET, new Event('x').BUBBLING_PHASE, Object.keys(Event).join(' '))",
        "true,false,false,2,3,NONE CAPTURING_PHASE AT_TARGET BUBBLING_PHASE"
    )]
    // A handler set again after null is the newest listener; one replaced keeps its place.
    [InlineData(
        "const f = n => () => out.push(n); k.onclick = f('a'); on(k, 'click', f('b')); k.onclick = null; k.onclick = f('c'); k.click(); k.onclick = f('d'); k.click()",
        "b,c,b,d"
    )]
    [InlineData(
        "on(k, 'click', () => { k.onclick = null; k.onclick = () => out.push('new'); }, { once: true }); k.onclick = () => out.push('old'); k.click(); out.push('|'); k.click()",
        "|,new"
    )]
    // Targets a script makes.
    [InlineData(
        "const t = new EventTarget(); on(t, 'a', function (e) { e.preventDefault(); out.push(this === t, e.target === t, e.eventPhase, e.composedPath()[0] === t, e.composedPath().length); }); out.push(t.dispatchEvent(new Event('a', { cancelable: true })), String(t))",
        "true,true,2,true,1,false,[object EventTarget]"
    )]
    [InlineData(
        "class S extends EventTarget { constructor() { super(); this.n = 1; } hit() { return this.dispatchEvent(new CustomEvent('h', { detail: 3 })); } } const s = new S(); on(s, 'h', e => out.push(e.detail)); s.hit(); out.push(s instanceof S, s instanceof EventTarget, s.n)",
        "3,true,true,1"
    )]
    // A listener taken out while the event is at its target does not run; one put in waits for the next event.
    [InlineData(
        "const h = () => out.push('h'); on(d, 'r', () => { d.removeEventListener('r', h); out.push('g'); on(d, 'r', () => out.push('late')); }); on(d, 'r', h); d.dispatchEvent(new Event('r'))",
        "g"
    )]
    [InlineData(
        "on(d, 's', e => { e.stopImmediatePropagation(); out.push('s1'); }); on(d, 's', () => out.push('s2')); d.dispatchEvent(new Event('s'))",
        "s1"
    )]
    [InlineData(
        "on(d, 'p', e => e.stopPropagation(), true); on(k, 'p', () => out.push('k')); k.dispatchEvent(new Event('p'))",
        ""
    )]
    [InlineData(
        "const e = new Event('q'); on(d, 'q', () => { try { d.dispatchEvent(e); } catch (x) { out.push(x.name, x.message); } }); d.dispatchEvent(e)",
        "InvalidStateError,Failed to execute 'dispatchEvent' on 'EventTarget': The event is already being dispatched."
    )]
    [InlineData(
        "const m = new MouseEvent('click', { clientX: 5, clientY: 6, ctrlKey: true, button: 2 }); out.push(m.clientX, m.pageX, m.x, m.offsetX, m.ctrlKey, m.button, m.buttons, m.detail, String(m.relatedTarget), String(m.view))",
        "5,5,5,5,true,2,0,0,null,null"
    )]
    // A script's own click activates what the user's does, if it is a mouse event.
    [InlineData(
        "c.dispatchEvent(new MouseEvent('click')); out.push(c.checked); c.dispatchEvent(new Event('click')); out.push(c.checked)",
        "true,true"
    )]
    [InlineData(
        "const e = new KeyboardEvent('keydown', { key: 'Escape', code: 'Escape', keyCode: 27 }); out.push(e.key, e.code, e.keyCode, e.which, e.repeat, e.getModifierState('Shift'), Object.prototype.toString.call(e), e instanceof UIEvent)",
        "Escape,Escape,27,27,false,false,[object KeyboardEvent],true"
    )]
    [InlineData(
        "on(k, 'click', { handleEvent(e) { out.push(this !== k, e.currentTarget === k, e.isTrusted, e.detail, e.pointerId, e.composedPath().length); } }); k.click()",
        "true,true,false,0,-1,6"
    )]
    // click() again from its own listener does nothing; at another element it does.
    [InlineData("on(k, 'click', () => { out.push('k'); k.click(); c.click(); }); k.click(); out.push(c.checked)", "k,true")]
    [InlineData("k.disabled = true; on(k, 'click', () => out.push('k')); k.click()", "")]
    [InlineData(
        "on(k, 'focus', () => out.push('focus')); on(k, 'blur', () => out.push('blur ' + document.activeElement.localName)); k.focus(); c.focus(); out.push(document.activeElement.id)",
        "focus,blur body,c"
    )]
    // A blur listener that moves the focus itself wins.
    [InlineData(
        "document.body.insertAdjacentHTML('beforeend', '<input id=z>'); on(k, 'blur', () => $('z').focus()); k.focus(); c.focus(); out.push(document.activeElement.id)",
        "z"
    )]
    public void Events_go_as_in_a_browser(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, $"{{ {On} {script}; window.result = out.join(); }}");
        Assert.Empty(page.ScriptIssues);
        Assert.Equal(expected, page.Eval("window.result"));
    }

    [Theory]
    [InlineData(
        "$('d').dispatchEvent({})",
        "TypeError: Failed to execute 'dispatchEvent' on 'EventTarget': parameter 1 is not of type 'Event'."
    )]
    [InlineData(
        "$('d').dispatchEvent()",
        "TypeError: Failed to execute 'dispatchEvent' on 'EventTarget': 1 argument required, but only 0 present."
    )]
    [InlineData("new Event()", "TypeError: Failed to construct 'Event': 1 argument required, but only 0 present.")]
    [InlineData(
        "Event('x')",
        "TypeError: Failed to construct 'Event': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
    )]
    [InlineData(
        "new CustomEvent('x', 5)",
        "TypeError: Failed to construct 'CustomEvent': The provided value is not of type 'CustomEventInit'."
    )]
    [InlineData(
        "$('d').addEventListener('x', 'f')",
        "TypeError: Failed to execute 'addEventListener' on 'EventTarget': parameter 2 is not of type 'Object'."
    )]
    [InlineData(
        "EventTarget()",
        "TypeError: Failed to construct 'EventTarget': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
    )]
    [InlineData("Object.create(Event.prototype).type", "TypeError: Illegal invocation")]
    [InlineData(
        "Object.getOwnPropertyDescriptor(MouseEvent.prototype, 'clientX').get.call(new Event('x'))",
        "TypeError: Illegal invocation"
    )]
    public void Wrong_uses_throw(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body);
        Assert.Equal(expected, page.Throws(script));
    }

    [Fact]
    public void Phases_run_in_order_with_the_microtasks_a_listener_leaves()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            """
            var log = [];
            const micro = name => Promise.resolve().then(() => log.push(name));
            $('k').addEventListener('click', e => { log.push('first ' + e.eventPhase); micro('micro'); });
            $('k').addEventListener('click', () => log.push('second'));
            $('d').addEventListener('click', e => log.push('capture ' + e.eventPhase), true);
            $('d').addEventListener('click', e => log.push('bubble ' + e.eventPhase));
            window.addEventListener('click', e => log.push('window ' + e.eventPhase));
            """
        );
        Page.WebInteraction.Click(page.View, "#k");
        Assert.Equal("capture 1,first 2,micro,second,bubble 3,window 3", page.Eval("log"));
        // With the script still running, its microtasks wait for its end.
        Assert.Equal(
            "capture 1,first 2,second,bubble 3,window 3,after",
            page.Eval("(log = [], $('k').click(), log.push('after'), log)")
        );
    }

    [Fact]
    public void The_windows_error_event_hears_what_no_script_caught()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            """
            var out = [];
            window.onerror = function (m, f, l, c, e) { out.push([m, l > 0, c > 0, e.message, this === window].join(' | ')); return m.includes('hush'); };
            $('d').addEventListener('t', () => { throw new TypeError(window.text); });
            $('d').addEventListener('t', () => out.push('goes on'));
            """
        );
        page.Eval("(text = 'bad', $('d').dispatchEvent(new Event('t')))");
        Assert.Equal("Uncaught TypeError: bad | true | true | bad | true,goes on", page.Eval("out"));
        Assert.Equal("TypeError: bad", Assert.Single(page.ScriptIssues).Message);
        // Taken by the page, it is not the user's to know; and an error in the handler itself is reported, not told again.
        page.Eval("(text = 'hush', $('d').dispatchEvent(new Event('t')))");
        Assert.Single(page.ScriptIssues);
        page.Eval(
            "(onerror = () => { throw new Error('in the handler'); }, text = 'worse', $('d').dispatchEvent(new Event('t')))"
        );
        Assert.Equal(
            ["TypeError: bad", "Error: in the handler", "TypeError: worse"],
            page.ScriptIssues.Select(item => item.Message)
        );
    }

    [Fact]
    public void Loading_tells_the_document_its_images_and_the_window()
    {
        using var folder = new Page.TempFolder();
        File.Copy(
            RepositoryFiles.Path("tests/assets/verification/webview/assets/icons/sword-a.png"),
            Path.Combine(folder.Path, "a.png")
        );
        string file = folder.Write(
            "page.html",
            """
            <body onload="log.push('onload ' + document.readyState)"><img id=a src=a.png onload="log.push('a')" onerror="log.push('a failed')"><img id=b src=none.png onerror="log.push('b failed')">
            <script>
            var log = [document.readyState];
            addEventListener('DOMContentLoaded', () => log.push('content ' + document.readyState));
            addEventListener('load', e => log.push('load ' + (e.target === document)));
            const late = new Image(); late.onload = () => log.push('late ' + late.naturalWidth); late.src = 'a.png';
            document.body.insertAdjacentHTML('beforeend', '<img src="gone.png" onerror="log.push(`inserted failed`)">');
            </script>
            """
        );
        var log = new List<string>();
        var host = new ManualWebHost();
        using WebPage view = WebPage.Create(Scripted.Options(log), host);
        view.LoadAsync(file);
        for (int i = 0; i < 4; i++)
        {
            host.RunUntilIdle();
            view.Update();
        }
        var page = new Scripted.Page(view, host, log);
        Assert.Equal(
            "loading,content interactive,late 128,a,b failed,inserted failed,onload complete,load true",
            page.Eval("log")
        );
        // The same source again loads again; moving the element does not.
        page.Eval("(log = [], late.src = 'a.png', document.body.append(late))");
        view.Update();
        page.Eval("document.body.prepend(late)");
        view.Update();
        Assert.Equal("late 128", page.Eval("log"));
    }

    [Fact]
    public void Resize_scroll_media_and_frames_come_with_an_update_in_that_order()
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=s style='height:50px;overflow:auto'><div style='height:500px'></div></div><div style='height:3000px'></div>",
            """
            var log = [];
            for (const t of ['resize', 'scroll']) addEventListener(t, e => log.push(t + ' ' + (e.target === document ? 'document' : e.target === window ? 'window' : e.target.id)), true);
            const wide = matchMedia('(min-width: 700px)');
            wide.addEventListener('change', e => log.push('media ' + e.matches + ' ' + e.media));
            wide.onchange = () => log.push('onchange');
            """
        );
        page.Eval(
            "[requestAnimationFrame(() => log.push('frame')), scrollTo(0, 50), document.getElementById('s').scrollTop = 20]"
        );
        page.View.SetViewport(600, 600);
        page.View.Update();
        Assert.Equal("resize window,scroll document,scroll s,media false (min-width: 700px),onchange,frame", page.Eval("log"));
        page.View.Update();
        Assert.Equal("6", page.Eval("log.length"));
        page.View.ScrollBy(0, 10);
        Assert.Equal(page.Host.Now, page.View.NextWake);
        page.View.Update();
        Assert.Equal("scroll document", page.Eval("log.at(-1)"));
    }

    [Fact]
    public void A_media_list_hears_of_the_displays_scale()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var log = [];
            matchMedia('(min-resolution: 1.5dppx)').onchange = e => log.push(e.matches + ' ' + devicePixelRatio);
            """
        );
        page.View.SetViewport(800, 600, deviceScale: 2);
        page.View.Update();
        page.View.SetViewport(800, 600, deviceScale: 1.25);
        page.View.Update();
        Assert.Equal("true 2,false 1.25", page.Eval("log"));
    }

    [Fact]
    public void Details_and_the_hash_tell_of_their_changes_later()
    {
        using Scripted.Page page = Scripted.Open(
            "<details id=t><summary>s</summary>x</details><p id=end>end</p>",
            """
            var log = [];
            const t = document.getElementById('t');
            t.addEventListener('toggle', e => log.push([e.oldState, e.newState, e.bubbles].join(' ')));
            addEventListener('hashchange', e => log.push([e.oldURL, e.newURL].join(' ')));
            """
        );
        page.Eval("(t.open = true, log.push('sync'))");
        page.View.Update();
        page.Eval("[t.open = false, t.open = true, t.open = false, location.hash = 'end', location.hash = 'end']");
        page.View.Update();
        Assert.Equal("sync,closed open false,open closed false,about:blank about:blank#end", page.Eval("log"));
    }

    [Fact]
    public void Details_made_open_tell_of_it()
    {
        using Scripted.Page page = Scripted.Open(
            "<details id=a open></details><details id=b open></details><template><details open></details></template><div id=h></div>",
            """
            var log = [];
            const hear = (e, name) => e.addEventListener('toggle', e => log.push(`${name} ${e.oldState} ${e.newState}`));
            hear(a, 'a'); hear(b, 'b'); b.open = false;
            addEventListener('DOMContentLoaded', () => log.push('ready')); addEventListener('load', () => log.push('load'));
            """
        );
        page.Settle();
        Assert.Equal("ready,a closed open,b closed closed,load", page.Eval("log"));
        page.Eval(
            "(log = [], h.innerHTML = '<details open></details>', hear(h.firstChild, 'inner'), hear(a.cloneNode(), 'clone'), hear(a.cloneNode(true), 'deep'), h.append(a))"
        );
        page.Settle();
        Assert.Equal("inner closed open,clone closed open,deep closed open", page.Eval("log"));
    }

    [Fact]
    public void A_field_tells_of_its_selection_later()
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=i value=hello>",
            "var log = []; addEventListener('select', e => log.push([e.target.id, i.selectionStart, i.selectionEnd, e.isTrusted, e.cancelable].join(' ')));"
        );
        page.Eval(
            "(i.setSelectionRange(0, 3), i.setSelectionRange(0, 3), i.selectionEnd = 2, i.value = 'hallo', log.push('sync'))"
        );
        page.Settle();
        Assert.Equal("sync,i 5 5 true false,i 5 5 true false", page.Eval("log"));
        page.View.FocusElement("#i");
        page.Eval("log = []");
        page.View.DispatchKey(new WebKeyEvent("ArrowLeft"));
        page.View.DispatchKey(new WebKeyEvent("a", WebModifiers.Control));
        page.Settle();
        Assert.Equal("i 0 5 true false", page.Eval("log"));
    }

    [Fact]
    public void An_attribute_of_the_body_is_a_listener_of_the_body_or_the_window_and_runs_once()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><body onclick="add('click', this)" onkeydown="add('keydown', this)" onscroll="add('scroll', this)">
            <p id=p>x</p><script>var log = []; const add = (type, on) => log.push(type + ' ' + (on === window ? 'window' : on.localName));</script>
            """
        );
        page.Eval("document.getElementById('p').click()");
        page.Eval("dispatchEvent(new Event('scroll'))");
        page.Eval("document.getElementById('p').dispatchEvent(new KeyboardEvent('keydown', { bubbles: true }))");
        Assert.Equal("click body,scroll window,keydown body", page.Eval("log"));
    }

    // A function an onclick attribute calls reads the event without being given it.
    [Fact]
    public void The_window_has_the_event_that_is_being_dispatched()
    {
        using Scripted.Page page = Scripted.Open(
            "<button id=b onclick='show()'>b</button><p id=p></p>",
            """
            var log = [typeof event, 'event' in window];
            function show() {
                log.push(event.target.id, window.event === event);
                document.getElementById('p').dispatchEvent(new Event('inner'));
                log.push(event.type);
            }
            document.getElementById('p').addEventListener('inner', () => log.push(event.type));
            document.getElementById('b').click();
            log.push(typeof event);
            window.event = 5;
            log.push(event);
            """
        );
        Assert.Empty(page.ScriptIssues);
        Assert.Equal("undefined,true,b,true,inner,click,undefined,5", page.Eval("log"));
    }
}
