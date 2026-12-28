namespace Darkraise.Tests.Web.Bindings;

// Which options of a select are selected as scripts choose among them, put them in, take them out and move them. Each
// row's answer is Chrome 150's as JSON.
[Trait("Category", "Webview")]
public sealed class SelectChoiceTests
{
    [Theory]
    [InlineData(
        "(() => { const s = make('select', '<div><option>x<option selected>y</div><optgroup><div><option>z</div></optgroup><p><optgroup disabled><option>q</optgroup></p>'); return [s.value, s.length, s.selectedIndex, texts(s.options), [...s.options].map(o => o.matches(':disabled'))] })()",
        """["y",4,1,["x","y","z","q"],[false,false,false,true]]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<div><option>x<option selected>y</div><p><option>z</p>'), d = s.firstChild; d.append(new Option('n')); const a = texts(s.options); d.lastChild.selected = true; const b = s.value; d.remove(); return [a, b, s.value, s.length] })()",
        """[["x","y","n","z"],"n","z",1]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a'), w = make('div', '<b><option selected>w</b>'); const n = w.querySelectorAll('option').length; s.prepend(w); const a = [s.value, s.selectedIndex]; s.length = 1; const b = s.children.length; w.innerHTML = ''; return [n, a, b, s.length, s.selectedIndex] })()",
        """[1,["w",0],1,0,-1]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a'), d = make('div', ''); d.append(make('select', '<option selected>i')); s.append(d); return [texts(s.options), s.value] })()",
        """[["a"],"a"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<div><option disabled>x</div><option>y'); return [s.value, texts([...s.querySelectorAll(':checked')])] })()",
        """["y",["y"]]"""
    )]
    [InlineData(
        "(() => { const f = '<option>a<option>a wide one', a = make('select', f), b = make('select', '<div>' + f + '</div>'); document.body.append(a, b); return a.offsetWidth === b.offsetWidth && a.offsetWidth > 60 })()",
        """true"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>x<option>y'); s.insertBefore(new Option('all'), s.firstChild); return [s.selectedIndex, s.value] })()",
        """[1,"x"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.value = 'c'; s.options[1].setAttribute('selected', 'selected'); return s.value })()",
        "\"b\""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.value = 'b'; s.value = 'c'; s.options[1].setAttribute('selected', ''); return s.value })()",
        "\"c\""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>c<option>b<option>a'); [...s.options].sort((a, b) => a.text < b.text ? -1 : 1).forEach(o => s.append(o)); return [s.value, texts(s.options)] })()",
        """["c",["a","b","c"]]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option selected>b<option>c'); s.value = 'c'; s.options[2].remove(); return s.value })()",
        "\"a\""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'), u = make('select'); s.multiple = u.multiple = true; s.options[0].selected = s.options[2].selected = true; u.append(...s.selectedOptions); return [texts(u.selectedOptions), texts(s.options), s.selectedIndex] })()",
        """[["a","c"],["b"],-1]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'), o = s.options[1]; o.selected = true; o.remove(); return [o.selected, o.outerHTML, s.value, (s.prepend(o), s.value)] })()",
        """[true,"<option>b</option>","a","b"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<optgroup><option selected>b<option selected>c</optgroup>'), g = s.children[1]; g.remove(); return [s.value, (s.prepend(g), s.value), texts(s.selectedOptions)] })()",
        """["a","c",["c"]]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'), o = [...s.options]; s.value = 'b'; s.innerHTML = ''; return [s.selectedIndex, o.map(e => e.selected), (s.append(...o), s.value)] })()",
        """[-1,[false,true],"b"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.options[0].disabled = true; const a = s.value; s.selectedIndex = -1; s.append(new Option('d')); return [a, s.value] })()",
        """["a","b"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.multiple = true; s.options[1].selected = s.options[2].selected = true; const a = texts(s.selectedOptions); s.multiple = false; return [a, texts(s.selectedOptions)] })()",
        """[["a","b","c"],["a"]]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'); s.selectedIndex = -1; s.size = 1; return s.selectedIndex })()",
        "0"
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'), c = s.cloneNode(true); c.prepend(new Option('z')); c.options[2].selected = true; return [s.value, c.value, c.length] })()",
        """["a","b",3]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option selected>b'), f = make('form'); f.append(s); s.value = 'a'; f.reset(); s.options[0].toggleAttribute('selected'); return s.value })()",
        "\"a\""
    )]
    [InlineData("(() => { const s = make('select', '<option>a<option>b'); return [...s].map(o => o.text) })()", """["a","b"]""")]
    [InlineData(
        "[2, -1, 2 ** 31].map(n => { const s = make('select'); s.size = n; return s.size + s.outerHTML })",
        """["2<select size=\"2\"></select>","0<select size=\"0\"></select>","0<select size=\"0\"></select>"]"""
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("", FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }
}
