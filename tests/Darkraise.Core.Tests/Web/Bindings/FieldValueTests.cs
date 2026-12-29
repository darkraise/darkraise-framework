namespace Darkraise.Tests.Web.Bindings;

// What the inputs of each type keep of a value (HTML §4.10.5.1), and the members that read it. Each row's answer is Chrome 150's as
// JSON, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed class FieldValueTests
{
    private const string Body = """<form id=f><input id=i><output id=o for=i>0</output></form>""";

    [Theory]
    [InlineData(
        "['#ABCDEF', 'red', '#abc', 'rgb(1,2,3)', '', 'x', '#12345', '#11223344', 'rgba(1,2,3,.5)', ' #ffffff ', 'transparent', 'currentcolor', 'lab(50 40 20)'].map(v => { const i = input('color', '#010203'); i.value = v; return i.value })",
        """["#abcdef","#ff0000","#aabbcc","#010203","#000000","#000000","#000000","#112233","#010203","#ffffff","#000000","#000000","#b95857"]"""
    )]
    [InlineData(
        "['2024-02-29', '2023-02-29', '2024-1-1', '0000-01-01', '0001-01-01', '12024-01-01', '275760-09-13', '275760-09-14', '2024-01-01 ', '2024-13-01'].map(v => input('date', v).value)",
        """["2024-02-29","","","","0001-01-01","12024-01-01","275760-09-13","","",""]"""
    )]
    [InlineData(
        "['10:00', '1:00', '24:00', '23:59', '10:00:05', '10:00:05.5', '10:00:05.1234', '10:00:00.000', '10:60'].map(v => input('time', v).value)",
        """["10:00","","","23:59","10:00:05","10:00:05.5","","10:00:00.000",""]"""
    )]
    [InlineData(
        "['2024-01-01T10:00', '2024-01-01 10:00', '2024-01-01T10:00:00', '2024-01-01T10:00:05.500', '2024-01-01T10:00Z', '2024-01-01t10:00'].map(v => input('datetime-local', v).value)",
        """["2024-01-01T10:00","2024-01-01T10:00","2024-01-01T10:00","2024-01-01T10:00:05.5","",""]"""
    )]
    [InlineData(
        "['2024-01', '2024-13', '2024-1', '0001-01', '275760-09', '275760-10'].map(v => input('month', v).value)",
        """["2024-01","","","0001-01","275760-09",""]"""
    )]
    [InlineData(
        "['2024-W01', '2024-W53', '2020-W53', '2024-w01', '2024-W1', '2024-W00', '275760-W37', '275760-W38'].map(v => input('week', v).value)",
        """["2024-W01","","2020-W53","","","","275760-W37",""]"""
    )]
    [InlineData(
        "['1', '+1', '-1', '1.', '.5', '-.5', '1.e5', '1e+5', '1E5', 'e5', '-', '1e400', '--1', 'Infinity', '1 ', '1e-400'].map(v => input('number', v).value)",
        """["1","","-1","",".5","-.5","1.e5","1e+5","1E5","","","","","","","1e-400"]"""
    )]
    [InlineData(
        "(() => { const m = input('email'); m.multiple = true; m.value = ' a@b , c@d\\n'; return [m.value, input('email', ' a@b\\n ').value, input('url', ' h t\\n ').value, input('text', ' a\\n ').value, input('search', ' 1 ').value, input('hidden', ' \\n1 ').value] })()",
        """["a@b,c@d","a@b","h t"," a "," 1 "," \n1 "]"""
    )]
    [InlineData(
        "[input('color').value, input('date').value, ...['number', 'date', 'color', 'email'].map(type => { const i = make('input'); i.setAttribute('value', ' X '); i.type = type; return i.value })]",
        """["#000000","","","","#000000","X"]"""
    )]
    [InlineData(
        "['number', 'date', 'color', 'range', 'email', 'text', 'checkbox', 'hidden'].map(type => { const i = make('input'); i.value = 'k '; i.type = type; return [i.value, i.getAttribute('value')] })",
        """[["",null],["",null],["#000000",null],["50",null],["k",null],["k ",null],["k ","k "],["k ","k "]]"""
    )]
    [InlineData(
        "(() => { const i = input('color', '#ffffff'); i.type = 'text'; const j = input('hidden', 'q'); j.type = 'text'; return [i.value, j.value] })()",
        """["#ffffff","q"]"""
    )]
    [InlineData(
        "[['date', '1970-01-02'], ['time', '01:00:01.5'], ['month', '1971-02'], ['week', '1970-W02'], ['datetime-local', '1970-01-01T00:01'], ['date', '1600-02-29'], ['date'], ['text', '1']].map(([type, v]) => String(input(type, v).valueAsNumber))",
        """["86400000","3601500","13","345600000","60000","-11670998400000","NaN","NaN"]"""
    )]
    [InlineData(
        "['date', 'time', 'month', 'week', 'datetime-local'].map(type => [0, 86400000.6, 90061500, -1, NaN, 1e20].map(n => { const i = input(type); i.valueAsNumber = n; return i.value }))",
        """[["1970-01-01","1970-01-02","1970-01-02","1969-12-31","",""],["00:00","00:00","01:01:01.500","23:59:59.999","","09:46:40"],["1970-01","","","1969-12","",""],["1970-W01","1970-W01","1970-W01","1970-W01","",""],["1970-01-01T00:00","1970-01-02T00:00:00.001","1970-01-02T01:01:01.5","1969-12-31T23:59:59.999","",""]]"""
    )]
    [InlineData(
        "input('date').valueAsNumber = Infinity",
        "!TypeError: Failed to set the 'valueAsNumber' property on 'HTMLInputElement': The value provided is infinite."
    )]
    [InlineData(
        "[[0, 1, .1, .35], [0, 1, .1, .25], [-1, 1, .1, -.25], [0, 10, 3, 10], [0, 1, .01, .145], [0, 100, 'any', 33.123456789], [1, 2, .3, 1.45], [0, 1e6, .001, 1234.5675]].map(([min, max, step, v]) => { const i = input('range'); Object.assign(i, { min, max, step, value: v }); return i.value })",
        """["0.4","0.3","-0.2","9","0.15","33.123456789","1.6","1234.568"]"""
    )]
    [InlineData(
        "['number', 'date', 'email', 'color', 'range', 'checkbox', 'time', 'url', 'tel', 'search', 'password'].map(type => input(type).selectionStart)",
        "[null,null,null,null,null,null,null,0,0,0,0]"
    )]
    [InlineData(
        "input('number').selectionStart = 1",
        "!InvalidStateError: Failed to set the 'selectionStart' property on 'HTMLInputElement': The input element's type ('number') does not support selection."
    )]
    [InlineData(
        "input('number').setSelectionRange(0, 1)",
        "!InvalidStateError: Failed to execute 'setSelectionRange' on 'HTMLInputElement': The input element's type ('number') does not support selection."
    )]
    [InlineData(
        "(() => { const o = $('o'), a = [o.value, o.type, o.form.id, String(o.htmlFor)]; o.value = 'q'; a.push(o.textContent, o.defaultValue); $('f').reset(); return a.concat(o.value) })()",
        """["0","output","f","i","q","0","0"]"""
    )]
    [InlineData(
        "(() => { $('i').select(); const a = document.activeElement.id, hidden = make('input'); hidden.style.display = 'none'; document.body.append(hidden); hidden.select(); return [a, document.activeElement.id] })()",
        """["i","i"]"""
    )]
    [InlineData(
        "(() => { const i = make('input'), a = [i.size]; i.size = 60; a.push(i.getAttribute('size')); i.setAttribute('size', '0'); const t = make('textarea'); t.setAttribute('cols', '0'); return a.concat(i.size, t.cols, t.rows) })()",
        """[20,"60",20,20,2]"""
    )]
    [InlineData(
        "make('input').size = 0",
        "!IndexSizeError: Failed to set the 'size' property on 'HTMLInputElement': The value provided is 0, which is an invalid size."
    )]
    [InlineData(
        "[null, undefined].map(v => { const seen = [], see = (node, name, read) => { node[name] = v; seen.push(node[read ?? name]); }; see(make('p', 'z'), 'textContent'); see(document.createTextNode('z'), 'nodeValue'); see(make('p', 'z'), 'innerText', 'textContent'); see(document.createTextNode('z'), 'data'); see(make('option'), 'text'); see(make('textarea'), 'defaultValue'); return seen })",
        """[["","","","","null","null"],["","","undefined","undefined","undefined","undefined"]]"""
    )]
    [InlineData(
        "['value=15 step=10', 'max=1 step=0.1 value=0.55', 'min=-5', 'value=50 max=10 step=100'].map(a => { const d = make('div', '<input type=range ' + a + '>'), i = d.firstChild, v = [i.value]; for (const x of [22, 8, 0.35, -1]) { i.value = x; v.push(i.value) } return v.join() })",
        """["15,25,5,5,5","0.55,0.95,0.95,0.35,0.05","48,22,8,0,-1","10,10,8,0.35,0"]"""
    )]
    [InlineData(
        "(() => { const i = input('range'); i.min = -5; i.max = 5; const a = i.value; i.max = 50; i.setAttribute('value', '7'); return [a, i.value] })()",
        """["5","7"]"""
    )]
    [InlineData(
        "[['number', '5', { min: 0, max: 10, step: 3 }], ['number', '4', { min: 1, step: 2 }], ['number', '', { min: 3, max: 10 }], ['number', '9', { max: 2 }], ['number', '2', { min: 5, max: 1 }], ['range', '.5', { min: 0, max: 1, step: .1 }], ['date', '2024-02-28', {}], ['date', '', {}], ['date', '2024-01-01', { step: 7 }], ['month', '2024-12', {}], ['week', '2024-W52', {}], ['time', '10:00', { step: 1 }], ['time', '23:59', {}], ['datetime-local', '2024-01-01T00:00', {}]].map(([type, value, more]) => ['stepUp', 'stepDown'].map(name => { const i = input(type); Object.entries(more).forEach(e => i.setAttribute(...e)); i.value = value; i.readOnly = true; i[name](); return i.value }).join(' '))",
        """["6 3","5 3","3 3","9 2","2 2","0.6 0.4","2024-02-29 2024-02-27","1970-01-02 1969-12-31","2024-01-04 2023-12-28","2025-01 2024-11","2025-W01 2024-W51","10:00:01 09:59:59","23:59 23:58","2024-01-01T00:01 2023-12-31T23:59"]"""
    )]
    [InlineData(
        "(() => { const i = input('number', '0.1'); i.step = .2; i.stepUp(3); const a = i.value; i.stepUp(-2); return [a, i.value, i.stepDown.length] })()",
        """["0.6","0.2",0]"""
    )]
    [InlineData(
        "input('text', '1').stepUp()",
        "!InvalidStateError: Failed to execute 'stepUp' on 'HTMLInputElement': This form element is not steppable."
    )]
    [InlineData(
        "(() => { const i = input('number', '1'); i.step = 'any'; i.stepDown() })()",
        "!InvalidStateError: Failed to execute 'stepDown' on 'HTMLInputElement': This form element does not have an allowed value step."
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }
}
