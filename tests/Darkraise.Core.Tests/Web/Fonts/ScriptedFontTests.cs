using Darkraise.Tests.Web.Bindings;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>CSS Font Loading. What the scripts print is what Chrome's printed.</summary>
[Trait("Category", "Webview")]
public sealed class ScriptedFontTests
{
    private const string Site = "https://site.test/dir/";

    private static readonly byte[] Narrow = TestFont.Of("abc ", 300).Bytes();
    private static readonly byte[] Wide = TestFont.Of("abc ", 900).Bytes();

    private const string Rules =
        "<style>@font-face{font-family:A B;src:url(a);font-weight:100 900;unicode-range:u+0-7f,U+4??}"
        + "@font-face{font-family:C;src:url(nope)}</style>";

    private static NetworkPage Open(string script, string body = "", string rules = Rules)
    {
        NetworkPage page = new FakeNetwork()
            .Give(Site + "a", "font/ttf", Narrow)
            .Give(Site + "b", "font/ttf", Wide)
            .OpenHtml($"<!doctype html>{rules}<body style='font:100px/1 monospace'>{body}<script>{script}</script>");
        page.Settle();
        return page;
    }

    private static string Value(string script)
    {
        using NetworkPage page = Open(
            $"const F = document.fonts, c = [...F][0]; try {{ console.log(String((() => {{ {script} }})())); }} catch (e) {{ console.log(`${{e.name}}: ${{e.message}}`); }}"
        );
        return page.Log[0];
    }

    [Theory]
    [InlineData(
        "return [c.family,c.weight,c.style,c.stretch,c.unicodeRange,c.display,c.status,c.sizeAdjust,c.ascentOverride,c.featureSettings,c.variant].join('|')",
        "A B|100 900|normal|normal|U+0-7F, U+400-4FF|auto|unloaded|100%|normal|normal|normal"
    )]
    [InlineData("return [F.size, F.add(c) === F, F.delete(c), c === [...F][0], F.status].join()", "2,true,false,true,loaded")]
    [InlineData(
        "const f = new FontFace('X Y','url(a.woff)',{weight:'bold',unicodeRange:'U+41-5A',stretch:'condensed',ascentOverride:'90%',sizeAdjust:'50%',style:'oblique 10deg'}); return [f.family,f.weight,f.unicodeRange,f.stretch,f.ascentOverride,f.sizeAdjust,f.style,f.status].join('|')",
        "\"X Y\"|bold|U+41-5A|condensed|90%|50%|oblique 10deg|unloaded"
    )]
    [InlineData("const f = new FontFace('X','url(a)',{weight:'foo'}); return f.status + f.weight", "errornormal")]
    [InlineData("return new FontFace('X','foo').status", "error")]
    [InlineData(
        "new FontFace('X','url(a)').weight = 'foo'",
        "SyntaxError: Failed to set the 'weight' property on 'FontFace': Failed to set 'foo' as a property value."
    )]
    [InlineData("return new FontFace('3a','url(a)').family + new FontFace('','url(a)').family", "\"3a\"\"\"")]
    [InlineData(
        "return [F.check('12px Nope'), F.check(\"12px 'A B'\"), F.check(\"12px 'A B'\", '\\u0666'), F.check('12px serif')].join()",
        "true,false,true,true"
    )]
    [InlineData("F.check('foo')", "SyntaxError: Failed to execute 'check' on 'FontFaceSet': Could not resolve 'foo' as a font.")]
    [InlineData(
        "F.check('inherit')",
        "SyntaxError: Failed to execute 'check' on 'FontFaceSet': Could not resolve 'inherit' as a font."
    )]
    [InlineData("return new FontFace('Z', new ArrayBuffer(8)).status", "error")]
    [InlineData("F.add(new FontFace('Z','url(a)')); F.clear(); return F.size", "2")]
    [InlineData(
        "const f = new FontFace('Z','local(nope nope)'), p = f.load(); return f.status + (p === f.loaded)",
        "loadingtrue"
    )]
    [InlineData("return new FontFaceSetLoadEvent('x', { fontfaces: [c] }).fontfaces.length", "1")]
    public void A_script_gets_what_Chrome_gives(string script, string expected) => Assert.Equal(expected, Value(script));

    [Fact]
    public void Loads_tell_how_they_end()
    {
        using NetworkPage page = Open(
            """
            const F = document.fonts, L = (...a) => console.log(...a);
            F.addEventListener('loading', e => L('loading', e.constructor.name, e.fontfaces.length, F.status));
            F.addEventListener('loadingdone', e => L('done', e.fontfaces.length, F.status));
            F.onloadingerror = e => L('error', e.fontfaces.length);
            F.load('foo').catch(e => L(e.name, e.message));
            F.load('12px Nope').then(a => L('nope', a.length));
            F.load('12px C').then(a => L('C ok'), e => L('C', e.name, e.message));
            F.load("12px 'A B'").then(a => L('A', a.length, a[0].status, a[0] === [...F][0]));
            F.ready.then(s => L('ready', s === F, F.status));
            L(F.status);
            """
        );
        Assert.Equal(
            [
                "loading",
                "SyntaxError Could not resolve 'foo' as a font.",
                "nope 0",
                "loading FontFaceSetLoadEvent 0 loading",
                "C NetworkError A network error occurred.",
                "A 1 loaded true",
                "done 1 loaded",
                "error 1",
                "ready true loaded",
            ],
            page.Log
        );
    }

    [Fact]
    public void Wrong_sources_reject()
    {
        using NetworkPage page = Open(
            """
            for (const [s, d] of [['foo'], ['url(a)', { weight: 'foo' }], [new ArrayBuffer(8)]]) {
                const f = new FontFace('X', s, d);
                f.loaded.catch(e => console.log(f.status, e.name, e.message));
            }
            """
        );
        Assert.Equal(
            [
                "error SyntaxError The source provided ('foo') could not be parsed as a value list.",
                "error SyntaxError Failed to set 'foo' as a property value.",
                "error SyntaxError Invalid font data in ArrayBuffer.",
            ],
            page.Log
        );
    }

    [Fact]
    public void A_scripts_face_is_used_while_it_is_in_the_set()
    {
        using NetworkPage page = Open(
            """
            const w = () => s.getBoundingClientRect().width;
            (async () => {
                const host = w(), f = new FontFace('Q', 'url(b)');
                await f.load();
                s.style.fontFamily = 'Q, monospace';
                const r = [w() === host];
                document.fonts.add(f); r.push(w());
                f.family = 'QQ'; r.push(w() === host);
                f.family = 'Q'; r.push(w());
                document.fonts.delete(f); r.push(w() === host);
                const two = new FontFace('D', await (await fetch('a')).arrayBuffer());
                document.fonts.add(two); r.push(two.status);
                s.style.fontFamily = 'D'; r.push(w());
                console.log(r.join());
            })();
            """,
            "<span id=s>a</span>",
            "<style>@font-face{font-family:D;src:url(b)}</style>"
        );
        Assert.Equal(["true,90,true,90,true,loaded,30"], page.Log);
    }

    [Fact]
    public void Ready_waits_for_the_fonts_of_the_first_layout()
    {
        using NetworkPage page = Open(
            "document.fonts.ready.then(() => console.log(s.getBoundingClientRect().width)); addEventListener('load', () => console.log('load'))",
            "<span id=s style=\"font-family:'A B'\">a</span>"
        );
        Assert.Equal(["load", "30"], page.Log);
    }

    [Fact]
    public void The_bytes_of_fonts_count_to_the_memory_of_the_page()
    {
        using NetworkPage page = Open("", "<span id=s style=\"font-family:'A B'\">a</span>");
        Assert.True(page.View.Dom!.Page.Fonts.HeldBytes >= Narrow.Length);
    }

    // A page changes its styles once its fonts are there.
    [Fact]
    public void A_page_without_its_fonts_hears_that_they_failed()
    {
        FakeNetwork network = new FakeNetwork().Give(Site + "a", "font/ttf", Narrow);
        network.Html(
            Site + "page.html",
            "<!doctype html><p id=s>a</p><script>new FontFace('X', 'url(a)').load().then(() => console.log('ok'), e => console.log(e.name));</script>"
        );
        using NetworkPage page = network.Page(fonts: false);
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        Assert.Equal(["NetworkError"], page.Log);
    }

    // What a script gives is otherwise read at once.
    [Fact]
    public void A_page_without_its_fonts_does_not_read_the_ones_a_script_makes()
    {
        FakeNetwork network = new FakeNetwork();
        string bytes = string.Join(',', Narrow);
        network.Html(
            Site + "page.html",
            $"<!doctype html><script>const f = new FontFace('X', new Uint8Array([{bytes}])); console.log(f.status); f.loaded.catch(e => console.log(e.name));</script>"
        );
        using NetworkPage page = network.Page(fonts: false);
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        Assert.DoesNotContain("loaded", page.Log);
        Assert.Equal("SyntaxError", page.Log[^1]);
        Assert.Equal(0, page.View.Dom!.Page.Fonts.HeldBytes);
    }

    [Fact]
    public void A_page_without_its_fonts_comes_to_rest_when_a_script_adds_one()
    {
        FakeNetwork network = new FakeNetwork();
        network.Html(
            Site + "page.html",
            "<!doctype html><p>a</p><script>document.fonts.add(new FontFace('X', 'url(a)'))</script>"
        );
        using NetworkPage page = network.Page(fonts: false);
        page.Load(new WebNavigation { Address = Site + "page.html" });
        page.Settle();
        page.View.Update();
        Assert.Null(page.View.Update());
        Assert.Null(page.View.NextWake);
    }

    [Fact]
    public void A_face_that_is_renamed_without_end_is_shown_under_its_last_name()
    {
        using NetworkPage page = Open(
            "const f = new FontFace('X', 'url(b)'); f.load().then(() => { document.fonts.add(f);"
                + " for (let i = 0; i < 5000; i++) f.family = 'N' + i; f.family = 'Last'; })",
            "<span id=s style='font-family:Last'>ab</span>"
        );
        page.Settle();
        Assert.Equal("180", page.Eval("s.getBoundingClientRect().width"));
    }
}
