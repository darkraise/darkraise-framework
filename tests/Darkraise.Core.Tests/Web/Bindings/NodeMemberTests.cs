namespace Darkraise.Tests.Web.Bindings;

// Siblings put beside each other. Each row's answer is Chrome 150's.
[Trait("Category", "Webview")]
public sealed class NodeMemberTests
{
    // The nodes given may stand beside the one they are put at, or be it.
    [Theory]
    [InlineData("a.replaceWith(b, a)", "b a i")]
    [InlineData("a.replaceWith(b, 'x')", "b x i")]
    [InlineData("a.replaceWith(a)", "a b i")]
    [InlineData("a.replaceWith(b)", "b i")]
    [InlineData("b.replaceWith(i, a)", "i a")]
    [InlineData("a.after(b)", "a b i")]
    [InlineData("a.after(b, i)", "a b i")]
    [InlineData("a.after(i, b)", "a i b")]
    [InlineData("a.after(a)", "a b i")]
    [InlineData("a.after('x', b)", "a x b i")]
    [InlineData("i.before(b)", "a b i")]
    [InlineData("i.before(b, a)", "b a i")]
    [InlineData("b.before(b, 'x')", "a b x i")]
    [InlineData("a.before(a)", "a b i")]
    public void Siblings_come_where_the_nodes_that_stay_are(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            "<div id=h><a></a><b></b><i></i></div>",
            "const h = document.getElementById('h'), [a, b, i] = h.children;"
        );
        page.Eval(script);
        Assert.Equal(expected, page.Eval("[...h.childNodes].map(n => n.localName || n.data).join(' ')"));
    }
}
