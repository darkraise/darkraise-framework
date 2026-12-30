namespace Darkraise.Tests.Web.Bindings;

// Form fields, options, forms, details, dialogs and images. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementFormTests
{
    [Theory]
    [InlineData(
        "[t.value, t.defaultValue, t.type, t.placeholder, t.maxLength, t.name, t.disabled, t.form.id, t.readOnly, t.required].join('|')",
        "one|one|text|ph|5||false|f|false|false"
    )]
    [InlineData(
        "(t.value = 'a\\nb', [t.value, t.getAttribute('value'), t.selectionStart, t.selectionEnd].join('|'))",
        "ab|one|2|2"
    )]
    [InlineData("(t.setAttribute('value', 'two'), t.value)", "two")]
    [InlineData("(t.value = 'x', t.setAttribute('value', 'two'), t.value)", "x")]
    [InlineData("(t.value = null, t.value + '|')", "|")]
    [InlineData("(t.select(), [t.selectionStart, t.selectionEnd].join())", "0,3")]
    [InlineData("(t.setSelectionRange(1, 2), t.selectionStart = 5, [t.selectionStart, t.selectionEnd].join())", "3,3")]
    [InlineData(
        "[n.value, n.valueAsNumber, (n.value = 'x', n.value), n.valueAsNumber, (n.valueAsNumber = 2.5, n.value)].join('|')",
        "4|4||NaN|2.5"
    )]
    [InlineData(
        "[r.value, (r.value = 3, r.value), (r.value = 99, r.value), (r.value = 'x', r.value), r.valueAsNumber, r.min, r.max, r.step].join('|')",
        "6|4|10|6|6|0|10|2"
    )]
    [InlineData("(r.value = 8, r.max = 5, r.value)", "4")]
    [InlineData(
        "t.valueAsNumber = 3",
        "!InvalidStateError: Failed to set the 'valueAsNumber' property on 'HTMLInputElement': This input element does not support Number values."
    )]
    [InlineData(
        "[c.checked, c.value, (c.checked = false, c.checked), c.hasAttribute('checked'), c.defaultChecked].join('|')",
        "true|on|false|true|true"
    )]
    [InlineData("(rb.checked = true, [ra.checked, rb.checked].join())", "false,true")]
    [InlineData("(c.removeAttribute('checked'), c.checked)", "false")]
    [InlineData("(ta.textContent = 'new', ta.value)", "new")]
    [InlineData(
        "[s.value, s.selectedIndex, s.options.length, s.options[1].text, s.options[1].value, s.length, s.type].join('|')",
        "Two x|1|3|Two x|Two x|3|select-one"
    )]
    [InlineData("(s.value = '1', [s.selectedIndex, s.options[0].selected, s.options[1].selected].join())", "0,true,false")]
    [InlineData("(s.value = 'none', [s.selectedIndex, s.value + '|'].join())", "-1,|")]
    [InlineData("(s.selectedIndex = 2, s.value)", "Three")]
    [InlineData("(s.options[0].selected = true, s.selectedIndex)", "0")]
    [InlineData("(s.options[1].selected = false, s.selectedIndex)", "0")]
    [InlineData(
        "(s.innerHTML = '<option>x<option selected>y', [s.value, s.options[0].index, s.options[1].index].join())",
        "y,0,1"
    )]
    [InlineData(
        "(() => { const o = document.createElement('option'); o.value = 'v'; o.text = 'T'; s.append(o); s.value = 'v'; return s.selectedIndex + s.options[3].text + o.outerHTML })()",
        "3T<option value=\"v\">T</option>"
    )]
    [InlineData(
        "(() => { const e = document.createElement('select'); e.append(document.createElement('option')); return e.selectedIndex + '|' + e.value + '|' })()",
        "0||"
    )]
    [InlineData(
        "(() => { const e = document.createElement('input'); e.type = 'checkbox'; e.checked = true; return e.outerHTML + e.checked + e.value })()",
        "<input type=\"checkbox\">trueon"
    )]
    [InlineData("(() => { const e = document.createElement('input'); e.type = 'range'; return e.value + e.type })()", "50range")]
    [InlineData(
        "(() => { const e = document.createElement('input'); e.type = 'bogus'; return e.type + e.getAttribute('type') })()",
        "textbogus"
    )]
    [InlineData("[h.value, (h.value = 'z', h.getAttribute('value')), b.type, b.value, b.form.id].join('|')", "hid|z|submit||f")]
    [InlineData(
        "(t.value = 'q', c.checked = false, s.selectedIndex = 0, f.reset(), [t.value, c.checked, s.selectedIndex].join())",
        "one,true,1"
    )]
    [InlineData("f.elements.length + '|' + f.length", "10|10")]
    [InlineData("[l.htmlFor, l.getAttribute('for')].join()", "t,t")]
    [InlineData(
        "[d.open, (d.open = true, d.outerHTML), (d.open = false, d.hasAttribute('open'))].join('|')",
        "false|<details id=\"d\" open=\"\"><summary>s</summary>x</details>|false"
    )]
    [InlineData(
        "[dlg.open, (dlg.show(), dlg.open), (dlg.close('ok'), dlg.returnValue), dlg.open, (dlg.showModal(), dlg.getAttribute('open') + '|')].join()",
        "false,true,ok,false,|"
    )]
    [InlineData(
        "(dlg.show(), dlg.showModal())",
        "!InvalidStateError: Failed to execute 'showModal' on 'HTMLDialogElement': The dialog is already open as a non-modal dialog, and therefore cannot be opened as a modal dialog."
    )]
    [InlineData(
        "document.createElement('dialog').showModal()",
        "!InvalidStateError: Failed to execute 'showModal' on 'HTMLDialogElement': The element is not in a Document."
    )]
    [InlineData(
        "(() => { const e = new Image(3, 4); return e.outerHTML + (e instanceof HTMLImageElement) + e.width })()",
        "<img width=\"3\" height=\"4\">true3"
    )]
    [InlineData(
        "Image()",
        "!TypeError: Failed to construct 'Image': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
    )]
    [InlineData("new HTMLElement()", "!TypeError: Failed to construct 'HTMLElement': Illegal constructor")]
    [InlineData(
        "[t instanceof HTMLInputElement, t instanceof HTMLElement, m instanceof HTMLInputElement, 'value' in m, 'value' in t, b instanceof HTMLButtonElement].join()",
        "true,true,false,false,true,true"
    )]
    [InlineData(
        "Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').get.call(m)",
        "!TypeError: Illegal invocation"
    )]
    [InlineData("(() => { t.focus(); return document.activeElement === t })()", "true")]
    [InlineData("(() => { t.focus(); t.blur(); return document.activeElement === document.body })()", "true")]
    [InlineData("(() => { m.focus(); return document.activeElement === document.body })()", "true")]
    [InlineData("(() => { c.checked = false; c.click(); return c.checked })()", "true")]
    [InlineData("(() => { c.disabled = true; c.checked = false; c.click(); return c.checked })()", "false")]
    [InlineData("(() => { rb.click(); return ra.checked + '' + rb.checked })()", "falsetrue")]
    [InlineData(
        "[c.indeterminate, (c.indeterminate = 1, c.indeterminate), c.checked, c.matches(':indeterminate'), c.matches(':checked')].join()",
        "false,true,true,true,false"
    )]
    [InlineData("(c.indeterminate = true, c.checked = false, c.click(), [c.indeterminate, c.checked].join())", "false,true")]
    [InlineData(
        "(c.indeterminate = true, c.addEventListener('click', e => { e.preventDefault(); c.title = c.indeterminate }), c.click(), [c.title, c.indeterminate, c.checked].join())",
        "false,true,true"
    )]
    [InlineData("(c.indeterminate = true, f.reset(), [c.indeterminate, c.cloneNode().indeterminate].join())", "true,true")]
    [InlineData(
        "(c.indeterminate = true, c.type = 'radio', [c.indeterminate, c.matches(':indeterminate')].join())",
        "true,false"
    )]
    [InlineData(
        "(() => { const p = document.createElement('progress'); document.body.append(p); const empty = p.matches(':indeterminate'); p.value = 0.5; return empty + ',' + p.matches(':indeterminate') })()",
        "true,false"
    )]
    [InlineData("(() => { document.querySelector('summary').click(); return d.open })()", "true")]
    [InlineData("(() => { l.click(); return document.activeElement.id })()", "t")]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }
}
