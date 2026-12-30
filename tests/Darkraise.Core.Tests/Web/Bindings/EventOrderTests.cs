using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// The events input fires, in the order Chrome 150 fires them for the same input (its log of the same page, less the events
// outside the DOM surface). Two differ on purpose: contextmenu follows the button's release, as on Windows, and Space clicks
// when it goes down.
[Trait("Category", "Webview")]
public sealed class EventOrderTests
{
    private const string Body = """
        <style>body { margin: 0; height: 2000px } .p { position: absolute } button, input, textarea { margin: 0 }</style>
        <div id=outer class=p style="left:0;top:0;width:200px;height:100px">
         <div id=a class=p style="left:10px;top:10px;width:50px;height:50px"><div id=a1 class=p style="left:10px;top:10px;width:20px;height:20px"></div></div>
         <div id=b class=p style="left:100px;top:10px;width:50px;height:50px"></div></div>
        <button id=btn class=p style="left:10px;top:120px;width:100px;height:20px"><span id=lbl>button</span></button>
        <input id=check type=checkbox class=p style="left:10px;top:150px;width:20px;height:20px">
        <label id=lab for=check class=p style="left:40px;top:150px;width:60px;height:20px">label</label>
        <label id=lab2 class=p style="left:110px;top:150px;width:100px;height:20px"><input id=inner type=checkbox><span id=lt>text</span></label>
        <input id=text class=p style="left:10px;top:180px;width:100px;height:20px">
        <textarea id=area class=p style="left:120px;top:180px;width:100px;height:40px"></textarea>
        <input id=range type=range class=p style="left:10px;top:230px;width:100px;height:20px" value=50>
        <details id=det class=p style="left:10px;top:290px;width:100px"><summary id=sum>S</summary><p>content</p></details>
        <button id=dis disabled class=p style="left:120px;top:120px;width:100px;height:20px">x</button>
        <label id=lab3 for=text class=p style="left:240px;top:150px;width:60px;height:20px">tl</label>
        """;

    // The elements under their ids, as a browser's window has them.
    private const string Ids = "for (const e of document.querySelectorAll('[id]')) window[e.id] = e; var log = [];\n";

    private const string Logger =
        Ids
        + """
            ('click dblclick contextmenu mousedown mouseup mousemove mouseover mouseout pointerdown pointermove pointerup pointerover '
                + 'pointerout keydown keyup input change focus blur focusin focusout toggle submit reset cancel close').split(' ')
              .forEach(t => addEventListener(t, e => log.push(e.type + ' ' + (e.target.id || e.target.localName)), true));
            function take() { var l = log.join(', '); log = []; return l; }
            """;

    private static readonly WebPointerButton Right = WebPointerButton.Secondary;

    private static void Settle(Scripted.Page page)
    {
        page.View.Update();
        page.View.Update();
    }

    private static void Press(Scripted.Page page, string key)
    {
        page.View.DispatchKey(new WebKeyEvent(key));
        if (key.Length == 1)
            page.View.DispatchTextInput(key);
        page.View.DispatchKeyUp(new WebKeyEvent(key));
    }

    private static void Expect(Scripted.Page page, string what, string expected)
    {
        Settle(page);
        Assert.Equal($"{what}: {expected}", $"{what}: {page.Eval("take()")}");
    }

    private static void Over(Scripted.Page page, string selector)
    {
        WebInteraction.Move(page.View, WebInteraction.Centre(page.View, selector));
        Settle(page);
        page.Eval("take()");
    }

    [Fact]
    public void Pointer_and_key_events_come_in_Chromes_order()
    {
        using Scripted.Page page = Scripted.Open(Body, Logger);
        WebPage view = page.View;
        (float, float) At(string selector) => WebInteraction.Centre(view, selector);

        WebInteraction.Move(view, At("#a1"));
        Expect(page, "in", "pointerover a1, mouseover a1, pointermove a1, mousemove a1");
        WebInteraction.Move(view, (22, 24));
        Expect(page, "within", "pointermove a1, mousemove a1");
        WebInteraction.Move(view, At("#b"));
        Expect(page, "across", "pointerout a1, pointerover b, mouseout a1, mouseover b, pointermove b, mousemove b");
        WebInteraction.Click(view, "#b");
        Expect(page, "click", "pointerdown b, mousedown b, pointerup b, mouseup b, click b");
        WebInteraction.Click(view, At("#b"));
        WebInteraction.Click(view, At("#b"), clicks: 2);
        Expect(
            page,
            "double click",
            "pointerdown b, mousedown b, pointerup b, mouseup b, click b, pointerdown b, mousedown b, pointerup b, mouseup b, click b, dblclick b"
        );
        WebInteraction.Click(view, At("#b"), button: Right);
        Expect(page, "right click", "pointerdown b, mousedown b, pointerup b, mouseup b, contextmenu b");
        Over(page, "#lbl");
        WebInteraction.Click(view, "#lbl");
        Expect(page, "button", "pointerdown lbl, mousedown lbl, focus btn, focusin btn, pointerup lbl, mouseup lbl, click lbl");
        Over(page, "#check");
        WebInteraction.Click(view, "#check");
        Expect(
            page,
            "checkbox",
            "pointerdown check, mousedown check, blur btn, focusout btn, focus check, focusin check, pointerup check, mouseup check, click check, input check, change check"
        );
        Over(page, "#lab");
        WebInteraction.Click(view, "#lab");
        Expect(
            page,
            "label",
            "pointerdown lab, mousedown lab, blur check, focusout check, pointerup lab, mouseup lab, click lab, focus check, focusin check, click check, input check, change check"
        );
        Over(page, "#lt");
        WebInteraction.Click(view, "#lt");
        Expect(
            page,
            "label around its control",
            "pointerdown lt, mousedown lt, blur check, focusout check, pointerup lt, mouseup lt, click lt, focus inner, focusin inner, click inner, input inner, change inner"
        );
        Over(page, "#lab3");
        WebInteraction.Click(view, "#lab3");
        Expect(
            page,
            "label of a text field",
            "pointerdown lab3, mousedown lab3, blur inner, focusout inner, pointerup lab3, mouseup lab3, click lab3, focus text, focusin text, click text"
        );
        Press(page, "x");
        Expect(page, "type", "keydown text, input text, keyup text");
        Over(page, "#area");
        WebInteraction.Click(view, "#area");
        Expect(
            page,
            "leave a changed field",
            "pointerdown area, mousedown area, change text, blur text, focusout text, focus area, focusin area, pointerup area, mouseup area, click area"
        );
        Press(page, "Enter");
        Expect(page, "enter in a text area", "keydown area, input area, keyup area");
        Over(page, "#range");
        WebInteraction.Down(view, (30, 240));
        Expect(
            page,
            "press a slider",
            "pointerdown range, mousedown range, input range, change area, blur area, focusout area, focus range, focusin range"
        );
        WebInteraction.Move(view, (80, 240), WebPointerButton.Primary);
        Expect(page, "drag", "pointermove range, mousemove range, input range");
        WebInteraction.Up(view, (80, 240));
        Expect(page, "let go", "pointerup range, mouseup range, change range, click range");
        Press(page, "ArrowRight");
        Expect(page, "slider key", "keydown range, input range, change range, keyup range");
        Over(page, "#sum");
        WebInteraction.Click(view, "#sum");
        Expect(
            page,
            "summary",
            "pointerdown sum, mousedown sum, blur range, focusout range, focus sum, focusin sum, pointerup sum, mouseup sum, click sum, toggle det"
        );
        Press(page, "Enter");
        Expect(page, "enter on a summary", "keydown sum, click sum, keyup sum, toggle det");
    }

    [Fact]
    public void Enter_and_leave_go_through_the_tree()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Ids
                + """
                for (const id of ['outer', 'a', 'a1', 'b'])
                  for (const t of ['pointerenter', 'pointerleave', 'mouseenter', 'mouseleave'])
                    document.getElementById(id).addEventListener(t, e => log.push([e.type, id, e.target.id, e.relatedTarget && (e.relatedTarget.id || e.relatedTarget.localName), e.bubbles, e.cancelable].join(' ')));
                function take() { var l = log.join(', '); log = []; return l; }
                """
        );
        WebInteraction.Move(page.View, (500, 500));
        page.Eval("take()");
        WebInteraction.Move(page.View, (30, 30));
        string Each(params string[] lines) =>
            string.Join(", ", new[] { "pointer", "mouse" }.SelectMany(d => lines.Select(l => d + l + " false false")));
        Assert.Equal(Each("enter outer outer body", "enter a a body", "enter a1 a1 body"), page.Eval("take()"));
        WebInteraction.Move(page.View, (120, 30));
        Assert.Equal(Each("leave a1 a1 b", "leave a a b", "enter b b a1"), page.Eval("take()"));
    }

    [Fact]
    public void Focus_events_name_the_element_at_the_other_end()
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=a><input id=b>",
            """
            const [a, b] = document.querySelectorAll('input'); const log = [];
            for (const t of ['blur', 'focusout', 'focus', 'focusin'])
              addEventListener(t, e => log.push([t, e.target.id, e.relatedTarget && e.relatedTarget.id].join(' ')), true);
            a.focus(); b.focus();
            """
        );
        Assert.Equal("focus a , focusin a , blur a b, focusout a b, focus b a, focusin b a", page.Eval("log.join(', ')"));
    }

    // Each pair is a field and what Enter in it does in Chrome 150.
    [Fact]
    public void Enter_submits_from_the_fields_that_do()
    {
        using Scripted.Page page = Scripted.Open(
            """
            <form><input type=checkbox id=c><input type=radio id=r><input type=range id=g><input type=date id=d>
            <select id=l size=3><option>1</select><select id=o><option>1</select><input type=color id=co><input type=file id=fi>
            <button id=s>go</button></form><form><input type=checkbox id=c2><input id=x></form>
            """,
            Logger + "addEventListener('submit', e => e.preventDefault());"
        );
        foreach (string field in new[] { "c", "r", "g", "d", "l", "o", "co", "fi", "c2" })
        {
            page.View.FocusElement("#" + field);
            page.Eval("take()");
            page.View.DispatchKey(new WebKeyEvent("Enter"));
            string then = field switch
            {
                "o" or "c2" => "",
                "co" or "fi" => $", click {field}",
                _ => ", click s, submit ",
            };
            Settle(page);
            Assert.StartsWith($"keydown {field}{then}", page.Eval("log.join(', ')"));
            Assert.Equal(
                then.Contains("submit", StringComparison.Ordinal) ? "true" : "false",
                page.Eval("log.some(l => l.startsWith('submit'))")
            );
        }
    }

    [Fact]
    public void Forms_submit_and_reset_as_their_controls_ask()
    {
        using Scripted.Page page = Scripted.Open(
            """
            <form id=f><input id=t value=a><input id=u><button id=s>go</button><button id=rs type=reset>reset</button></form>
            <form id=g><input id=only></form><form id=h><input id=h1><input id=h2></form>
            <dialog id=d><form method=dialog><button id=ok value=yes>OK</button></form></dialog>
            """,
            Logger
                + "addEventListener('submit', e => { log.push('by ' + (e.submitter && e.submitter.id)); if (!window.goes) e.preventDefault(); });"
        );
        WebPage view = page.View;
        WebInteraction.Click(view, "#t");
        Press(page, "x");
        page.Eval("take()");
        Press(page, "Enter");
        Expect(page, "enter clicks the button", "keydown t, change t, click s, submit f, by s, keyup t");
        view.FocusElement("#rs");
        page.Eval("take()");
        Press(page, "Enter");
        Expect(page, "reset", "keydown rs, click rs, reset f, keyup rs");
        Assert.Equal("a", page.Eval("t.value"));
        view.FocusElement("#only");
        page.Eval("take()");
        Press(page, "Enter");
        Expect(page, "a single field", "keydown only, submit g, by null, keyup only");
        view.FocusElement("#h1");
        page.Eval("take()");
        Press(page, "Enter");
        Expect(page, "two fields and no button", "keydown h1, keyup h1");
        page.Eval("[f.requestSubmit(), s.click(), f.reset()]");
        Expect(page, "by script", "submit f, by null, click s, submit f, by s, reset f");
        Assert.Empty(view.Report.Items);

        page.Eval("[goes = true, d.showModal(), take()]");
        view.Update();
        WebInteraction.Click(view, "#ok");
        Settle(page);
        Assert.Equal("false yes", page.Eval("d.open + ' ' + d.returnValue"));
        page.Eval("s.click()");
        Assert.Equal("Html", Assert.Single(view.Report.Items).Kind.ToString());
    }

    [Theory]
    // A cancelled pointerdown keeps the mouse's events back, the focus and the slider where they are; the click still comes.
    [InlineData("pointerdown", "#btn", "pointerdown lbl, pointerup lbl, click lbl", "body")]
    [InlineData("mousedown", "#btn", "pointerdown lbl, mousedown lbl, pointerup lbl, mouseup lbl, click lbl", "body")]
    [InlineData("mousedown", "#range", "pointerdown range, mousedown range, pointerup range, mouseup range, click range", "body")]
    [InlineData(
        "mousedown",
        "#check",
        "pointerdown check, mousedown check, pointerup check, mouseup check, click check, input check, change check",
        "body"
    )]
    [InlineData(
        "click",
        "#check",
        "pointerdown check, mousedown check, focus check, focusin check, pointerup check, mouseup check, click check",
        "check"
    )]
    public void A_cancelled_event_keeps_its_default_action_back(string type, string target, string expected, string focused)
    {
        using Scripted.Page page = Scripted.Open(Body, Logger + $"document.addEventListener('{type}', e => e.preventDefault());");
        Over(page, target);
        if (target == "#range")
            WebInteraction.Click(page.View, (30, 240));
        else
            WebInteraction.Click(page.View, target);
        Expect(page, type, expected);
        Assert.Equal(
            $"{focused} 50 {(type != "click" && target == "#check" ? "true" : "false")}",
            page.Eval("[document.activeElement.id || document.activeElement.localName, range.value, check.checked].join(' ')")
        );
    }

    [Fact]
    public void A_cancelled_key_does_nothing()
    {
        using Scripted.Page page = Scripted.Open(Body, Logger + "document.addEventListener('keydown', e => e.preventDefault());");
        page.View.FocusElement("#text");
        Settle(page);
        page.Eval("take()");
        foreach (string key in new[] { "x", "Tab", "PageDown" })
            Press(page, key);
        Expect(page, "keys", "keydown text, keyup text, keydown text, keyup text, keydown text, keyup text");
        Assert.Equal(" 0", page.Eval("text.value + ' ' + scrollY"));
        Assert.True(page.View.DispatchTextInput("pasted"));
        Assert.Equal("pasted", page.Eval("text.value"));
        page.View.FocusElement("#check");
        Press(page, " ");
        Assert.Equal("false", page.Eval("check.checked"));
    }

    [Fact]
    public void A_click_shows_the_new_state_and_cancelling_it_puts_the_old_one_back()
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=c type=checkbox><input id=r1 type=radio name=g checked><input id=r2 type=radio name=g>",
            Ids
                + """
                var stops = false;
                for (const e of [c, r1, r2]) for (const t of ['click', 'input', 'change'])
                  e.addEventListener(t, v => { log.push([t, e.id, c.checked, r1.checked, r2.checked].join(' ')); if (stops && t === 'click') v.preventDefault(); });
                function take() { var l = log.join(', '); log = []; return l; }
                """
        );
        WebInteraction.Click(page.View, "#c");
        Assert.Equal("click c true true false, input c true true false, change c true true false", page.Eval("take()"));
        page.Eval("stops = true");
        WebInteraction.Click(page.View, "#c");
        WebInteraction.Click(page.View, "#r2");
        Assert.Equal("click c false true false, click r2 true false true", page.Eval("take()"));
        Assert.Equal("true true false", page.Eval("[c.checked, r1.checked, r2.checked].join(' ')"));
        page.Eval("[stops = false, r1.focus()]");
        page.View.DispatchKey(new WebKeyEvent("ArrowRight"));
        page.View.DispatchKey(new WebKeyEvent(" "));
        Assert.Equal("click r2 true false true, input r2 true false true, change r2 true false true", page.Eval("take()"));
        WebInteraction.Click(page.View, "#r2");
        Assert.Equal("click r2 true false true", page.Eval("take()"));
    }

    // A click that comes from a label activates its control and no further label, so a chain of them, of any length, ends
    // there.
    [Fact]
    public void A_label_clicks_its_control_and_no_further_label()
    {
        const int Length = 20_000;
        string chain = string.Concat(
            Enumerable.Range(1, Length).Select(i => $"<label for=o{i + 1}><output id=o{i}></output></label>")
        );
        using Scripted.Page page = Scripted.Open(
            $"<label id=first for=o1>first</label><div hidden>{chain}<input type=checkbox id=o{Length + 1}></div>"
                + "<label id=near for=o>near</label><label for=c><output id=o>o</output></label><input type=checkbox id=c>"
        );
        WebInteraction.Click(page.View, "#first");
        WebInteraction.Click(page.View, "#near");
        Assert.False(page.View.FieldOf(WebInteraction.Element(page.View, "#c"))!.IsChecked);
    }

    // A message box a script opens while a button is down takes the pointer: its release never comes.
    [Fact]
    public void A_press_the_system_takes_away_ends_without_a_click()
    {
        using Scripted.Page page = Scripted.Open(
            Body + "<p id=para style='position: absolute; top: 400px'>Some text to select</p>",
            Logger
                + "addEventListener('pointercancel', e => log.push(`cancel ${e.target.id} ${e.buttons} ${e.cancelable}`), true);"
        );
        WebPage view = page.View;
        WebPointerEvent cancel = new(WebPointerAction.Cancel, 0, 0);
        Assert.False(view.DispatchPointer(cancel));

        Over(page, "#range");
        WebInteraction.Down(view, (30, 240));
        page.Eval("take()");
        Assert.True(view.DispatchPointer(cancel));
        WebInteraction.Move(view, (90, 240));
        Expect(page, "slider", "cancel range 0 false, change range, pointermove range, mousemove range");
        string value = page.Eval("range.value");

        (float X, float Y) text = WebInteraction.At(view, "Some text", 0);
        WebInteraction.Down(view, text);
        WebInteraction.Move(view, (text.X + 40, text.Y), WebPointerButton.Primary);
        string selected = view.SelectedText;
        Assert.NotEmpty(selected);
        view.DispatchPointer(cancel);
        WebInteraction.Move(view, (text.X + 120, text.Y));
        Assert.Equal((selected, value), (view.SelectedText, page.Eval("range.value")));

        Over(page, "#btn");
        WebInteraction.Down(view, WebInteraction.Centre(view, "#btn"));
        view.DispatchPointer(cancel);
        page.Eval("take()");
        WebInteraction.Up(view, WebInteraction.Centre(view, "#btn"));
        Expect(page, "a late release", "pointerup lbl, mouseup lbl");
    }

    // sprite-compare's drag: the element that captured the pointer hears it wherever it goes, until the button is up.
    [Fact]
    public void A_captured_pointer_stays_with_its_element()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Ids
                + """
                b.addEventListener('pointerdown', e => { b.setPointerCapture(e.pointerId); log.push(b.hasPointerCapture(1)); });
                for (const t of ['pointermove', 'pointerup', 'click']) addEventListener(t, e => log.push([t, e.target.id, e.clientX, e.buttons, e.movementX].join(' ')));
                """
        );
        WebInteraction.Drag(page.View, (120, 30), (500, 400));
        WebInteraction.Move(page.View, (30, 30));
        Assert.Equal(
            "true,pointermove b 500 1 380,pointerup b 500 0 0,click b 500 0 0,pointermove a1 30 0 -470",
            page.Eval("log")
        );
        Assert.Equal(
            "NotFoundError: Failed to execute 'setPointerCapture' on 'Element': No active pointer with the given id is found.",
            page.Throws("b.setPointerCapture(7)")
        );
    }

    [Fact]
    public void The_wheel_scrolls_unless_a_listener_that_may_cancels_it()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Ids
                + "b.addEventListener('wheel', e => { log.push(e.deltaY + ' ' + e.cancelable); e.preventDefault(); }); addEventListener('wheel', e => e.preventDefault());"
        );
        Assert.True(WebInteraction.Wheel(page.View, (120, 30), 48));
        Assert.Equal("48 true 0", page.Eval("log + ' ' + scrollY"));
        Assert.True(WebInteraction.Wheel(page.View, (400, 400), 48));
        Assert.Equal("48", page.Eval("scrollY"));
    }

    // A host that knows the key tells its place, its number and its repeats; a US keyboard's stand in for the first two.
    [Fact]
    public void A_key_event_tells_what_the_host_knows_of_the_key()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "var log = []; for (const t of ['keydown', 'keyup']) addEventListener(t, e => log.push([e.type, e.key, e.code, e.keyCode, e.which, e.repeat].join(' ')));"
        );
        var slash = new WebKeyEvent("/", WebModifiers.Shift) { Code = "Digit7", KeyCode = 55 };
        page.View.DispatchKey(slash with { IsRepeat = true });
        page.View.DispatchKeyUp(slash);
        page.View.DispatchKey(new WebKeyEvent("a"));
        Assert.Equal(
            "keydown / Digit7 55 55 true, keyup / Digit7 55 55 false, keydown a KeyA 65 65 false",
            page.Eval("log.join(', ')")
        );
    }

    // Chrome follows a layout or a scroll with a move of its own.
    [Fact]
    public void What_comes_under_a_still_pointer_is_hovered()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0;height:3000px} #x{position:absolute;top:100px;width:100px;height:50px} #x:hover{width:200px}</style><div id=x></div>",
            Ids
                + "x.addEventListener('mouseenter', () => log.push('in')); x.addEventListener('mouseleave', () => log.push('out'));"
        );
        WebInteraction.Move(page.View, (50, 50));
        page.View.Update();
        page.Eval("x.style.top = '30px'");
        page.View.Update();
        Assert.Equal("in 200", page.Eval("log + ' ' + x.offsetWidth"));
        page.View.ScrollBy(0, 500);
        page.View.Update();
        Assert.Equal("in,out 100", page.Eval("log + ' ' + x.offsetWidth"));
    }

    // Chrome's order: told of its capture before the next event, and of the loss before the click.
    [Fact]
    public void The_element_that_captures_the_pointer_is_told_when_it_gets_and_loses_it()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Ids
                + """
                b.addEventListener('pointerdown', () => b.setPointerCapture(1));
                b.addEventListener('dblclick', () => 0);
                for (const t of ['gotpointercapture', 'lostpointercapture', 'pointermove', 'mouseup', 'click'])
                  addEventListener(t, e => log.push([t, e.target.id ?? '#document', e.button, b.hasPointerCapture(1)].join(' ')));
                """
        );
        WebInteraction.Down(page.View, (120, 30));
        Assert.Equal("", page.Eval("log.splice(0)"));
        WebInteraction.Move(page.View, (500, 400));
        Assert.Equal("gotpointercapture b -1 true,pointermove b -1 true", page.Eval("log.splice(0)"));
        WebInteraction.Up(page.View, (500, 400));
        Assert.Equal("mouseup b 0 true,lostpointercapture b 0 false,click b 0 false", page.Eval("log.splice(0)"));

        WebInteraction.Drag(page.View, (120, 30), (125, 30));
        page.Eval("log.splice(0)");
        WebInteraction.Down(page.View, (120, 30));
        WebInteraction.Move(page.View, (125, 30));
        page.Eval("b.releasePointerCapture(1)");
        WebInteraction.Move(page.View, (126, 30));
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Cancel, 0, 0));
        Assert.Equal(
            "gotpointercapture b -1 true,pointermove b -1 true,lostpointercapture b -1 false,pointermove b -1 false",
            page.Eval("log.splice(0)")
        );

        WebInteraction.Down(page.View, (120, 30));
        WebInteraction.Move(page.View, (125, 30));
        page.Eval("(b.remove(), log.splice(0))");
        page.View.DispatchPointer(new WebPointerEvent(WebPointerAction.Cancel, 0, 0));
        Assert.Equal("lostpointercapture #document 0 false", page.Eval("log.splice(0)"));
    }

    // What holds replaced content stays hovered, and the new content is once it is laid out, with a button down too.
    [Theory]
    [InlineData("onclick")]
    [InlineData("onmousedown")]
    public void Content_replaced_under_the_pointer_leaves_its_holders_hovered(string handler)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>#card { width: 200px; height: 60px } #act { display: none; width: 100px; height: 40px } #card:hover #act { display: block } #act span { display: block; height: 30px }</style>"
                + "<div id=card><div id=act><span id=old>copy</span></div></div>",
            "const hovered = () => [...document.querySelectorAll(':hover')].map(e => e.id).filter(id => id).join(' ');"
                + $"var seen; act.{handler} = () => {{ act.innerHTML = '<span id=new>done</span>'; seen = hovered(); }};"
        );
        (float X, float Y) at = WebInteraction.Centre(page.View, "#card");
        at = (at.X - 60, at.Y - 15);
        WebInteraction.Move(page.View, at);
        page.View.Update();
        Assert.Equal("card act old", page.Eval("hovered()"));
        WebInteraction.Down(page.View, at);
        page.View.Update();
        if (handler == "onclick")
            WebInteraction.Up(page.View, at);
        page.View.Update();
        Assert.Equal("card act|card act new", page.Eval("seen + '|' + hovered()"));
    }

    // Of a press on a disabled control or anything in one only the pointer's own events come, and the focus goes where a press
    // beside the control sends it.
    [Theory]
    [InlineData("#span", "blur text, focusout text, focus holder, focusin holder")]
    [InlineData("#plain", "blur text, focusout text, focus holder, focusin holder")]
    [InlineData("#inner", "blur text, focusout text")]
    [InlineData("#field", "blur text, focusout text")]
    public void A_press_in_a_disabled_control_clicks_nothing(string pressed, string focus)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>span { display: block; width: 40px; height: 10px }</style><input id=text>"
                + "<div id=holder tabindex=0><button id=one disabled onclick=\"log.push('handler')\"><span id=span></span></button>"
                + "<button id=plain disabled>x</button></div><fieldset disabled><button><span id=inner></span></button></fieldset>"
                + "<input id=field disabled><p id=other>other</p>",
            Logger
        );
        WebInteraction.Click(page.View, "#text");
        Over(page, pressed);
        WebInteraction.Click(page.View, pressed);
        string id = pressed[1..];
        Expect(page, pressed, $"pointerdown {id}, {focus}, pointerup {id}");

        (float, float) at = WebInteraction.Centre(page.View, pressed);
        Over(page, "#other");
        WebInteraction.Down(page.View, WebInteraction.Centre(page.View, "#other"));
        page.Eval("take()");
        WebInteraction.Up(page.View, at);
        Expect(page, "a release there", $"pointerup {id}, click body");
    }

    // The mouse event goes to what held the target of the pointer event before it, which stays active, and nothing replaced is
    // clicked.
    [Theory]
    [InlineData("pointerdown", "pointerdown old, mousedown box, focus box, focusin box, pointerup new, mouseup new", "box ")]
    [InlineData("mousedown", "pointerdown old, mousedown old, focus box, focusin box, pointerup new, mouseup new", "box ")]
    [InlineData(
        "pointerup",
        "pointerdown old, mousedown old, focus box, focusin box, pointerup old, mouseup box",
        "box deep old "
    )]
    public void A_target_replaced_by_a_listener_leaves_its_events_to_its_holder(string type, string expected, string active)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>span { display: block; height: 30px }</style><div id=box tabindex=0><p id=deep><span id=old>old</span></p></div>",
            Logger + $"box.addEventListener('{type}', () => box.innerHTML = '<p><span id=new>new</span></p>');"
        );
        Over(page, "#old");
        (float, float) at = WebInteraction.Centre(page.View, "#old");
        WebInteraction.Down(page.View, at);
        Assert.Equal(active, page.Eval("[...document.querySelectorAll('[id]:active')].map(e => e.id + ' ').join('')"));
        page.View.Update();
        // Nothing hears that the pointer left what was replaced.
        Assert.Equal(
            type == "pointerup" ? "" : "pointerover new, mouseover new",
            page.Eval("log.filter(e => /over|out/.test(e)).join(', ')")
        );
        WebInteraction.Up(page.View, at);
        Assert.Equal(expected, page.Eval("log.filter(e => !/over|out/.test(e)).join(', ')"));
    }

    // A drag that a page ends on mouseup: the board is rendered anew as the card is dropped.
    [Fact]
    public void A_captured_target_removed_as_the_button_comes_up_leaves_mouseup_to_its_holder()
    {
        using Scripted.Page page = Scripted.Open(
            Body,
            Logger
                + """
                a1.addEventListener('pointerdown', () => a1.setPointerCapture(1));
                a1.addEventListener('pointerup', () => { outer.innerHTML = ''; });
                document.addEventListener('lostpointercapture', e => log.push('lost ' + e.target.nodeName));
                """
        );
        Over(page, "#a1");
        WebInteraction.Down(page.View, WebInteraction.Centre(page.View, "#a1"));
        WebInteraction.Move(page.View, WebInteraction.Centre(page.View, "#b"));
        page.Eval("take()");
        WebInteraction.Up(page.View, WebInteraction.Centre(page.View, "#b"));
        Assert.Equal("pointerup a1, mouseup outer, lost #document", page.Eval("take()"));
    }

    // As in Chrome: the selection decides, whoever made the click and whether the press was refused; a script's click has no
    // place on the page and goes through.
    [Fact]
    public void A_label_beside_a_selection_is_clicked_by_a_script_and_not_by_a_refused_press()
    {
        using Scripted.Page page = Scripted.Open(
            "<p>alpha beta</p><label id=l for=c>Check this box</label><input type=checkbox id=c>",
            Ids + "l.onmousedown = e => e.preventDefault();"
        );
        WebInteraction.Clicks(page.View, WebInteraction.At(page.View, "alpha beta", 7), 2);
        WebInteraction.Click(page.View, WebInteraction.At(page.View, "Check", 1));
        Assert.Equal("beta false false", State());
        page.Eval("l.click()");
        Assert.Equal("beta true true", State());

        string State() => page.View.SelectedText + " " + page.Eval("c.checked + ' ' + (document.activeElement == c)");
    }

    // As in Chrome: so does text selected in the field that has the focus.
    [Theory]
    [InlineData(0, 9, "false f")]
    [InlineData(2, 2, "true c")]
    public void A_refused_press_on_a_label_clicks_its_control_unless_a_fields_text_is_selected(int start, int end, string state)
    {
        using Scripted.Page page = Scripted.Open(
            "<input id=f value='some text'><label id=l for=c>Check this box</label><input type=checkbox id=c>",
            Ids + $"l.onmousedown = e => e.preventDefault(); f.focus(); f.setSelectionRange({start}, {end});"
        );
        WebInteraction.Click(page.View, WebInteraction.At(page.View, "Check", 1));
        Assert.Equal(state, page.Eval("c.checked + ' ' + document.activeElement.id"));
    }

    [Fact]
    public void Every_quick_click_tells_which_it_is_and_the_third_and_later_take_the_paragraph()
    {
        using Scripted.Page page = Scripted.Open(
            "<p id=text>alpha beta</p>",
            Ids + "for (const t of ['mousedown', 'click', 'dblclick']) addEventListener(t, e => log.push(t + e.detail));"
        );
        WebInteraction.Clicks(page.View, WebInteraction.At(page.View, "beta", 1), 5);
        Assert.Equal(
            "mousedown1,click1,mousedown2,click2,dblclick2,mousedown3,click3,mousedown4,click4,mousedown5,click5",
            page.Eval("log")
        );
        Assert.Equal("alpha beta", page.View.SelectedText);
    }

    // A label's control is hovered and active with it (HTML §4.16.3), but not what holds the control; and it hears which click it is.
    [Theory]
    [InlineData("#wraps", "own")]
    [InlineData("#names", "far")]
    public void A_labels_control_is_hovered_active_and_clicked_with_it(string label, string control)
    {
        using Scripted.Page page = Scripted.Open(
            "<style>input:hover + i { color: rgb(1, 2, 3) } input:active + i { color: rgb(4, 5, 6) }</style>"
                + "<label id=wraps>wraps <input type=checkbox id=own><i>x</i></label><label id=names for=far>names</label>"
                + "<div id=holder><input type=checkbox id=far><i>y</i></div><p id=other>other</p>",
            Ids
                + $$"""
                const c = {{control}}, seen = () => `${getComputedStyle(c.nextElementSibling).color} ${c.matches(':hover')} ${c.matches(':active')} ${holder.matches(':hover')}`;
                c.addEventListener('click', e => log.push(e.detail));
                """
        );
        (float X, float Y) at = WebInteraction.At(page.View, label[1..], 1);
        WebInteraction.Move(page.View, at);
        Assert.Equal("rgb(1, 2, 3) true false false", page.Eval("seen()"));
        WebInteraction.Down(page.View, at);
        Assert.Equal("rgb(4, 5, 6) true true false", page.Eval("seen()"));
        WebInteraction.Up(page.View, at);
        Assert.Equal("1", page.Eval("log"));
        WebInteraction.Move(page.View, WebInteraction.Centre(page.View, "#other"));
        Assert.Equal("rgb(0, 0, 0) false false false", page.Eval("seen()"));
    }
}
