namespace Darkraise.Tests.Web.Bindings;

// Handler properties and attributes, whose text sees its element, form and document. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementHandlerTests
{
    [Theory]
    [InlineData("typeof onload + String(m.onclick) + String(window.onclick) + String(document.onclick)", "objectnullnullnull")]
    [InlineData("(m.onclick = 5, String(m.onclick))", "null")]
    [InlineData("(() => { const g = () => 1; m.onclick = g; return m.onclick === g })()", "true")]
    [InlineData(
        "(m.setAttribute('onclick', 'return 1'), m.onclick = null, String(m.onclick) + m.getAttribute('onclick'))",
        "nullreturn 1"
    )]
    [InlineData("(m.setAttribute('onclick', 'return 1'), m.removeAttribute('onclick'), String(m.onclick))", "null")]
    [InlineData(
        "(t.setAttribute('oninput', 'return [id, value, this.id, elements.length > 3, title, typeof missing].join()'), t.oninput())",
        "t,one,t,true,,undefined"
    )]
    [InlineData(
        "(t.setAttribute('oninput', 'value = \"set\"; id = \"t9\"; newGlobal = 1'), t.oninput(), [t.value, t.id, window.newGlobal].join())",
        "set,t9,1"
    )]
    [InlineData(
        "(b.setAttribute('onclick', 'return getElementById(\"m\") === m && querySelector(\"p\") === document.querySelector(\"p\")'), b.onclick())",
        "false"
    )]
    [InlineData("(m.setAttribute('onclick', 'remove()'), m.onclick())", "!ReferenceError: remove is not defined")]
    [InlineData("(m.setAttribute('onclick', 'return (() => id)() + getAttribute(\"id\")'), m.onclick())", "mm")]
    [InlineData("(m.setAttribute('onclick', '}); alert(1); (function(){'), String(m.onclick))", "null")]
    [InlineData(
        "(document.body.setAttribute('onload', 'return 1'), window.onload === document.body.onload && typeof window.onload)",
        "function"
    )]
    [InlineData("(document.body.onclick = () => 1, String(window.onclick))", "null")]
    [InlineData("(m.setAttribute('onsave', 'window.ran = 1'), m.dispatchEvent(new Event('save')), typeof ran)", "undefined")]
    [InlineData(
        "(b.setAttribute('onfocusin', 'window.ran = 1'), b.focus(), [typeof ran, typeof b.onfocusin].join())",
        "number,undefined"
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }
}
