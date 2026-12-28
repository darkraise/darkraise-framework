using Darkraise.Css;
using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Popovers and the buttons of popovers and dialogs, with Chrome 150's events and focus (less a dialog's beforetoggle and
// toggle, which do not fire here).
[Trait("Category", "Webview")]
public sealed class PopoverTests
{
    private const string Style = """
        <style>body{margin:0}button,input{display:block;width:60px;height:20px;margin:0;padding:0;border:0;box-sizing:border-box}form{margin:0}
        [popover],dialog{width:200px;height:100px;margin:0;border:0;padding:0;inset:auto}
        #a{left:300px;top:0}#b{left:300px;top:150px}#h{left:300px;top:300px}#m{left:550px;top:0}#n{left:550px;top:150px}#dlg{left:550px;top:300px}</style>
        """;

    private const string Body = """
        <button id=ba popovertarget=a>a</button><button id=bs popovertarget=a popovertargetaction=show>s</button><button id=bh popovertarget=a popovertargetaction=hide>h</button><button id=bm popovertarget=m>m</button><input id=out>
        <button id=cs commandfor=a command=show-popover>cs</button><button id=ct commandfor=a command=toggle-popover>ct</button><button id=cm commandfor=dlg command=show-modal>cm</button><button id=cx commandfor=a command=--mine>cx</button><button id=bad commandfor=a command=nope>bad</button>
        <form id=f><button id=fs popovertarget=a>fs</button><button id=fb type=button popovertarget=a>fb</button><button id=fc commandfor=a command=show-popover>fc</button></form>
        <div id=a popover>A<button id=bb popovertarget=b>b</button><input id=ia></div><div id=b popover=auto>B<input id=ib autofocus></div><div id=h popover=hint>H</div><div id=m popover=manual>M</div><div id=n popover=what>N</div><div id=plain>plain</div>
        <dialog id=dlg><button id=dc commandfor=dlg command=close value=bye>dc</button><button id=dr commandfor=dlg command=request-close>dr</button></dialog>
        """;

    private const string Script = """
        for (const e of document.querySelectorAll('[id]')) window[e.id] = e;
        var log = [];
        for (const t of ['click','beforetoggle','toggle','focus','blur','command','submit','close','cancel','pointerup'])
          addEventListener(t, e => { if (e.target === window || e.target === dlg && /toggle/.test(t)) return; log.push(e.type + ' ' + (e.target.id || e.target.localName) + (e.oldState !== undefined ? ' ' + e.oldState + '>' + e.newState + (e.cancelable ? '!' : '') : '') + (e.command ? ' ' + e.command + ' ' + e.source.id + (e.cancelable ? '!' : '') + (e.bubbles ? 'b' : ''): '')); if (e.type === 'submit') e.preventDefault(); }, true);
        const take = () => { const l = log.join(', '); log = []; return l; };
        const open = () => [a, b, h, m, n].filter(e => e.matches(':popover-open')).map(e => e.id).join('') + ' ' + (document.activeElement.id || document.activeElement.localName);
        const E = f => { try { return String(f()); } catch (e) { return e.name + ': ' + e.message; } };
        """;

    private static Scripted.Page Open() =>
        Scripted.OpenHtml($"<!doctype html><html><head>{Style}</head><body>{Body}<script>{Script}</script></body></html>");

    // Steps: "click <id or outside>", "down …", "up …", "key …", or a script; what is logged before "|" is dropped.
    private static void Do(Scripted.Page page, string steps)
    {
        foreach (string step in steps.Split("; "))
        {
            string[] words = step.Split(' ', 2);
            switch (words[0])
            {
                case "click" or "down" or "up":
                    (float X, float Y) at = (20, 500);
                    if (words[1] != "outside")
                    {
                        string[] place = page.Eval(
                                $"(r => [r.x + r.width / 2, r.y + r.height / 2])({words[1]}.getBoundingClientRect())"
                            )
                            .Split(',');
                        at = (
                            float.Parse(place[0], System.Globalization.CultureInfo.InvariantCulture),
                            float.Parse(place[1], System.Globalization.CultureInfo.InvariantCulture)
                        );
                    }
                    if (words[0] != "up")
                        WebInteraction.Down(page.View, at);
                    if (words[0] != "down")
                        WebInteraction.Up(page.View, at);
                    break;
                case "key":
                    page.View.DispatchKey(new WebKeyEvent(words[1]));
                    page.View.DispatchKeyUp(new WebKeyEvent(words[1]));
                    break;
                case "|":
                    page.Eval("take()");
                    break;
                default:
                    Assert.Null(page.View.Dom!.Engine.Evaluate(step).Error);
                    break;
            }
            page.Settle();
        }
    }

    [Theory]
    [InlineData("click ba", "a ba", "focus ba, pointerup ba, click ba, beforetoggle a closed>open!, toggle a closed>open")]
    [InlineData("click ba; |; click ba", " ba", "pointerup ba, click ba, beforetoggle a open>closed, toggle a open>closed")]
    [InlineData("click bs; |; click bs", "a bs", "pointerup bs, click bs")]
    [InlineData(
        "click ba; |; click bh",
        " bh",
        "blur ba, focus bh, pointerup bh, click bh, beforetoggle a open>closed, toggle a open>closed"
    )]
    [InlineData(
        "click ba; |; click bb",
        "ab ib",
        "blur ba, focus bb, pointerup bb, click bb, beforetoggle b closed>open!, blur bb, focus ib, toggle b closed>open"
    )]
    [InlineData(
        "click ba; click bb; |; click ia",
        "a ia",
        "blur ib, focus ia, beforetoggle b open>closed, pointerup ia, click ia, toggle b open>closed"
    )]
    [InlineData("click ba; click bb; ib.blur(); |; key Escape", "a body", "beforetoggle b open>closed, toggle b open>closed")]
    [InlineData("click ba; |; key Escape", " ba", "beforetoggle a open>closed, toggle a open>closed")]
    [InlineData(
        "click ba; |; click outside",
        " body",
        "blur ba, beforetoggle a open>closed, pointerup html, click html, toggle a open>closed"
    )]
    [InlineData("click ba; |; down a; up outside", "a body", "blur ba, pointerup html, click html")]
    [InlineData("click ba; |; down outside; up a", "a body", "blur ba, pointerup a, click html")]
    [InlineData(
        "click ba; click bb; |; click outside",
        " body",
        "blur ib, beforetoggle b open>closed, beforetoggle a open>closed, pointerup html, click html, toggle b open>closed, toggle a open>closed"
    )]
    [InlineData(
        "click ba; click bb; |; click a",
        "a body",
        "blur ib, beforetoggle b open>closed, pointerup a, click a, toggle b open>closed"
    )]
    [InlineData(
        "h.showPopover(); a.showPopover()",
        "a body",
        "beforetoggle h closed>open!, toggle h closed>open, beforetoggle a closed>open!, beforetoggle h open>closed, toggle h open>closed, toggle a closed>open"
    )]
    [InlineData(
        "a.showPopover(); h.showPopover()",
        "ah body",
        "beforetoggle a closed>open!, toggle a closed>open, beforetoggle h closed>open!, toggle h closed>open"
    )]
    [InlineData(
        "a.showPopover(); h.showPopover(); |; b.showPopover()",
        "b ib",
        "beforetoggle b closed>open!, beforetoggle h open>closed, beforetoggle a open>closed, focus ib, toggle h open>closed, toggle a open>closed, toggle b closed>open"
    )]
    [InlineData(
        "a.showPopover(); h.showPopover(); |; a.hidePopover()",
        " body",
        "beforetoggle h open>closed, beforetoggle a open>closed, toggle h open>closed, toggle a open>closed"
    )]
    [InlineData(
        "click bm; click outside; key Escape",
        "m body",
        "focus bm, pointerup bm, click bm, beforetoggle m closed>open!, toggle m closed>open, blur bm, pointerup html, click html"
    )]
    [InlineData("click bm; |; click bm", " bm", "pointerup bm, click bm, beforetoggle m open>closed, toggle m open>closed")]
    [InlineData(
        "a.showPopover(), a.hidePopover()",
        " body",
        "beforetoggle a closed>open!, beforetoggle a open>closed, toggle a closed>closed"
    )]
    [InlineData(
        "a.addEventListener(\"beforetoggle\", e => e.preventDefault()), a.showPopover()",
        " body",
        "beforetoggle a closed>open!"
    )]
    [InlineData(
        "out.focus(); |; b.showPopover()",
        "b ib",
        "beforetoggle b closed>open!, blur out, focus ib, toggle b closed>open"
    )]
    [InlineData(
        "out.focus(); b.showPopover(); |; b.hidePopover()",
        " out",
        "beforetoggle b open>closed, blur ib, focus out, toggle b open>closed"
    )]
    [InlineData("a.showPopover(); |; a.remove()", " body", "")]
    [InlineData("click ba; click bb; |; a.remove()", " body", "blur ib")]
    [InlineData(
        "click cs",
        "a cs",
        "focus cs, pointerup cs, click cs, command a show-popover cs!, beforetoggle a closed>open!, toggle a closed>open"
    )]
    [InlineData(
        "click ct",
        "a ct",
        "focus ct, pointerup ct, click ct, command a toggle-popover ct!, beforetoggle a closed>open!, toggle a closed>open"
    )]
    [InlineData(
        "click ct; |; click ct",
        " ct",
        "pointerup ct, click ct, command a toggle-popover ct!, beforetoggle a open>closed, toggle a open>closed"
    )]
    [InlineData("click cx", " cx", "focus cx, pointerup cx, click cx, command a --mine cx!")]
    [InlineData("click bad", " bad", "focus bad, pointerup bad, click bad")]
    [InlineData("click cm", " dc", "focus cm, pointerup cm, click cm, command dlg show-modal cm!, blur cm, focus dc")]
    [InlineData(
        "click cm; |; click dr",
        " cm",
        "blur dc, focus dr, pointerup dr, click dr, command dlg request-close dr!, cancel dlg, blur dr, focus cm, close dlg"
    )]
    [InlineData("click cm; |; click dc", " cm", "pointerup dc, click dc, command dlg close dc!, blur dc, focus cm, close dlg")]
    [InlineData("click fs", " fs", "focus fs, pointerup fs, click fs, submit f")]
    [InlineData("click fb", "a fb", "focus fb, pointerup fb, click fb, beforetoggle a closed>open!, toggle a closed>open")]
    [InlineData("click fc", " fc", "focus fc, pointerup fc, click fc")]
    [InlineData("a.showPopover(); |; dlg.showModal()", " dc", "beforetoggle a open>closed, focus dc, toggle a open>closed")]
    [InlineData("dlg.showModal(); a.showPopover(); |; key Escape", " dc", "beforetoggle a open>closed, toggle a open>closed")]
    [InlineData(
        "cm.focus(); dlg.showModal(); a.showPopover(); key Escape; |; key Escape",
        " cm",
        "cancel dlg, blur dc, focus cm, close dlg"
    )]
    [InlineData(
        "a.showPopover(); |; b.showPopover({source: bb})",
        "ab ib",
        "beforetoggle b closed>open!, focus ib, toggle b closed>open"
    )]
    [InlineData("n.showPopover()", "n body", "beforetoggle n closed>open!, toggle n closed>open")]
    public void Popovers_open_and_close_as_in_Chrome(string steps, string open, string events)
    {
        using Scripted.Page page = Open();
        Do(page, steps);
        Assert.Equal(open, page.Eval("open()"));
        Assert.Equal(events, page.Eval("take()"));
        Assert.Empty(page.ScriptIssues);
    }

    [Theory]
    [InlineData(
        "plain.showPopover()",
        "NotSupportedError: Failed to execute 'showPopover' on 'HTMLElement': Not supported on elements that are not popovers."
    )]
    [InlineData(
        "plain.hidePopover()",
        "NotSupportedError: Failed to execute 'hidePopover' on 'HTMLElement': Not supported on elements that are not popovers. This might have been the result of the \"beforetoggle\" event handler changing the state of this popover."
    )]
    [InlineData(
        "plain.togglePopover()",
        "NotSupportedError: Failed to execute 'togglePopover' on 'HTMLElement': Not supported on elements that are not popovers."
    )]
    [InlineData(
        "(() => { const p = document.createElement(\"p\"); p.popover = \"auto\"; p.showPopover(); })()",
        "InvalidStateError: Failed to execute 'showPopover' on 'HTMLElement': Invalid on disconnected popover elements."
    )]
    [InlineData("(() => { const p = document.createElement(\"p\"); p.popover = \"auto\"; p.hidePopover(); })()", "undefined")]
    [InlineData("a.showPopover() + a.showPopover() + a.hidePopover() + a.hidePopover()", "NaN")]
    [InlineData(
        "[a.togglePopover(), a.togglePopover(true), a.togglePopover({force: false}), a.togglePopover(false), a.togglePopover({source: ba})]",
        "true,true,false,false,true"
    )]
    [InlineData(
        "a.showPopover(5)",
        "TypeError: Failed to execute 'showPopover' on 'HTMLElement': The provided value is not of type 'ShowPopoverOptions'."
    )]
    [InlineData(
        "a.showPopover({source: 5})",
        "TypeError: Failed to execute 'showPopover' on 'HTMLElement': Failed to read the 'source' property from 'ShowPopoverOptions': Failed to convert value to 'HTMLElement'."
    )]
    [InlineData("[a.popover, b.popover, h.popover, m.popover, n.popover, plain.popover].join()", "auto,auto,hint,manual,manual,")]
    [InlineData("(plain.popover = \"HINT\", plain.getAttribute(\"popover\") + plain.popover)", "HINThint")]
    [InlineData("(plain.popover = \"zz\", plain.getAttribute(\"popover\") + plain.popover)", "zzmanual")]
    [InlineData("(plain.popover = undefined, plain.hasAttribute(\"popover\"))", "false")]
    [InlineData(
        "[ba.popoverTargetElement.id, ba.popoverTargetAction, bs.popoverTargetAction, out.popoverTargetElement, plain.popoverTargetElement, cs.commandForElement.id, cs.command, cx.command, bad.command, ba.command, ba.commandForElement]",
        "a,toggle,show,,,a,show-popover,--mine,,,"
    )]
    [InlineData("(ba.popoverTargetElement = b, ba.getAttribute(\"popovertarget\") + \"|\" + ba.popoverTargetElement.id)", "|b")]
    [InlineData("(ba.popoverTargetElement = b, ba.setAttribute(\"popovertarget\", \"a\"), ba.popoverTargetElement.id)", "a")]
    [InlineData("(ba.popoverTargetElement = b, ba.click(), open())", "b ib")]
    [InlineData("(ba.popoverTargetElement = null, ba.hasAttribute(\"popovertarget\"))", "false")]
    [InlineData(
        "ba.popoverTargetElement = 5",
        "TypeError: Failed to set the 'popoverTargetElement' property on 'HTMLButtonElement': Failed to convert value to 'Element'."
    )]
    [InlineData("ToggleEvent.name + CommandEvent.name + (\"source\" in ToggleEvent.prototype)", "ToggleEventCommandEventtrue")]
    [InlineData(
        "[getComputedStyle(plain).position, getComputedStyle(m).display, \"onbeforetoggle\" in plain, \"oncommand\" in plain, \"ontoggle\" in plain]",
        "static,none,true,true,true"
    )]
    [InlineData(
        "(dlg.showModal(), dlg.popover = \"auto\", dlg.showPopover())",
        "InvalidStateError: Failed to execute 'showPopover' on 'HTMLElement': The dialog is already open as a dialog, and therefore cannot be opened as a popover."
    )]
    [InlineData(
        "(dlg.popover = \"auto\", dlg.showPopover(), getComputedStyle(dlg).display + dlg.open + getComputedStyle(dlg, \"::backdrop\").backgroundColor)",
        "blockfalsergba(0, 0, 0, 0)"
    )]
    [InlineData(
        "(dlg.popover = \"auto\", dlg.showPopover(), dlg.showModal())",
        "InvalidStateError: Failed to execute 'showModal' on 'HTMLDialogElement': The dialog is already open as a Popover, and therefore cannot be opened as a modal dialog."
    )]
    [InlineData(
        "(m.showPopover(), getComputedStyle(m, \"::backdrop\").backgroundColor + getComputedStyle(m, \"::backdrop\").pointerEvents)",
        "rgba(0, 0, 0, 0)none"
    )]
    [InlineData(
        "(dlg.popover = \"auto\", dlg.showPopover(), dlg.show(), dlg.matches(\":popover-open\") + \" \" + dlg.open)",
        "false true"
    )]
    [InlineData("new CommandEvent(\"command\", { command: \"x\", source: a }).source.id", "a")]
    [InlineData("CSS.supports(\"selector(:popover-open)\")", "true")]
    [InlineData("(a.popover = \"manual\", a.showPopover(), a.popover = \"auto\", open())", " body")]
    public void Members_are_those_of_Chrome(string source, string expected)
    {
        using Scripted.Page page = Open();
        Assert.Equal(expected, page.Eval($"E(() => {source})"));
    }
}
