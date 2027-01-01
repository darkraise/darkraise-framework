using Darkraise.Testing;

namespace Darkraise.Tests.Web.Bindings;

// Elements that the window has a name for, as HTML's "named access on the Window object" gives them, while the page changes.
[Trait("Category", "Webview")]
public class WindowNameTests
{
    [Theory]
    [InlineData("typeof late", "undefined")]
    [InlineData("e.id = 'late'; late === e", "true")]
    [InlineData("e.id = 'late'; e.id = 'other'; typeof late + (other === e)", "undefinedtrue")]
    [InlineData("e.setAttribute('id', 'late'); e.removeAttribute('id'); typeof late", "undefined")]
    [InlineData("d.innerHTML = '<b id=late></b>'; late.localName", "b")]
    [InlineData("d.innerHTML = '<b id=late></b>'; d.innerHTML = ''; typeof late", "undefined")]
    [InlineData("d.innerHTML = '<img name=late><b name=plain></b>'; late.localName + typeof plain", "imgundefined")]
    [InlineData("d.innerHTML = '<form></form>'; d.firstChild.name = 'late'; late.localName", "form")]
    [InlineData("var b = document.createElement('b'); b.id = 'late'; typeof late", "undefined")]
    [InlineData("var b = document.createElement('b'); b.id = 'late'; d.append(b); late === b", "true")]
    [InlineData("d.append(Object.assign(document.createElement('b'), { id: 'p' })); p.length", "2")]
    [InlineData("for (let i = 0; i < 5000; i++) e.id = 'n' + i; typeof n0 + n4999.localName", "undefinedp")]
    public void Names_follow_the_document(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open("<p id=p></p><div id=d></div>", "var e = document.getElementById('p');");
        Assert.Equal(expected, page.View.Dom!.Engine.Evaluate(script).Value.ToString());
    }
}
