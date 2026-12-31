using Darkraise.Text.Html.Core;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

[Trait("Category", "Webview")]
public sealed class DocumentWriteTests
{
    [Theory]
    [InlineData(
        "document.write('<div id=x>a</div>'); const x = document.getElementById('x'); x.textContent = 'b'; console.log(x.previousSibling.localName); document.write('<i>c</i>')",
        "script",
        "<div id=\"x\">b</div><i>c</i>"
    )]
    [InlineData(
        "document.write('<div id=x>'); console.log(document.getElementById('x')); document.write('a<br>'); document.write('</div>'); console.log(document.getElementById('x').innerHTML)",
        "null,a<br>",
        "<div id=\"x\">a<br></div>"
    )]
    [InlineData(
        "document.write('a'); document.write('b &am'); document.write('p; c'); document.write('<b>d</b>'); document.write('e'); console.log(s.nextSibling.data, s.parentNode.childNodes.length)",
        "ab & c 4",
        "ab &amp; c<b>d</b>e"
    )]
    [InlineData(
        "document.write('<style>a > b { content: \"</b>\" }</sty'); console.log(document.querySelector('style')); document.write('le><p>x</p>'); console.log(document.querySelector('style').textContent.length)",
        "null,25",
        "<style>a > b { content: \"</b>\" }</style><p>x</p>"
    )]
    [InlineData(
        "document.write('<!-- <p> --><a title=\"<p>\" href=x>l</a>'); console.log(document.querySelectorAll('p').length, document.querySelector('a').title)",
        "0 <p>",
        "<!-- <p> --><a title=\"&lt;p&gt;\" href=\"x\">l</a>"
    )]
    [InlineData(
        "document.write('<svg><path d=\"M0 0\"/></svg>'); console.log(document.querySelector('path').parentNode.localName)",
        "svg",
        "<svg><path d=\"M0 0\"></path></svg>"
    )]
    [InlineData("document.write('<p>a<p>b'); console.log(document.querySelector('p'))", "null", "<p>a</p><p>b</p>")]
    [InlineData(
        "document.write('<script>console.log(\"inner\")<\\/script>'); console.log('outer')",
        "outer,inner",
        "<script>console.log(\"inner\")</script>"
    )]
    public void What_a_script_writes_is_there_once_it_is_whole(string script, string log, string written)
    {
        using Scripted.Page page = Scripted.OpenHtml(
            $"<!doctype html><body><div id=d><script id=s>const s = document.querySelector('#s'); {script}</script></div>"
        );
        Assert.Equal(log, string.Join(',', page.Log));
        Assert.Equal(written, page.Eval("d.innerHTML.slice(s.outerHTML.length)"));
    }

    [Fact]
    public void What_the_head_has_no_place_for_goes_to_the_body_in_its_order()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><head><script>document.write('<meta name=m>'); document.write('<b>1</b>'); document.write('<b>2</b>'); document.write('<link rel=x>'); console.log(document.body.children.length)</script></head><body><p>x</p>"
        );
        Assert.Equal(["4"], page.Log);
        Assert.Equal("B1,B2,LINK,Px", page.Eval("[...document.body.children].map(e => e.nodeName + e.textContent)"));
        Assert.Equal("SCRIPT,META", page.Eval("[...document.head.children].map(e => e.nodeName)"));
    }

    [Fact]
    public void Much_that_is_written_in_small_parts_is_read_once()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><body><script>document.write('<table>'); for (let i = 0; i < 20000; i++) document.write('<tr><td>' + i + '</td></tr>'); document.write('</table>'); console.log(document.querySelectorAll('td').length)</script>"
        );
        Assert.Equal(["20000"], page.Log);
    }

    // The clock moves by a millisecond at each reading.
    [Theory]
    [InlineData("<div>", "<b></b>")]
    [InlineData("<div title='", "abcdefg")]
    [InlineData("<svg>", "<b></b>")]
    public void A_long_text_is_looked_through_by_the_clock(string open, string part)
    {
        var host = new ManualWebHost();
        using Scripted.Page page = Scripted.OpenHtml("<!doctype html><p></p><script></script>", host: host);
        DomBindings dom = page.View.Dom!;
        dom.BeginWriting(dom.Document.Descendants().OfType<HtmlElement>().First(e => e.LocalName == "script"));
        Assert.Null(dom.Engine.Evaluate($"text = `{open}` + '{part}'.repeat(100000); text[0]").Error);
        TimeSpan start = host.Now;
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(1);
        Assert.Null(dom.Engine.Evaluate("document.write(text)").Error);
        host.AdvancePerCheck = TimeSpan.Zero;
        Assert.InRange((host.Now - start).TotalMilliseconds, 30, 900);
    }

    [Fact]
    public void Text_that_is_too_deep_waits_for_the_end_without_being_looked_at()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "document.write('<div>'.repeat(300) + 'a' + '</div>'.repeat(300)); console.log(document.querySelectorAll('div').length);"
                + "document.write('<svg><g/></svg><i>b</i>')"
        );
        Assert.Equal(["0"], page.Log);
        Assert.Equal(
            "300,1,1,b",
            page.Eval(
                "['div', 'svg', 'g', 'i'].map((n, i) => i < 3 ? document.querySelectorAll(n).length : document.querySelector(n).textContent)"
            )
        );
    }

    // Whether the written scripts are in the document is looked up in a task, once for each node above them.
    [Theory]
    [InlineData(5000)]
    [InlineData(0)]
    public void The_written_scripts_are_looked_up_in_the_time_of_a_task(int millisecondsPerReading)
    {
        var host = new ManualWebHost();
        using Scripted.Page page = Scripted.OpenHtml("<!doctype html><script></script>", host: host);
        DomBindings dom = page.View.Dom!;
        dom.BeginWriting(dom.Document.Descendants().OfType<HtmlElement>().First(e => e.LocalName == "script"));
        Assert.Null(
            dom.Engine.Evaluate(
                "document.write('<div>'.repeat(200) + '<script></scr' .concat('ipt>').repeat(9000) + '</div>'.repeat(200)); document.querySelector('div script').remove()"
            ).Error
        );
        host.AdvancePerCheck = TimeSpan.FromMilliseconds(millisecondsPerReading);
        IReadOnlyList<HtmlElement> scripts = dom.EndWriting();
        host.AdvancePerCheck = TimeSpan.Zero;
        Assert.Equal(millisecondsPerReading == 0 ? 8999 : 0, scripts.Count);
        Assert.Equal(millisecondsPerReading > 0, page.ScriptIssues.Any());
    }
}
