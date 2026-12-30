using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// elementFromPoint and elementsFromPoint, with Chrome's answers.
[Trait("Category", "Webview")]
public class ElementsAtPointTests
{
    private const string Body =
        "<style>body{margin:0;font:16px/20px WebBox}div{position:absolute;left:0;top:300px;width:100px;height:50px}</style>"
        + "<div id=box><span id=in style='display:block;width:50px;height:20px'>x</span></div>"
        + "<div id=none style='pointer-events:none'></div><p id=a style='margin:0'>one two</p>";

    private const string Script =
        "const $ = (i) => document.getElementById(i), n = (e) => e && (e.id || e.nodeName);"
        + "const at = (x, y) => n(document.elementFromPoint(x, y)) + ' ' + document.elementsFromPoint(x, y).map(n);";

    [Theory]
    [InlineData("at(10, 310)", "in in,box,HTML")]
    [InlineData("at(80, 310)", "box box,HTML")]
    [InlineData("at(300, 500)", "HTML HTML")]
    [InlineData("at(2, 5)", "a a,BODY,HTML")]
    [InlineData("at(-1, 5)", "null ")]
    [InlineData("at(5, innerHeight)", "null ")]
    [InlineData("at(innerWidth, 5)", "null ")]
    [InlineData("at('80', '310')", "box box,HTML")]
    [InlineData("($('box').inert = true, at(10, 310))", "HTML HTML")]
    [InlineData("($('box').style.visibility = 'hidden', at(10, 310))", "HTML HTML")]
    [InlineData("($('box').style.left = '200px', at(10, 310) + ' ' + at(210, 310))", "HTML HTML in in,box,HTML")]
    [InlineData("document.elementFromPoint.length", "2")]
    public void The_elements_at_a_point(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(expected, page.Eval(source));
    }

    [Fact]
    public void No_row_of_a_table_is_at_a_point()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0;font:16px/20px WebBox}</style><div id=t style='display:table;border-spacing:20px'>"
                + "<div style='display:table-row-group'><div id=r style='display:table-row;background:red'>"
                + "<div id=c style='display:table-cell'>xxx</div><div style='display:table-cell'>yyy</div></div></div></div>",
            Script
        );
        Assert.Equal("c c,t,BODY,HTML t t,BODY,HTML", page.Eval("at(25, 25) + ' ' + at(75, 25)"));
    }

    [Theory]
    [InlineData("$('a').style.pointerEvents = 'none'", "BODY,HTML")]
    [InlineData("$('a').style.visibility = 'hidden'", "BODY,HTML")]
    [InlineData("$('a').style.transform = 'translate(50px)'", "BODY,HTML")]
    [InlineData("$('box').style.top = 0", "in,box,a,BODY,HTML")]
    [InlineData("$('box').style.cssText = 'top:0;z-index:-1'", "a,BODY,in,box,HTML")]
    public void A_shown_frame_is_not_asked_after_a_change(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal("a,BODY,HTML", page.Eval("document.elementsFromPoint(2, 5).map(n)"));
        page.Settle();
        Assert.Equal(expected, page.Eval($"({source}, document.elementsFromPoint(2, 5).map(n))"));
    }

    [Fact]
    public void A_modal_dialog_covers_the_page()
    {
        using Scripted.Page page = Scripted.Open(
            Body + "<dialog id=dlg style='width:20px;height:20px;padding:0;border:0;margin:0;left:400px;top:0'></dialog>",
            Script + "$('dlg').showModal();"
        );
        Assert.Equal("dlg dlg,HTML dlg dlg,HTML", page.Eval("at(10, 310) + ' ' + at(405, 5)"));
    }

    [Fact]
    public void Scrolling_moves_what_is_at_a_point()
    {
        using Scripted.Page page = Scripted.Open(
            "<style>body{margin:0}</style><section id=s style='height:100px;overflow:auto'><p id=p1 style='margin:0;height:100px'></p>"
                + "<p id=p2 style='margin:0;height:100px'></p></section><p id=long style='margin:0;height:2000px'></p>",
            Script
        );
        Assert.Equal("p1", page.Eval("n(document.elementFromPoint(5, 50))"));
        Assert.Equal("p2", page.Eval("($('s').scrollTop = 100, n(document.elementFromPoint(5, 50)))"));
        Assert.Equal("p1", page.Eval("($('s').scrollTop = 0, n(document.elementFromPoint(5, 50)))"));
        Assert.Equal("long", page.Eval("(scrollTo(0, 500), n(document.elementFromPoint(5, 50)))"));
    }

    [Theory]
    [InlineData(
        "document.elementFromPoint(1)",
        "TypeError: Failed to execute 'elementFromPoint' on 'Document': 2 arguments required, but only 1 present."
    )]
    [InlineData(
        "document.elementFromPoint(NaN, 1)",
        "TypeError: Failed to execute 'elementFromPoint' on 'Document': The provided double value is non-finite."
    )]
    [InlineData(
        "document.elementsFromPoint(Infinity, 1)",
        "TypeError: Failed to execute 'elementsFromPoint' on 'Document': The provided double value is non-finite."
    )]
    public void Wrong_points_throw(string source, string error)
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        Assert.Equal(error, page.Throws(source));
    }

    [Fact]
    public void Asking_without_end_ends_at_the_deadline()
    {
        using Scripted.Page page = Scripted.Open(Body, Script);
        page.Host.AdvancePerCheck = TimeSpan.FromMilliseconds(20);
        Assert.Contains(
            "TimeoutError",
            page.Throws("for (let i = 0; ; i++) { $('box').style.left = i % 9 + 'px'; document.elementsFromPoint(10, 310); }")
        );
    }
}
