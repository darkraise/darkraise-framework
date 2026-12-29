namespace Darkraise.Tests.Web.Bindings;

// The inline style, custom properties and getComputedStyle. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementStyleTests
{
    [Theory]
    [InlineData(
        "[st.style.color, st.style.margin, st.style.marginTop, st.style.width, st.style.getPropertyValue('--v'), st.style.height + '|'].join('/')",
        "red/1px 2px/1px/10px/a b/|"
    )]
    [InlineData("st.style.cssText", "color: red; margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.color = 'BLUE', st.getAttribute('style'))", "color: blue; margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.color = '#ff0000', st.style.color)", "rgb(255, 0, 0)")]
    [InlineData("(st.style.color = 'rgb(1 2 3 / 50%)', st.style.color)", "rgba(1, 2, 3, 0.5)")]
    [InlineData("(st.style.color = 'nonsense', st.style.color)", "red")]
    [InlineData("(st.style.color = '', st.style.cssText)", "margin: 1px 2px; --v: a b; width: 10px;")]
    [InlineData("(st.style.width = 5, st.style.width)", "10px")]
    [InlineData(
        "(st.style.width = '5px; color: green', st.style.cssText)",
        "color: red; margin: 1px 2px; --v: a b; width: 10px;"
    )]
    [InlineData("(st.style.opacity = 0.5, st.style.zIndex = 3, st.style.opacity + st.style.zIndex)", "0.53")]
    [InlineData(
        "(st.style.marginTop = '', st.style.cssText)",
        "color: red; margin-right: 2px; margin-bottom: 1px; margin-left: 2px; --v: a b; width: 10px;"
    )]
    [InlineData("(st.style.marginLeft = '9px', [st.style.margin, st.style.marginLeft].join('|'))", "1px 2px 1px 9px|9px")]
    [InlineData(
        "(st.style.setProperty('height', '3em', 'important'), [st.style.getPropertyPriority('height'), st.style.height, st.style.getPropertyPriority('width') + '|'].join())",
        "important,3em,|"
    )]
    [InlineData("[st.style.removeProperty('color'), st.style.color + '|'].join()", "red,|")]
    [InlineData(
        "[st.style['background-color'] = 'red', st.style.backgroundColor, st.style.background + '|'].join()",
        "red,red,|"
    )]
    [InlineData("('color' in st.style) + '' + ('nope' in st.style) + (typeof st.style.setProperty)", "truefalsefunction")]
    [InlineData("(st.style.transform = 'translate(1px, 2px)', st.style.transform)", "translate(1px, 2px)")]
    [InlineData("(st.style.backgroundImage = 'url(a.png)', st.style.backgroundImage)", "url(\"a.png\")")]
    [InlineData("(st.style.gridTemplateColumns = 'repeat(2, 1fr)', st.style.gridTemplateColumns)", "repeat(2, 1fr)")]
    [InlineData("(st.style.display = 'none', st.style.display)", "none")]
    [InlineData("(st.style.fontFamily = 'Arial, \"Segoe UI\"', st.style.fontFamily)", "Arial, \"Segoe UI\"")]
    [InlineData("(st.style.width = 'calc(100% - 10px)', st.style.width)", "calc(100% - 10px)")]
    [InlineData("(st.style.left = '-0.50em', st.style.left)", "-0.5em")]
    [InlineData("(st.style = 'top: 1px', st.style.cssText)", "top: 1px;")]
    [InlineData("(st.style.cssText = 'color:red;bogus:1;top:2px', st.getAttribute('style'))", "color: red; top: 2px;")]
    [InlineData("(st.removeAttribute('style'), st.style.cssText + st.style.length)", "0")]
    [InlineData(
        "(st.setAttribute('style', 'color: red !important; color: blue'), st.style.color + st.style.getPropertyPriority('color'))",
        "redimportant"
    )]
    [InlineData(
        "getComputedStyle(st).color + getComputedStyle(st).getPropertyValue('--v') + getComputedStyle(st).display",
        "rgb(255, 0, 0)a bblock"
    )]
    [InlineData(
        "(() => { getComputedStyle(st).color = 'red' })()",
        "!NoModificationAllowedError: Failed to set a named property 'color' on 'CSSStyleDeclaration': These styles are computed, and therefore the 'color' property is read-only."
    )]
    [InlineData(
        "[getComputedStyle(st).marginLeft, getComputedStyle(st).margin, getComputedStyle(st).width, getComputedStyle(m).display].join('|')",
        "2px|1px 2px|10px|block"
    )]
    [InlineData("getComputedStyle(document.createElement('p')).color + '|'", "|")]
    [InlineData(
        "getComputedStyle({})",
        "!TypeError: Failed to execute 'getComputedStyle' on 'Window': parameter 1 is not of type 'Element'."
    )]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }
}
