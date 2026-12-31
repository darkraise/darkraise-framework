using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// Scripts, style sheets and images that scripts put into the page. Chrome logs the same.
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

    [Theory]
    [InlineData("s.text = 'log(1, document.currentScript === s)'; document.body.append(s); log(2)", "1 true|2")]
    [InlineData("document.body.append(s); s.append('log(1)'); s.append('log(2)')", "1")]
    [InlineData("s.type = 'text/plain'; s.text = 'log(1)'; document.body.append(s); s.type = ''; s.append(';log(2)')", "1|2")]
    [InlineData(
        "s.text = 'log(1)'; const c = s.cloneNode(true); document.body.append(s, c); document.body.append(s.cloneNode(true))",
        "1|1"
    )]
    [InlineData("s.text = 'log(1)'; make('div').append(s); log(s.async, (s.async = false, s.async)); s.remove()", "true false")]
    [InlineData("const d = make('div', { innerHTML: '<script>log(1)<\\/script>' }); document.body.append(d); log(2)", "2")]
    [InlineData("s.text = 'throw new Error(1)'; document.body.append(s); log(2)", "2")]
    [InlineData("Promise.resolve().then(() => log(3)); s.text = 'log(1)'; document.body.append(s); log(2)", "1|2|3")]
    public void A_script_a_script_made_runs_once_it_is_in_the_document(string script, string expected)
    {
        using var folder = new TempFolder();
        using Scripted.Page page = Open(folder, "", "const s = make('script'); " + script);
        Assert.Equal(expected, string.Join("|", page.Log));
    }

    [Fact]
    public void Script_files_a_script_puts_in_run_in_order_before_the_windows_load()
    {
        using var folder = new TempFolder();
        folder.Write("a.js", "log('a runs', document.currentScript.id)");
        folder.Write("b.js", "log('b runs'); document.body.append(make('script', { src: 'gone too.js' }))");
        using Scripted.Page page = Open(
            folder,
            "",
            "onload = () => log('window');"
                + "for (const src of ['a.js', 'gone.js', 'b.js', '']) document.body.append(told(make('script', { id: 'x', src }), src));"
                + "document.body.append(make('script', { type: 'module', src: 'm.mjs' })); log('first')"
        );
        page.Settle();
        Assert.Equal(["first", " error", "a runs x", "a.js load", "gone.js error", "b runs", "b.js load", "window"], page.Log);
        Assert.Equal(
            [
                "Script  not loaded: The reference is empty.",
                "Module m.mjs not loaded: a page opened from a file runs only the modules written in it.",
                "Script gone.js not loaded: The file does not exist.",
                "Script gone too.js not loaded: The file does not exist.",
            ],
            page.View.Report.Items.Select(item => item.Message)
        );
        Assert.All(page.View.Report.Items, item => Assert.Equal(1, item.Count));
    }

    [Fact]
    public void Scripts_that_put_in_scripts_without_end_run_into_the_call_limit()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "var n = 0; function again() { n++; const s = document.createElement('script'); s.text = 'again()'; document.body.append(s); }"
        );
        page.View.Dom!.Engine.Evaluate("again()");
        Assert.InRange(int.Parse(page.Eval("n"), System.Globalization.CultureInfo.InvariantCulture), 10, 1000);
        Assert.Contains(page.ScriptIssues, item => item.Message.StartsWith("RangeError", StringComparison.Ordinal));
    }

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
    public void A_preloaded_sheet_styles_the_page_once_its_link_is_a_stylesheets()
    {
        using TempFolder folder = Sheets();
        using Scripted.Page page = Open(
            folder,
            "<link rel=preload as=style href=dark.css onload=\"log(this.rel); this.rel = 'stylesheet'\"><div id=h></div>",
            "log($('h').offsetHeight)"
        );
        page.Settle();
        Assert.Equal(["0", "preload", "stylesheet"], page.Log);
        Assert.Equal("60", page.Eval("$('h').offsetHeight"));
        Assert.Empty(page.View.Report.Items);
    }

    [Fact]
    public void Preload_links_tell_whether_their_files_can_be_read()
    {
        using TempFolder folder = Sheets();
        using Scripted.Page page = Open(
            folder,
            "",
            "const add = (name, m) => document.head.append(told(make('link', { rel: 'preload', ...m }), name));"
                + "for (const as of ['STYLE', 'script', 'image', 'font', 'fetch', 'track']) { add(as, { as, href: 'dark.css' }); add(as, { as, href: 'gone' }); }"
                + "add('no kind', { href: 'dark.css' }); add('odd', { as: 'odd', href: 'dark.css' }); add('type', { as: 'style', type: 'a/b', href: 'dark.css' });"
                + "add('media', { as: 'style', media: 'print', href: 'dark.css' }); add('empty', { as: 'style', href: '' })"
        );
        page.Settle();
        Assert.Equal(
            from kind in new[] { "STYLE", "fetch", "font", "image", "script", "track" }
            from told in new[] { "error", "load" }
            select $"{kind} {told}",
            page.Log.Order(StringComparer.Ordinal)
        );
        Assert.Equal("Stylesheet gone not loaded: The file does not exist.", Assert.Single(page.View.Report.Items).Message);
        Assert.Equal(
            "style  odd",
            page.Eval("(l => [l[0].as, l[13].as, l[13].getAttribute('as')].join(' '))(document.querySelectorAll('link'))")
        );
    }

    [Fact]
    public void Sheets_nothing_names_any_more_make_room_for_new_ones()
    {
        using TempFolder folder = Sheets();
        using Scripted.Page page = Open(folder, "<div id=d></div><div id=h></div>", "var n = 0;");
        for (int i = 0; i < 5; i++)
        {
            page.Eval(
                "$('d').innerHTML = Array.from({ length: 300 }, () => `<link rel=stylesheet href='light.css?${n++}'>`).join('')"
            );
            page.Settle();
        }
        page.Eval("$('d').innerHTML = '<link rel=stylesheet href=dark.css>'");
        page.Settle();
        Assert.Equal("60", page.Eval("$('h').offsetHeight"));
        Assert.Empty(page.View.Report.Items);
    }

    [Theory]
    [InlineData("i.src = one; i.src = two", "load 2")]
    [InlineData("i.src = one; i.src = one", "load 1")]
    [InlineData("i.src = one; i.src = 'gone.png'", "error")]
    [InlineData("i.src = one; i.src = ''", "error")]
    [InlineData("i.src = ''; i.src = one", "load 1")]
    [InlineData("i.src = one; i.removeAttribute('src')", "")]
    public void An_image_tells_only_of_its_last_source(string script, string expected)
    {
        using var folder = new TempFolder();
        using Scripted.Page page = Open(
            folder,
            "",
            "const gif = w => 'data:image/gif;base64,' + btoa('GIF89a' + String.fromCharCode(w, 0, 1, 0, 128, 0, 0, 0, 0, 0, 255, 255, 255, 44, 0, 0, 0, 0, w, 0, 1, 0, 0, 2, 2, 68, 1, 0, 59));"
                + "const one = gif(1), two = gif(2); for (const src of [one, two]) new Image().src = src;"
                + "const i = new Image(); i.onload = () => log('load', i.naturalWidth); i.onerror = () => log('error');"
        );
        page.Settle();
        page.Eval($"(() => {{ {script} }})()");
        page.Settle();
        Assert.Equal(expected, string.Join("|", page.Log));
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
