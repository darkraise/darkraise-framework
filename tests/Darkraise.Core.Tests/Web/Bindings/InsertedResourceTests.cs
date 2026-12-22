using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Style sheets and images that scripts put into the page. Chrome logs the same.
[Trait("Category", "Webview")]
public sealed class InsertedResourceTests
{
    private const string Setup = """
        var $ = id => document.getElementById(id), log = (...a) => console.log(a.join(' '));
        function make(name, members) { return Object.assign(document.createElement(name), members); }
        function told(e, name) { e.onload = () => log(name, 'load'); e.onerror = () => log(name, 'error'); return e; }
        """;

    private static Scripted.Page Open(TempFolder folder, string body, string script) =>
        Scripted.OpenHtml(
            $"<!doctype html><body>{body}<script>{Setup}</script><script>{script}</script></body>",
            folder: folder.Path
        );

    private static TempFolder Sheets()
    {
        var folder = new TempFolder();
        folder.Write("light.css", "#h { height: 30px }");
        folder.Write("dark.css", "#h { height: 60px }");
        return folder;
    }

    [Theory]
    [InlineData("t.href = 'dark.css'", "30", "60")]
    [InlineData("t.setAttribute('href', 'dark.css')", "30", "60")]
    [InlineData("$('d').append(make('link', { rel: 'stylesheet', href: 'dark.css' }))", "30", "60")]
    [InlineData("$('d').innerHTML = '<link rel=stylesheet href=dark.css>'", "30", "60")]
    [InlineData("t.disabled = true", "0", "0")]
    [InlineData("t.media = 'print'", "0", "0")]
    [InlineData("t.disabled = true; $('h').offsetHeight; t.disabled = false", "30", "30")]
    [InlineData("document.head.append(make('style', { textContent: '#h { height: 9px }', media: 'print' }))", "30", "30")]
    [InlineData("s.append('#h { height: 9px }'); $('h').offsetHeight; s.disabled = true", "30", "30")]
    [InlineData("s.append('#h { height: 9px }'); s.disabled = true; s.disabled = false", "9", "9")]
    public void A_sheet_a_script_changes_styles_the_page(string script, string now, string then)
    {
        using TempFolder folder = Sheets();
        using Scripted.Page page = Open(
            folder,
            "<link id=t rel=stylesheet href=light.css><style id=s></style><div id=h></div><div id=d></div>",
            "var t = $('t'), s = $('s');"
        );
        page.Settle();
        page.Eval($"(() => {{ {script} }})()");
        // The old sheet holds until the new one is read.
        Assert.Equal(now, page.Eval("$('h').offsetHeight"));
        page.Settle();
        Assert.Equal(then, page.Eval("$('h').offsetHeight"));
        Assert.Empty(page.View.Report.Items);
    }

    [Fact]
    public void Links_tell_scripts_of_their_sheets_before_the_windows_load()
    {
        using TempFolder folder = Sheets();
        using Scripted.Page page = Open(
            folder,
            "<link id=t rel=stylesheet href=light.css onload=\"log('light load')\">",
            "onload = () => log('window');"
                + "const add = m => document.head.append(told(make('link', { rel: 'stylesheet', ...m }), m.href));"
                + "add({ href: 'dark.css' }); add({ href: 'gone.css' }); add({ href: 'light.css', media: 'print' })"
        );
        page.Settle();
        Assert.Equal("window", page.Log[^1]);
        Assert.Equal(
            ["dark.css load", "gone.css error", "light load", "light.css load"],
            page.Log.SkipLast(1).Order(StringComparer.Ordinal)
        );
        PageReportItem row = Assert.Single(page.View.Report.Items);
        Assert.Equal("Stylesheet gone.css not loaded: The file does not exist.", row.Message);
        Assert.Equal("rel stylesheet", page.Eval("'rel ' + $('t').rel"));
        Assert.Equal("light.css", page.Eval("$('t').href"));
    }

    [Fact]
    public void An_empty_source_fails_an_image()
    {
        using var folder = new TempFolder();
        using Scripted.Page page = Scripted.OpenHtml(
            "<img src='' onerror=\"console.log('markup')\"><img onerror=\"console.log('none')\">"
                + "<input type=image src='' onerror=\"console.log('input')\">"
                + "<script>const i = new Image(); i.onerror = () => console.log('made', i.complete); i.src = '';</script>"
        );
        page.Settle();
        Assert.Equal(["input", "made true", "markup"], page.Log.Order(StringComparer.Ordinal));
    }
}
