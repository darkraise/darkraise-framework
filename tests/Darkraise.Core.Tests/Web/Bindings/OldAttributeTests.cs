namespace Darkraise.Tests.Web.Bindings;

// The members and the leniency that scripts of old pages count on. Each row's answer is Chrome 150's for the same page.
[Trait("Category", "Webview")]
public sealed class OldAttributeTests
{
    [Theory]
    [InlineData(
        "<body bgcolor=red text=\"#010203\"><table id=t border=2 bgcolor=blue cellpadding=3><tr><td id=c nowrap></table><font id=f color=red face=x size=4></font><br id=b clear=all><hr id=h noshade size=3><img id=g hspace=4 border=1><ul id=u compact>",
        "[document.body.bgColor,document.body.text,document.body.vLink,t.border,t.bgColor,t.cellPadding,t.cellSpacing,c.noWrap,c.bgColor,f.color,f.face,f.size,b.clear,h.noShade,h.size,g.hspace,g.border,u.compact].map(String).join(\"|\")",
        "red|#010203||2|blue|3||true||red|x|4|all|true|3|4|1|true"
    )]
    [InlineData(
        "<!doctype html><table id=t></table><font id=f></font><script>t.bgColor=null;t.border=null;t.width=5;f.color='red';t.cellPadding=3;document.body.link='blue'</script>",
        "[t.outerHTML,f.outerHTML,document.body.getAttribute('link'),f.constructor.name].map(String).join(\"|\")",
        "<table id=\"t\" bgcolor=\"\" border=\"null\" width=\"5\" cellpadding=\"3\"></table>|<font id=\"f\" color=\"red\"></font>|blue|HTMLFontElement"
    )]
    [InlineData(
        "<div id=a class=\"x FOO\" style=\"color:red\"></div><div id=B></div>",
        "[document.querySelectorAll('.foo').length,document.getElementsByClassName('foo').length,document.querySelector('#A')&&1,document.getElementById('A'),(a.style.width='100',a.style.width),(a.style.color='ff0000',a.style.color),(a.style.setProperty('height','20'),a.style.height),(a.style.cssText='margin:5',a.style.cssText),a.matches('.Foo')].map(String).join(\"|\")",
        "1|1|1|null|100px|rgb(255, 0, 0)|20px|margin: 5px;|true"
    )]
    [InlineData(
        "<div id=a></div>",
        "[[...[1]].map(()=>{const l=document.getElementsByClassName('foo');const n=l.length;a.className='FOO';const m=l.length;a.className='';return [n,m,l.length]})].map(String).join(\"|\")",
        "0,1,0"
    )]
    [InlineData(
        "<!doctype html><div id=a class=\"x FOO\" style=\"color:red\"></div>",
        "[document.querySelectorAll('.foo').length,(a.style.width='100',a.style.width),(a.style.color='ff0000',a.style.color),document.querySelector('#A')].map(String).join(\"|\")",
        "0||red|null"
    )]
    public void Old_pages_get_the_answers_of_Chrome(string html, string source, string expected)
    {
        using Scripted.Page page = Scripted.OpenHtml(html + "<script></script>");

        Assert.Equal(expected, page.Eval(source));
    }
}
