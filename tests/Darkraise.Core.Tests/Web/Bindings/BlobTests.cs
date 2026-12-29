using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;
using Darkraise.Web.Bindings;

namespace Darkraise.Tests.Web.Bindings;

// Blob, File, FileReader and object URLs. Each answer is Chrome 150's unless a comment says otherwise.
[Trait("Category", "Webview")]
public sealed class BlobTests
{
    private const string Svg =
        "['<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"7\" height=\"9\"/>'], {type: 'image/svg+xml'}";

    // What an expression, or the promise it gives, comes to.
    private static string Answer(Scripted.Page page, string source)
    {
        page.Eval(
            $"void (async () => {{ window.out = 'pending'; try {{ out = String(await ({source})); }} catch (e) {{ out = `!${{e.name}}: ${{e.message}}`; }} }})()"
        );
        page.View.Dom!.Engine.RunMicrotasks();
        page.Settle();
        return page.Eval("out");
    }

    [Theory]
    [InlineData(
        "(b=>[b.size,b.type,b+''].join('|'))(new Blob(['a','é','😀',1,null,{}],{type:'Text/PLAIN;charset=UTF-8'}))",
        "27|text/plain;charset=utf-8|[object Blob]"
    )]
    [InlineData("new Blob(['a\\ud800b']).text().then(t=>escape(t))", "a%uFFFDb")]
    [InlineData(
        "[new Blob().size,new Blob([],{type:'té'}).type,new Blob(undefined).size,new Blob([],{type:null}).type,new Blob([],null).size].join('|')",
        "0||0|null|0"
    )]
    [InlineData(
        "new Blob('abc')",
        "!TypeError: Failed to construct 'Blob': The provided value cannot be converted to a sequence."
    )]
    [InlineData(
        "new Blob(null)",
        "!TypeError: Failed to construct 'Blob': The provided value cannot be converted to a sequence."
    )]
    [InlineData("new Blob({})", "!TypeError: Failed to construct 'Blob': The object must have a callable @@iterator property.")]
    [InlineData("new Blob([],5)", "!TypeError: Failed to construct 'Blob': The provided value is not of type 'BlobPropertyBag'.")]
    [InlineData(
        "new Blob([],{endings:'x'})",
        "!TypeError: Failed to construct 'Blob': Failed to read the 'endings' property from 'BlobPropertyBag': The provided value 'x' is not a valid enum value of type EndingType."
    )]
    [InlineData("new Blob(new Set(['a','b'])).size", "2")]
    [InlineData("new Blob([['a','b']]).text()", "a,b")]
    [InlineData(
        "(b=>[b.slice(1,3),b.slice(-2),b.slice(3,1),b.slice(),b.slice(1),b.slice(0,-1),b.slice(9),b.slice(NaN,2.9),b.slice(1,2,'Text/X'),b.slice(undefined,undefined)].map(x=>x.size+x.type).join('|'))(new Blob(['abcdef'],{type:'a/b'}))",
        "2|2|0|6|5|5|0|3|1text/x|6"
    )]
    [InlineData("new Blob(['abcdef']).slice(-4,-1).text()", "cde")]
    [InlineData("new Blob(['abcdef']).slice(0.5,2.5).text()", "ab")]
    [InlineData("new Blob([new Blob(['ab']),'c',new Blob(['def']).slice(1)]).text()", "abcef")]
    [InlineData("new Blob(['\\ufeffx']).text().then(escape)", "x")]
    [InlineData("[Blob.length,File.length,FileReader.length,FormData.length,Blob.prototype.slice.length].join('|')", "0|2|0|0|0")]
    [InlineData("new File(['x'])", "!TypeError: Failed to construct 'File': 2 arguments required, but only 1 present.")]
    [InlineData(
        "(f=>[f.name,f.size,f.type,f.lastModified,f instanceof Blob,f+'',f.webkitRelativePath].join('|'))(new File(['xy'],'a/b.txt',{type:'T/P',lastModified:12.9}))",
        "a/b.txt|2|t/p|12|true|[object File]|"
    )]
    [InlineData("Math.abs(new File([],'n').lastModified-Date.now())<100000", "true")]
    [InlineData("new File([],'n',{lastModified:'x'}).lastModified", "0")]
    [InlineData(
        "new File('ab','n')",
        "!TypeError: Failed to construct 'File': The provided value cannot be converted to a sequence."
    )]
    [InlineData("new File([],'\\ud800').name.charCodeAt(0)", "65533")]
    [InlineData("Blob.prototype.size", "!TypeError: Illegal invocation")]
    [InlineData("Blob.prototype.slice.call({})", "!TypeError: Illegal invocation")]
    // Chrome has these three too: they need typed arrays and streams, which the engine has not.
    [InlineData("['arrayBuffer','stream','bytes'].filter(n=>n in Blob.prototype).length", "0")]
    public void A_blob_answers_as_in_Chrome(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, Answer(page, source));
    }

    [Theory]
    [InlineData("readAsText(new Blob(['a','é']))", "a%E9")]
    [InlineData("readAsText(new Blob(['é']),'latin1')", "%C3%A9")]
    [InlineData("readAsText(new Blob(['€']),'windows-1252')", "%E2%u201A%AC")]
    [InlineData("readAsText(new Blob(['ab']),'utf-16le')", "%u6261")]
    [InlineData("readAsText(new Blob(['é']),'nonsense')", "%E9")]
    [InlineData("readAsText(new Blob(['é'],{type:'text/plain;charset=latin1'}))", "%E9")]
    [InlineData("readAsText(new Blob(['\\ufeffé']))", "%E9")]
    [InlineData("readAsBinaryString(new Blob(['é']))", "%C3%A9")]
    [InlineData(
        "readAsDataURL(new Blob(['a?>b'],{type:'text/plain;charset=utf-8'}))",
        "data%3Atext/plain%3Bcharset%3Dutf-8%3Bbase64%2CYT8+Yg%3D%3D"
    )]
    [InlineData("readAsDataURL(new Blob(['ab']))", "data%3Aapplication/octet-stream%3Bbase64%2CYWI%3D")]
    [InlineData("readAsDataURL(new Blob([]))", "data%3Aapplication/octet-stream%3Bbase64%2C")]
    public void A_reader_gives_the_text_of_a_blob(string read, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            expected,
            Answer(page, $"new Promise(ok=>{{const r=new FileReader;r.onload=()=>ok(escape(r.result));r.{read}}})")
        );
    }

    private const string Listen =
        "const l=[],r=new FileReader;for(const t of ['loadstart','progress','load','loadend','abort','error'])r.addEventListener(t,e=>l.push(t+r.readyState+(r.result===null?'n':'s')+e.loaded+'/'+e.total+e.lengthComputable+e.constructor.name+e.bubbles+e.cancelable+e.isTrusted));";

    [Theory]
    [InlineData(
        Listen + "r.readAsText(new Blob(['héy']));l.push('now'+r.readyState+r.result)",
        "now1null loadstart1n0/4trueProgressEventfalsefalsetrue progress1n4/4trueProgressEventfalsefalsetrue load2s4/4trueProgressEventfalsefalsetrue loadend2s4/4trueProgressEventfalsefalsetrue"
    )]
    [InlineData(
        "const l=[],r=new FileReader;for(const t of ['loadstart','progress','load','loadend'])r.addEventListener(t,e=>l.push(t+r.readyState+e.loaded+'/'+e.total));r.readAsText(new Blob([]))",
        "loadstart10/0 load20/0 loadend20/0"
    )]
    [InlineData(
        "const l=[],r=new FileReader;r.onabort=e=>l.push('abort'+r.readyState+e.loaded+'/'+e.total);r.onloadend=e=>l.push('end'+r.readyState);r.onload=()=>l.push('load');r.onloadstart=()=>l.push('start');r.abort();l.push(r.readyState);r.readAsText(new Blob(['a']));r.abort();l.push(r.readyState,r.result,r.error+'')",
        "0 abort20/0 end2 2  AbortError: An ongoing operation was aborted, typically with a call to abort()."
    )]
    [InlineData(
        "const l=[],r=new FileReader;let n=0;r.onload=()=>{l.push('load'+r.result);if(!n++)r.readAsText(new Blob(['2']))};r.onloadend=()=>{l.push('end'+r.result)};r.readAsText(new Blob(['1']))",
        "load1 endnull load2 end2"
    )]
    [InlineData(
        "const l=[],r=new FileReader;r.onabort=()=>{l.push('abort');r.readAsText(new Blob(['2']))};r.onload=()=>l.push('load'+r.result);r.onloadend=()=>{l.push('end'+r.readyState)};r.readAsText(new Blob(['1']));r.abort()",
        "abort end1 load2 end2"
    )]
    public void A_reader_tells_of_its_read_in_order(string script, string expected)
    {
        using Scripted.Page page = Scripted.Open("", script);
        page.Settle();
        Assert.Equal(expected, page.Eval("l.join(' ')"));
    }

    [Fact]
    public void A_reader_refuses_what_it_cannot_read()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "InvalidStateError: Failed to execute 'readAsText' on 'FileReader': The object is already busy reading Blobs.",
            page.Throws("(r => { r.readAsText(new Blob(['a'])); r.readAsText(new Blob(['a'])); })(new FileReader)")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'readAsText' on 'FileReader': 1 argument required, but only 0 present.",
            page.Throws("new FileReader().readAsText()")
        );
        Assert.Equal(
            "TypeError: Failed to execute 'readAsText' on 'FileReader': parameter 1 is not of type 'Blob'.",
            page.Throws("new FileReader().readAsText('x')")
        );
        Assert.Equal(
            "0|1|2|0|||",
            page.Eval(
                "[FileReader.EMPTY,FileReader.LOADING,FileReader.DONE,new FileReader().readyState,new FileReader().result,new FileReader().error,new FileReader().onload].join('|')"
            )
        );
    }

    [Theory]
    [InlineData(
        "URL.createObjectURL(new Blob).replace(/[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}/,'UUID')",
        "blob:null/UUID"
    )]
    [InlineData(
        "URL.createObjectURL('x')",
        "!TypeError: Failed to execute 'createObjectURL' on 'URL': Overload resolution failed."
    )]
    [InlineData(
        "URL.createObjectURL()",
        "!TypeError: Failed to execute 'createObjectURL' on 'URL': 1 argument required, but only 0 present."
    )]
    [InlineData("URL.revokeObjectURL('nonsense')", "undefined")]
    [InlineData(
        "(u=>[u.protocol,u.origin,u.pathname.length,u.host].join('|'))(new URL(URL.createObjectURL(new Blob)))",
        "blob:|null|41|"
    )]
    [InlineData(
        "(a=>{a.href=URL.createObjectURL(new Blob);return a.href.slice(0,10)+a.protocol+a.origin})(document.createElement('a'))",
        "blob:null/blob:null"
    )]
    public void An_object_url_is_an_address(string source, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, Answer(page, source));
    }

    [Theory]
    [InlineData(Svg, "", "load7x9")]
    [InlineData(Svg, "+'#frag'", "load7x9")]
    // Without its type an SVG is no image.
    [InlineData("['<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"7\" height=\"9\"/>']", "", "error")]
    public void An_object_url_is_an_images_source(string blob, string suffix, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, Answer(page, Loading($"i.src=URL.createObjectURL(new Blob({blob})){suffix}")));
    }

    private static string Loading(string script) =>
        $"new Promise(ok=>{{const i=window.i=new Image;i.onload=()=>ok('load'+i.naturalWidth+'x'+i.naturalHeight);i.onerror=()=>ok('error');{script}}})";

    [Theory]
    [InlineData("u.replace('blob', 'BLOB')", "load7x9")]
    [InlineData("'  ' + u + '\\n'", "load7x9")]
    [InlineData("u.slice(0, 8) + '\\n' + u.slice(8)", "load7x9")]
    [InlineData("u + '?q'", "error")]
    [InlineData("u.replace('null', 'NULL')", "error")]
    [InlineData("(URL.revokeObjectURL(u + '#x'), u)", "load7x9")]
    [InlineData("(URL.revokeObjectURL(u.replace('blob', 'BLOB')), u)", "error")]
    public void An_object_url_is_read_as_an_address(string address, string expected)
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(expected, Answer(page, Loading($"const u=URL.createObjectURL(new Blob({Svg}));i.src={address}")));
    }

    [Fact]
    public void An_object_urls_image_is_no_larger_than_any_other()
    {
        using Scripted.Page page = Scripted.Open("", limits: new WebLimits { MaxResourceBytes = 50 });
        Assert.Equal("error", Answer(page, Loading($"i.src=URL.createObjectURL(new Blob({Svg}))")));
        Assert.Contains(page.View.Report.Items, item => item.Message.Contains("larger than 50 bytes", StringComparison.Ordinal));
    }

    [Fact]
    public void A_revoked_object_url_names_nothing()
    {
        using Scripted.Page page = Scripted.Open("");
        Assert.Equal(
            "error",
            Answer(page, Loading($"const u=URL.createObjectURL(new Blob({Svg}));URL.revokeObjectURL(u);i.src=u"))
        );
        Assert.Contains(page.View.Report.Items, item => item.Message.Contains("it was revoked", StringComparison.Ordinal));
    }

    [Fact]
    public void An_image_whose_object_url_was_revoked_still_shows_when_it_comes_into_the_document()
    {
        using Scripted.Page page = Scripted.Open("<p>x</p>");
        Assert.Equal(
            "load7x9",
            Answer(
                page,
                Loading(
                    $"const u=URL.createObjectURL(new Blob({Svg}));i.src=u;i.addEventListener('load',()=>URL.revokeObjectURL(u))"
                )
            )
        );
        // Between frames nothing in the document names it, and a measure of the heap gives it back.
        page.Eval("document.body.style.color = 'red'");
        page.Advance(20);
        page.View.Dom!.Engine.Realm.Heap.LiveBytes();
        page.Eval("document.body.append(i)");
        page.Settle();
        Assert.Equal("7x9", page.Eval("i.naturalWidth + 'x' + i.naturalHeight"));
        Assert.Equal(7f, page.View.Layout!.BorderBox(WebInteraction.Element(page.View, "img"))!.Value.Width);
    }

    [Fact]
    public void A_page_holds_so_many_object_urls_and_no_more()
    {
        using Scripted.Page page = Scripted.Open("", "const b = new Blob(['x']); let last;");
        page.Eval($"(() => {{ for (let i = 0; i < {DomBindings.MaxObjectUrls}; i++) last = URL.createObjectURL(b); }})()");
        Assert.Equal(
            "QuotaExceededError: Failed to execute 'createObjectURL' on 'URL': The page holds too many object URLs.",
            page.Throws("URL.createObjectURL(b)")
        );
        Assert.Contains(page.ScriptIssues, item => item.Kind == PageIssueKind.Limit);
        Assert.Equal("blob:null/", page.Eval("(URL.revokeObjectURL(last), URL.createObjectURL(b).slice(0, 10))"));
    }

    [Fact]
    public void An_object_url_ends_with_its_page()
    {
        using Scripted.Page page = Scripted.Open("", "const u = URL.createObjectURL(new Blob(['x']));");
        string address = page.Eval("u");
        Assert.NotNull(page.View.Dom!.ObjectAt(address));
        page.View.LoadHtml("<!doctype html><p>next<script>1</script>", AppContext.BaseDirectory);
        page.Host.RunUntilIdle();
        Assert.Null(page.View.Dom!.ObjectAt(address));
    }

    private static WebLimits Megabytes(int live) => new() { Scripts = new ScriptLimits { MaxLiveBytes = live * 1024L * 1024 } };

    [Theory]
    [InlineData("held.push(new Blob([text]))")]
    [InlineData("URL.createObjectURL(new Blob([text]))")]
    [InlineData("(d => { d.append('f', new Blob([text])); held.push(d); })(new FormData)")]
    [InlineData("(r => { r.readAsDataURL(new Blob([text])); held.push(r); })(new FileReader)")]
    [InlineData(
        "(i => { const u = URL.createObjectURL(new Blob([text])); i.src = u; URL.revokeObjectURL(u); held.push(i); })(new Image)"
    )]
    public void The_bytes_a_page_holds_count_against_its_heap(string hold)
    {
        using Scripted.Page page = Scripted.Open(
            "",
            $"const held = [], text = 'x'.repeat(1 << 20); let n = 0; setInterval(() => {{ n++; {hold}; }}, 0);",
            limits: Megabytes(16)
        );
        for (int i = 0; i < 60 && page.View.Dom!.Engine.StoppedBy is null; i++)
            page.Advance(5);
        Assert.Contains("hold more than 16 MiB", page.View.Dom!.Engine.StoppedBy!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Slices_and_files_share_the_bytes_of_their_blob()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "const b = new Blob(['x'.repeat(1 << 20)]), held = [];",
            limits: Megabytes(16)
        );
        long before = page.View.Dom!.Engine.Realm.Heap.LiveBytes();
        page.Eval("(() => { for (let i = 0; i < 100; i++) held.push(b.slice(i), new Blob([b]), new File([b], 'n')); })()");
        Assert.True(page.View.Dom!.Engine.Realm.Heap.LiveBytes() - before < 100_000);
    }

    [Fact]
    public void A_blob_let_go_is_no_longer_counted()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            "const text = 'x'.repeat(1 << 20); let n = 0; setInterval(() => { n++; const i = new Image, u = URL.createObjectURL(new Blob([text])); i.src = u; URL.revokeObjectURL(u); document.body.style.color = n % 2 ? 'red' : 'blue'; }, 0);",
            limits: Megabytes(16)
        );
        for (int i = 0; i < 60; i++)
        {
            page.Advance(5);
            page.Host.RunUntilIdle();
        }
        Assert.Null(page.View.Dom!.Engine.StoppedBy);
        Assert.True(int.Parse(page.Eval("n"), System.Globalization.CultureInfo.InvariantCulture) > 40);
    }

    [Fact]
    public void One_large_blob_many_times_over_is_counted_before_it_is_copied()
    {
        using Scripted.Page page = Scripted.Open("", "const b = new Blob(['x'.repeat(1 << 20)]);");
        Assert.StartsWith(
            "RangeError: The script allocated more than",
            page.Throws("new Blob(Array(100000).fill(b))"),
            StringComparison.Ordinal
        );
    }
}
