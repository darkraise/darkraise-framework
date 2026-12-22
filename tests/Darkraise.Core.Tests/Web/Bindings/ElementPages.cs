using Darkraise.Scripting;

namespace Darkraise.Tests.Web.Bindings;

// The pages of the element tests, each element with an id a global variable of that name.
internal static class ElementPages
{
    private const string Members = """
        <main id="m" class="card wide  card" data-full-name="Ada" data-x="1"><p id="p" title="t">a &amp; b<br>c</p><!--note--></main>
        <form id="f"><input id="t" value="one" placeholder="ph" maxlength="5"><input id="n" type="number" value="4"><input id="r" type="range" min="0" max="10" step="2" value="5"><input id="c" type="checkbox" checked><input id="ra" type="radio" name="g" value="a" checked><input id="rb" type="radio" name="g" value="b"><textarea id="ta" rows="3">
        line</textarea><select id="s"><option value="1">One</option><optgroup label="G"><option selected>Two  x</option></optgroup><option disabled>Three</option></select><button id="b">Go</button><input id="h" type="hidden" value="hid"></form><label id="l" for="t">L</label>
        <template id="tpl"><li>item</li></template><details id="d"><summary>s</summary>x</details><dialog id="dlg">hi</dialog><img id="i" alt="none"><a id="a" href="other.html#x">link</a>
        <div id="st" style="color: red; margin: 1px 2px; --v:  a b ; width: 10PX"></div>
        """;

    private const string Boxes = """
        <style>*{margin:0} body{width:800px} #o{position:relative;margin:10px 0 0 20px;border:3px solid;padding:5px;width:300px;height:100px} #inn{margin:7px;width:50.6px;height:20px;padding:1px;border:2px solid;box-sizing:border-box} #sc{overflow:auto;width:100px;height:60px;border:4px solid;padding:6px} #big{width:300px;height:500px} #deep{width:10px;height:10px;margin-top:200px} #sp{display:block;height:3000px} #tr{width:100px;height:50px;transform:scale(2)} #ab{position:absolute;left:30px;top:40px;width:10px;height:10px} #fx{position:fixed;left:5px;top:6px;width:7px;height:8px} #vis{height:20px;width:50px} #vis div{height:70px;width:80px} #none{display:none}</style>
        <div id="o"><div id="inn"></div><div id="ab"></div></div><div id="sc"><div id="big"><div id="deep"></div></div></div><div id="tr"></div><div id="vis"><div></div></div><div id="fx"></div><div id="none"></div><table><tr><td id="td" style="padding:0"><div id="incell" style="width:9px;height:9px"></div></td></tr></table><div id="sp"></div><div id="end" style="height:10px"></div>
        """;

    private const string Names = "for (const el of document.querySelectorAll('[id]')) window[el.id] = el;";

    internal static Scripted.Page Open() => Scripted.Open(Members, Names);

    internal static Scripted.Page OpenBoxes() => Scripted.Open(Boxes, Names, height: 457);

    internal static string Answer(Scripted.Page page, string source)
    {
        ScriptResult result = page.View.Dom!.Engine.Evaluate($"String(({source}\n))");
        return result.Error is { } error ? $"!{error.Name}: {error.Message}" : result.Value.ToString();
    }
}
