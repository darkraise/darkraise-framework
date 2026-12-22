using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// dialog: the focus it takes and gives back, Escape, the backdrop and what it keeps out of reach, with Chrome 150's events
// (less beforetoggle and toggle, which dialogs do not fire here) and boxes.
[Trait("Category", "Webview")]
public sealed class DialogTests
{
    private const string Body = """
        <button id=op>open</button><input id=outside>
        <dialog id=dlg><p>text</p><button id=d1>one</button><input id=d2><button id=dc>close</button></dialog>
        <dialog id=plain>just text</dialog><dialog id=auto><button id=x1>x</button><input id=x2 autofocus></dialog>
        """;

    private const string Script = """
        for (const e of document.querySelectorAll('[id]')) window[e.id] = e;
        var log = [];
        'click focus blur focusin focusout keydown keyup cancel close'.split(' ')
          .forEach(t => addEventListener(t, e => log.push(e.type + ' ' + (e.target.id || e.target.localName)), true));
        function take() { var l = log.join(', '); log = []; return l; }
        const now = () => (document.activeElement.id || document.activeElement.localName) + ' ' + document.activeElement.matches(':focus-visible');
        op.onclick = () => { dlg.showModal(); log.push('shown ' + now()); };
        dc.onclick = () => { dlg.close('bye'); log.push('closed ' + now()); };
        """;

    private static string Take(Scripted.Page page)
    {
        page.View.Update();
        page.View.Update();
        return page.Eval("take()");
    }

    private static void Press(Scripted.Page page, string key)
    {
        page.View.DispatchKey(new WebKeyEvent(key));
        page.View.DispatchKeyUp(new WebKeyEvent(key));
    }

    [Fact]
    public void A_modal_dialog_takes_the_focus_and_gives_it_back()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        WebInteraction.Click(page.View, "#op");
        Assert.Equal("focus op, focusin op, click op, blur op, focusout op, focus d1, focusin d1, shown d1 false", Take(page));
        Press(page, "Tab");
        Press(page, "Tab");
        Assert.Equal("dc true", page.Eval("now()"));
        // The rest of the page is out of reach: past the last stop the focus leaves the page, and a script cannot put it there.
        Assert.False(page.View.DispatchKey(new WebKeyEvent("Tab")));
        page.Eval("outside.focus()");
        Assert.Equal("body false", page.Eval("now()"));
        page.Eval("take()");
        WebInteraction.Click(page.View, (780, 580));
        Assert.Equal("focus dlg, focusin dlg, click dlg", Take(page));
        WebInteraction.Click(page.View, "#dc");
        Assert.Equal(
            "blur dlg, focusout dlg, focus dc, focusin dc, click dc, blur dc, focusout dc, focus op, focusin op, closed op false, close dlg",
            Take(page)
        );
        Assert.Equal("false bye", page.Eval("dlg.open + ' ' + dlg.returnValue"));
        Press(page, "Enter");
        Assert.Equal("keydown op, click op, blur op, focusout op, focus d1, focusin d1, shown d1 true, keyup d1", Take(page));
        Press(page, "Escape");
        Assert.Equal("keydown d1, cancel dlg, blur d1, focusout d1, focus op, focusin op, keyup op, close dlg", Take(page));
        Assert.Equal("false op true", page.Eval("dlg.open + ' ' + now()"));
    }

    [Fact]
    public void The_focus_goes_to_autofocus_or_to_the_dialog_itself()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal("x2", page.Eval("(auto.showModal(), document.activeElement.id)"));
        Assert.Equal("plain", page.Eval("(plain.showModal(), document.activeElement.id)"));
        // The dialog on top closes first.
        Press(page, "Escape");
        Assert.Equal("true false x2", page.Eval("[auto.open, plain.open, document.activeElement.id].join(' ')"));
        Press(page, "Escape");
        Assert.Equal("false body", page.Eval("[auto.open, document.activeElement.localName].join(' ')"));
        // show() leaves the page in reach and Escape does not close it.
        Assert.Equal("d1", page.Eval("(op.focus(), dlg.show(), document.activeElement.id)"));
        Press(page, "Escape");
        Assert.Equal("true outside", page.Eval("(outside.focus(), dlg.open + ' ' + document.activeElement.id)"));
        // The focus is elsewhere by now, so closing does not move it.
        Assert.Equal("outside", page.Eval("(dlg.close(), document.activeElement.id)"));
    }

    [Fact]
    public void Escape_can_be_refused_once_until_the_user_acts_again()
    {
        using Scripted.Page page = Scripted.Open(Body, Script + "dlg.addEventListener('cancel', e => e.preventDefault());");
        page.Eval("dlg.showModal()");
        Press(page, "Escape");
        Assert.Equal("true", page.Eval("dlg.open"));
        WebInteraction.Click(page.View, "#d1");
        Press(page, "Escape");
        Assert.Equal("true", page.Eval("dlg.open"));
        Press(page, "Escape");
        Assert.Equal("false", page.Eval("dlg.open"));
        page.Eval("[addEventListener('keydown', e => e.preventDefault()), dlg.showModal()]");
        Press(page, "Escape");
        Assert.Equal("true", page.Eval("dlg.open"));
    }

    [Fact]
    public void A_dialog_taken_out_of_the_page_lets_it_go()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Eval("[dlg.showModal(), dlg.remove(), outside.focus()]");
        Assert.Equal("outside", page.Eval("document.activeElement.id"));
        page.Eval("[document.body.append(dlg), dlg.close(), dlg.showModal(), dlg.removeAttribute('open'), outside.focus()]");
        Assert.Equal("outside", page.Eval("document.activeElement.id"));
    }

    // Chrome's boxes at 800x600, with its 38 pixels of the em, the border and the padding: centred, held inside the viewport
    // when too large, and free of the clip, the transform and the opacity of what holds the dialog.
    [Theory]
    [InlineData("d", 331, 247, 138, 106)]
    [InlineData("big", 0, 0, 800, 600)]
    [InlineData("inside", 331, 247, 138, 106)]
    public void A_modal_dialog_stands_in_the_middle_of_the_viewport(string id, float x, float y, float width, float height)
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><style>body { margin: 0; height: 2000px }</style><script></script>
            <dialog id=d><div style="width:100px;height:68px"></div></dialog>
            <dialog id=big><div style="width:2000px;height:1500px"></div></dialog>
            <div style="transform:translate(50px,50px);overflow:hidden;width:10px;height:10px;opacity:.5"><dialog id=inside><div style="width:100px;height:68px"></div></dialog></div>
            """
        );
        page.Eval($"[scrollTo(0, 500), document.getElementById('{id}').showModal()]");
        DisplayList frame = page.View.Update()!;
        LayoutRect box = page.View.Layout!.BorderBox(page.View.Document!.GetElementById(id)!)!.Value;
        Assert.Equal(new LayoutRect(x, y, width, height), box);
        // The backdrop covers the page beneath the dialog, whose colour is the first after it, outside every group.
        FillItem[] fills = [.. frame.Items.OfType<FillItem>()];
        int backdrop = Array.FindIndex(
            fills,
            fill => fill.Bounds == new DisplayRect(0, 0, 800, 600) && fill.Color.A is > 0.09f and < 0.11f
        );
        Assert.True(backdrop >= 0);
        Assert.Equal(new DisplayRect(x, y, width, height), fills[backdrop + 1].Bounds);
        Assert.Equal(id, frame.HitTest(400, 300)!.Closest("dialog")!.Id);
        Assert.Equal(id, frame.HitTest(2, 598)!.Closest("dialog")!.Id);
    }

    // The page may give a modal dialog a display and a position that make no box of their own: it is a block all the same.
    [Theory]
    [InlineData("table-column")]
    [InlineData("table-column-group")]
    [InlineData("table-row")]
    [InlineData("table-cell")]
    [InlineData("table-caption")]
    [InlineData("contents")]
    [InlineData("inline")]
    [InlineData("inline-flex")]
    [InlineData("inline-table")]
    public void A_modal_dialog_of_any_display_is_drawn(string display)
    {
        using Scripted.Page page = Scripted.Open(
            $"<style>#d {{ position: static; display: {display} }} #d::backdrop {{ display: {display} }}</style><dialog id=d>text</dialog>"
        );
        page.Eval("document.getElementById('d').showModal()");
        Assert.NotNull(page.View.Update());
        Assert.True(page.View.Layout!.BorderBox(WebInteraction.Element(page.View, "#d"))!.Value.Width > 0);
    }

    [Fact]
    public void Only_a_modal_dialog_matches_modal()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal("false", page.Eval("(dlg.show(), dlg.matches(':modal'))"));
        Assert.Equal(
            "true fixed",
            page.Eval("(dlg.close(), dlg.showModal(), dlg.matches(':modal') + ' ' + getComputedStyle(dlg).position)")
        );
        Assert.Equal(
            "InvalidStateError: Failed to execute 'show' on 'HTMLDialogElement': The dialog is already open as a modal dialog, and therefore cannot be opened as a non-modal dialog.",
            page.Throws("dlg.show()")
        );
        Assert.Equal(
            "false absolute",
            page.Eval("(dlg.close(), dlg.show(), dlg.matches(':modal') + ' ' + getComputedStyle(dlg).position)")
        );
    }

    [Fact]
    public void Escape_leaves_no_return_value_of_an_earlier_close()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Eval("[dlg.showModal(), dlg.close('first'), dlg.showModal()]");
        Press(page, "Escape");
        Assert.Equal("false|", page.Eval("dlg.open + '|' + dlg.returnValue"));
    }

    // An inert part of the page is passed through by the pointer and over by the focus; a modal dialog in it is not part of it.
    [Fact]
    public void An_inert_part_is_out_of_reach()
    {
        using Scripted.Page page = Scripted.Open(
            """
            <style>body { margin: 0 } #under, #over { position: absolute; left: 0; top: 0; width: 100px; height: 40px }</style>
            <button id=under>under</button><div id=over inert>over</div>
            <div id=part style="margin-top: 80px"><button id=in>in</button><dialog id=dlg><button id=ok>ok</button></dialog></div>
            """,
            """
            for (const e of document.querySelectorAll('[id]')) window[e.id] = e;
            const said = []; onclick = e => said.push(e.target.id || e.target.localName);
            part.inert = true;
            """
        );
        page.View.Update();
        Assert.Equal("true true", page.Eval("[part.inert, part.hasAttribute('inert')].join(' ')"));
        WebInteraction.Click(page.View, (20, 20));
        WebInteraction.Click(page.View, "#in");
        Assert.Equal("under body", page.Eval("said.join(' ')"));
        Assert.Equal(
            "body",
            page.Eval("(document.activeElement.blur(), document.getElementById('in').focus(), document.activeElement.localName)")
        );
        Press(page, "Tab");
        Assert.Equal("under", page.Eval("document.activeElement.id"));
        Assert.False(page.View.DispatchKey(new WebKeyEvent("Tab")));

        page.Eval("dlg.showModal()");
        Assert.Equal("ok", page.Eval("document.activeElement.id"));
        page.View.Update();
        WebInteraction.Click(page.View, "#ok");
        Assert.Equal("under body ok", page.Eval("said.join(' ')"));
        page.Eval("(dlg.close(), part.inert = false, document.getElementById('in').focus())");
        Assert.Equal("in", page.Eval("document.activeElement.id"));
    }
}
