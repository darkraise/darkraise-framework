namespace Darkraise.Tests.Web.Bindings;

// The lists of a form's controls and a select's options, by index and by name, and what of them a script changes. Each row's answer is Chrome 150's as
// JSON, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed class FormListTests
{
    private const string Body =
        """<form id=f name=ff action=act><input name=g type=radio value=1><input name=g type=radio value=2 checked><input id=i name=email value=v><input id=one name=length value=L><button name=submit id=sb>s</button><img id=im name=pic><select id=ms multiple><option selected>1<option>2<option selected>3</select><select id=lb size=3><option selected>1<option selected>2<option>3</select></form><p id=p><b id=x></b><i name=y></i></p>""";

    [Theory]
    [InlineData(
        "(() => { const g = $('f').elements.g; return [String(g), g.value, g.length, $('f').g.value, g === $('f').elements.g] })()",
        """["[object RadioNodeList]","2",2,"2",true]"""
    )]
    [InlineData(
        "(() => { const g = $('f').elements.g; g.value = '1'; const first = $('f')[0].checked; g.value = 'none'; return [first, g.value] })()",
        """[true,"1"]"""
    )]
    [InlineData(
        "[$('f').submit === $('sb'), $('f').length === $('one'), $('f').elements.length, $('f').name, $('f').pic === $('im'), $('f').elements.pic]",
        """[true,true,7,"ff",true,null]"""
    )]
    [InlineData("['email' in $('f'), 'nope' in $('f'), $('f').nope, Object.keys($('f')).length]", "[true,false,null,7]")]
    [InlineData("(() => { $('f').email = 'q'; $('f').foo = 5; return [$('f').email === $('i'), $('f').foo] })()", "[true,5]")]
    [InlineData(
        "(() => { $('i').name = 'other'; const a = [typeof $('f').email, $('f').other === $('i')]; $('i').remove(); return a.concat($('f').elements.other) })()",
        """["undefined",true,null]"""
    )]
    [InlineData(
        "(() => { const t = make('template', '<form><input name=submit></form>'), f = t.content.firstChild; return [f.submit === f[0], (n => n.submit === n[0])(f.cloneNode(true))] })()",
        "[true,true]"
    )]
    [InlineData(
        "(() => { const c = $('p').children; return [c.x === $('x'), c.y.localName, Object.getOwnPropertyNames(c), Object.keys(c), Object.getOwnPropertyDescriptor(c, 'x').writable] })()",
        """[true,"i",["0","1","x","y"],["0","1"],false]"""
    )]
    [InlineData(
        "[String($('f').elements), String($('ms').options), String($('ms').selectedOptions), $('ms').options === $('ms').options]",
        """["[object HTMLFormControlsCollection]","[object HTMLOptionsCollection]","[object HTMLCollection]",true]"""
    )]
    [InlineData(
        "[$('ms').selectedIndex, texts($('ms').selectedOptions), $('ms').value, $('ms').options[2].selected]",
        """[0,["1","3"],"1",true]"""
    )]
    [InlineData(
        "(() => { const s = $('ms'), live = s.selectedOptions, seen = []; s.options[1].selected = true; seen.push(texts(live)); s.selectedIndex = 1; seen.push(texts(live)); s.options[0].selected = true; s.value = '3'; seen.push(texts(live)); s.options[2].selected = false; return seen.concat(live.length, s.selectedIndex) })()",
        """[["1","2","3"],["2"],["3"],0,-1]"""
    )]
    [InlineData(
        "(() => { const s = $('ms'); s.options[0].selected; s.multiple = false; return texts(s.selectedOptions) })()",
        """["1"]"""
    )]
    [InlineData(
        "(() => { const s = $('lb'), a = [s.selectedIndex, texts(s.selectedOptions)]; s.options[1].selected = false; return a.concat(s.selectedIndex) })()",
        """[1,["2"],-1]"""
    )]
    [InlineData(
        "[new Option('t', 'v', true, true).outerHTML, new Option().outerHTML, new Option('a', 'b', false, true).outerHTML, new Option('a', 'b', false, true).selected]",
        """["<option value=\"v\" selected=\"\">t</option>","<option></option>","<option value=\"b\">a</option>",true]"""
    )]
    [InlineData(
        "Option('a')",
        "!TypeError: Failed to construct 'Option': Please use the 'new' operator, this DOM object constructor cannot be called as a function."
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a'); s.options.add(new Option('b')); s.add(new Option('c'), 0); s.add(new Option('d'), s.options[1]); return texts(s.options) })()",
        """["c","d","a","b"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a'); s.options[1] = new Option('b'); s.options[3] = new Option('d'); s.options[0] = null; return s.innerHTML })()",
        "\"<option>b</option><option></option><option>d</option>\""
    )]
    [InlineData(
        "make('select').options[0] = 5",
        "!TypeError: Failed to set an indexed property [0] on 'HTMLOptionsCollection': parameter 2 is not of type 'HTMLOptionElement'."
    )]
    [InlineData(
        "make('select').add('x')",
        "!TypeError: Failed to execute 'add' on 'HTMLSelectElement': The provided value is not of type '(HTMLOptGroupElement or HTMLOptionElement)'."
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'); s.options.length = 1; const a = s.innerHTML; s.options.length = 3; s.length = 2; s.length = 200000; return [a, s.innerHTML, s.length] })()",
        """["<option>a</option>","<option>a</option><option></option>",2]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.options.remove(1); s.remove(0); s.options.remove(9); return [s.innerHTML, s[0].text, s.item(0).text, s.namedItem('q')] })()",
        """["<option>c</option>","c","c",null]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'); s.value = 'b'; s.append(new Option('c', 'c', false, true)); const a = s.value, o = make('option', 'k'); o.setAttribute('selected', ''); s.prepend(o); return [a, s.value] })()",
        """["c","k"]"""
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b'); s.value = 'zz'; s.title = 'x'; const a = s.selectedIndex; s.append(make('option', 'c')); return [a, s.selectedIndex] })()",
        "[-1,0]"
    )]
    [InlineData(
        "(() => { const s = make('select'); s.value = 'y'; s.innerHTML = '<option disabled>x<option>y'; return s.selectedIndex })()",
        "1"
    )]
    [InlineData(
        "(() => { const s = make('select', '<option>a<option>b<option>c'); s.value = 'c'; s.options[0].remove(); const a = s.value; s.options[1].remove(); return [a, s.value] })()",
        """["c","b"]"""
    )]
    [InlineData(
        "(() => { const d = make('div', '<input value=q><input type=checkbox><textarea>w</textarea><input type=radio name=z checked>'); d.children[0].value = 't'; d.children[1].checked = true; d.children[2].value = 'mm'; const c = d.cloneNode(true).children; c[0].setAttribute('value', 'n'); c[2].textContent = 'o'; return [c[0].value, c[1].checked, c[2].value, d.children[3].checked, c[3].checked, d.children[0].cloneNode().value] })()",
        """["t",true,"mm",true,true,"t"]"""
    )]
    [InlineData(
        "(() => { const x = $('f').email; x.name = 'other'; const a = [$('f').email === x, $('f').other === x, $('f').elements.email]; x.remove(); return a.concat(typeof $('f').email, typeof $('f').other) })()",
        """[true,true,null,"undefined","undefined"]"""
    )]
    [InlineData(
        "(() => { const x = $('f').email; x.name = 'other'; $('one').name = 'email'; return $('f').email === $('one') })()",
        "true"
    )]
    [InlineData("[...make('form', '<input value=a><p><button value=b></button>')].map(e => e.value)", """["a","b"]""")]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, FieldPages.Script);
        Assert.Equal(expected, page.Eval($"show(() => ({source}))"));
    }
}
