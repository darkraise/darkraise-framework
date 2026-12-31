using Darkraise.Scripting;
using Darkraise.Web;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Page;

// Script modules of a page: what their names stand for, how their files are asked for, when they run and what tells of
// one that is missing.
[Trait("Category", "Webview")]
public sealed class WebPageModuleTests
{
    private const string Site = "https://site.test/";

    private const string Tell =
        "<script>var tell = (what) => console.log(what + ' ' + document.readyState);"
        + "document.addEventListener('DOMContentLoaded', () => tell('content')); addEventListener('load', () => tell('load'));"
        + "addEventListener('error', (e) => { if (e.message) console.log('! ' + e.message); });</script>";

    // Each file is a path of the site, or a whole address, and its text.
    private static FakeNetwork Network(string html, params (string File, string Text)[] files)
    {
        FakeNetwork network = new FakeNetwork().Html(Site + "app/page", Tell + html);
        foreach ((string file, string text) in files)
            network.Give(
                At(file),
                file.EndsWith(".json", StringComparison.Ordinal) ? "application/json" : "text/javascript",
                text
            );
        return network;
    }

    private static string At(string file) => file.StartsWith("https:", StringComparison.Ordinal) ? file : Site + file;

    private static void Begin(NetworkPage page)
    {
        page.View.LoadAsync(new WebNavigation { Address = Site + "app/page" });
        page.Settle();
    }

    private static NetworkPage Run(FakeNetwork network)
    {
        NetworkPage page = network.Page();
        Begin(page);
        return page;
    }

    private static void Arrive(FakeNetwork network, NetworkPage page, string file)
    {
        network.LetGo(At(file));
        page.Settle();
    }

    [Fact]
    public void A_module_loads_all_it_imports_each_file_once()
    {
        FakeNetwork network = Network(
            "<script type=module src=main.js onload=\"tell('onload')\"></script>"
                + "<script type=module>import { n, up } from './lib/a.js'; up(); tell('inline ' + n + ' ' + import.meta.url)</script>",
            (
                "app/main.js",
                "import { n, up } from './lib/a.js'; import * as b from './lib/b.js'; up();"
                    + "tell([n, b.from, b.a === up, import.meta.resolve('../y.js?q#h')].join())"
            ),
            ("app/lib/a.js", "export let n = 0; export const up = () => n++; import './b.js'; tell('a')"),
            ("app/lib/b.js", "export { up as a } from './a.js'; export const from = import.meta.url; tell('b')")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(
            [
                "b interactive",
                "a interactive",
                "1,https://site.test/app/lib/b.js,true,https://site.test/y.js?q#h interactive",
                "onload interactive",
                "inline 2 https://site.test/app/page interactive",
                "content interactive",
                "load complete",
            ],
            page.Log
        );
        Assert.Equal(
            ["app/page", "app/main.js", "app/lib/a.js", "app/lib/b.js"],
            network.Asked.Select(address => address[Site.Length..])
        );
        Assert.Empty(page.Issues);
        Assert.True(page.View.IsComplete);
    }

    [Fact]
    public void Modules_run_in_order_with_deferred_scripts_and_async_ones_when_they_are_there()
    {
        FakeNetwork network = Network(
            "<script type=module src=slow.js></script><script defer src=d.js></script><script type=module>tell('inline')</script>"
                + "<script type=module async src=a.js></script><script type=module async>import './b.js'; tell('async inline')</script>"
                + "<script>tell('classic')</script>",
            ("app/slow.js", "tell('slow')"),
            ("app/d.js", "tell('deferred')"),
            ("app/a.js", "tell('async')"),
            ("app/b.js", "")
        );
        foreach (string file in new[] { "app/slow.js", "app/a.js", "app/b.js" })
            network.Hold(At(file));
        using NetworkPage page = Run(network);
        Assert.Equal(["classic loading"], page.Log);
        Arrive(network, page, "app/b.js");
        Arrive(network, page, "app/slow.js");
        Assert.Equal(
            [
                "classic loading",
                "async inline interactive",
                "slow interactive",
                "deferred interactive",
                "inline interactive",
                "content interactive",
            ],
            page.Log
        );
        Assert.False(page.View.IsComplete);
        page.Log.Clear();
        Arrive(network, page, "app/a.js");
        Assert.Equal(["async interactive", "load complete"], page.Log);
    }

    [Theory]
    [InlineData("./gone.js", 404, "text/javascript", "The server answered 404.")]
    [InlineData("./gone.js", 200, "text/html", "The server says that it is text/html, not a script.")]
    [InlineData("./gone.js", 200, null, "The server does not say that it is a script.")]
    [InlineData("./gone.js", 200, "application/json", "The server says that it is application/json, not a script.")]
    public void A_module_missing_in_the_middle_is_named_and_its_element_told(string name, int status, string? type, string reason)
    {
        FakeNetwork network = Network(
            "<script type=module src=main.js onerror=\"tell('missing')\" onload=\"tell('never')\"></script>"
                + "<script type=module>tell('next')</script>",
            ("app/main.js", "import './middle.js'; import './other.js'; tell('never')"),
            ("app/middle.js", $"tell('never'); import '{name}'"),
            ("app/other.js", "tell('never')")
        );
        network.Give(Site + "app/gone.js", type, "tell('never')", status);
        using NetworkPage page = Run(network);
        Assert.Equal(["missing interactive", "next interactive", "content interactive", "load complete"], page.Log);
        Assert.Equal(
            (PageIssueKind.Network, $"Module https://site.test/app/gone.js not loaded: {reason}", "middle.js"),
            Assert.Single(page.View.Report.Items.Select(item => (item.Kind, item.Message, item.Location)))
        );
    }

    [Fact]
    public void Another_origin_has_to_agree_and_its_cookies_stay_unless_the_element_asks_for_them()
    {
        FakeNetwork network = Network(
            "<script type=module src=https://cdn.test/a.js></script>"
                + "<script type=module crossorigin=use-credentials referrerpolicy=no-referrer src=https://cdn.test/c.js></script>"
                + "<script src=https://cdn.test/a.js></script>",
            ("https://cdn.test/a.js", "import './b.js'"),
            ("https://cdn.test/b.js", ""),
            ("https://cdn.test/c.js", "import './d.js'; import 'https://site.test/e.js'"),
            ("https://cdn.test/d.js", ""),
            ("e.js", "")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(
            [
                "https://cdn.test/a.js Cors SameOrigin https://site.test/app/page",
                "https://cdn.test/a.js NoCors Include https://site.test/app/page",
                "https://cdn.test/b.js Cors SameOrigin https://cdn.test/a.js",
                "https://cdn.test/c.js Cors Include ",
                "https://cdn.test/d.js Cors Include ",
                "https://site.test/e.js Cors Include ",
            ],
            network
                .Requests.Where(request => request.Destination == NetworkDestination.Script)
                .Select(request => $"{request.Address} {request.Mode} {request.Credentials} {request.Referrer}")
                .Order(StringComparer.Ordinal)
        );
    }

    [Fact]
    public void An_import_map_gives_names_their_addresses()
    {
        FakeNetwork network = Network(
            """
            <script type=importmap>{ "imports": { "one": "/m/one.js", "lib/": "/m/lib/", "lib/x.js": "/m/one.js", "./old.js": "/m/new.js",
              "gone": null, "bad": "bare", "dir/": "/m/file.js" },
              "scopes": { "/m/": { "one": "/m/two.js" }, "/m/lib/": { "one": "/m/three.js" } }, "integrity": {} }</script>
            <script type=module>
            import one from 'one'; import a from 'lib/a.js'; import x from 'lib/x.js'; import n from '/app/old.js';
            tell([one, a, x, n].join());
            for (const name of ['gone', 'bad', 'dir/x', 'lib/../../x.js', 'none'])
              try { await import(name) } catch (e) { console.log(e.name + ': ' + e.message) }
            </script>
            """,
            ("m/one.js", "export default 1"),
            ("m/two.js", "import three from './lib/b.js'; export default three + 2"),
            ("m/three.js", "export default 3"),
            ("m/lib/a.js", "import one from 'one'; export default 'a' + one"),
            ("m/lib/b.js", "export { default } from 'one'"),
            ("m/new.js", "export { default } from 'one'")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(
            [
                "1,a3,1,5 interactive",
                "TypeError: Failed to resolve module specifier 'gone'",
                "TypeError: Failed to resolve module specifier 'bad'",
                "TypeError: Failed to resolve module specifier 'dir/x'",
                "TypeError: Failed to resolve module specifier 'lib/../../x.js'",
                "TypeError: Failed to resolve module specifier 'none'",
            ],
            page.Log.Where(line => line is not ("content interactive" or "load complete"))
        );
        Assert.Equal(
            [
                "Import map: the rule for \"gone\" names no address, so importing it fails.",
                "Import map: the rule for \"bad\" names no address, so importing it fails.",
                "Import map: the address for \"dir/\" does not end with \"/\", so importing from it fails.",
            ],
            page.Issues.Select(issue => issue.Message)
        );
    }

    [Fact]
    public void A_later_import_map_adds_names_and_changes_none_that_was_imported()
    {
        FakeNetwork network = Network(
            """
            <script type=importmap>{ "imports": { "a": "/a.js" } }</script>
            <script type=module>import 'a';</script>
            <script>
            const map = (imports) => {
              const script = document.createElement('script'); script.type = 'importmap';
              script.textContent = JSON.stringify({ imports }); document.head.append(script);
            };
            import('b').catch((e) => { tell(e.message); map({ a: '/x.js', b: '/b.js', 'c/': '/c/' }); return import('b'); })
              .then(() => import('c/1.js')).then(() => import('a')).then((m) => tell('a is ' + m.default));
            </script>
            """,
            ("a.js", "export default 'a'"),
            ("b.js", "tell('b')"),
            ("c/1.js", "tell('c')")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(
            ["Failed to resolve module specifier 'b'", "b", "c", "a is a"],
            page.Log.Select(line => line[..line.LastIndexOf(' ')]).Where(line => line is not ("content" or "load"))
        );
        Assert.Equal(
            ["Import map: \"a\" was imported before, so its rule is left out."],
            page.Issues.Select(issue => issue.Message)
        );
    }

    [Theory]
    [InlineData("{", "SyntaxError: Failed to parse import map: invalid JSON")]
    [InlineData("[]", "TypeError: Failed to parse import map: not an object")]
    [InlineData("{\"imports\": 1}", "TypeError: Failed to parse import map: \"imports\" top-level key must be a JSON object")]
    [InlineData(
        "{\"scopes\": {\"/a/\": []}}",
        "TypeError: Failed to parse import map: the value of the \"/a/\" scope prefix must be a JSON object"
    )]
    public void An_import_map_that_is_none_is_an_error_of_the_window(string map, string message)
    {
        using NetworkPage page = Run(
            Network(
                $"<script type=importmap>{map}</script><script type=module>import './a.js'</script>",
                ("app/a.js", "tell('a')")
            )
        );
        Assert.Equal(["! Uncaught " + message, "a interactive", "content interactive", "load complete"], page.Log);
        Assert.Equal((PageIssueKind.Script, message), Assert.Single(page.Issues));
    }

    [Fact]
    public void An_import_map_in_a_file_is_not_read_and_its_element_told()
    {
        using NetworkPage page = Run(
            Network(
                "<script type=importmap src=map.json onerror=\"tell('no map')\"></script><script type=module>import 'x'</script>"
            )
        );
        Assert.Contains("no map interactive", page.Log);
        Assert.Contains(
            "! Uncaught TypeError: Failed to resolve module specifier \"x\". Relative references must start with either \"/\", \"./\", or \"../\".",
            page.Log
        );
    }

    [Fact]
    public void A_call_starts_from_the_file_or_the_page_that_makes_it()
    {
        FakeNetwork network = Network(
            """
            <base href=/base/><button id=b onclick="import('./h.js')">b</button>
            <script src=/far/classic.js></script><script src=https://cdn.test/other.js></script>
            <script>history.replaceState(null, '', '/moved/here'); import('./i.js'); setTimeout(() => import('./t.js'))</script>
            """,
            (
                "far/classic.js",
                "import('./f.js').then((m) => { tell('f ' + (m.default === 7)); return import('./f.js') }).then((m) => tell('again ' + m.default))"
            ),
            ("https://cdn.test/other.js", "import('./no.js').catch((e) => tell(e.message)); import('https://cdn.test/yes.js')"),
            ("far/f.js", "tell('once'); export default 7"),
            ("https://cdn.test/yes.js", "tell('yes')"),
            ("base/h.js", "tell('handler')"),
            ("base/i.js", "tell('inline')"),
            ("base/t.js", "tell('timer')")
        );
        using NetworkPage page = Run(network);
        page.Run("document.getElementById('b').click()");
        page.Settle();
        string[] told = [.. page.Log.Select(line => line[..line.LastIndexOf(' ')])];
        Assert.Equal(
            [
                "Failed to resolve module specifier './no.js'. The base URL is about:blank because import() is called from a CORS-cross-origin script.",
                "again 7",
                "content",
                "f true",
                "handler",
                "inline",
                "load",
                "once",
                "timer",
                "yes",
            ],
            told.Order(StringComparer.Ordinal)
        );
        Assert.Empty(page.Issues);
    }

    [Fact]
    public void Scripts_that_a_script_puts_in_may_be_modules()
    {
        FakeNetwork network = Network(
            """
            <script>
            const put = (values, text) => {
              const script = Object.assign(document.createElement('script'), { type: 'module' }, values);
              script.onload = () => tell('loaded ' + values.src); script.onerror = () => tell('error ' + (values.src ?? 'inline'));
              script.append(text ?? ''); document.head.append(script);
            };
            put({ src: 'slow.js', async: false }); put({ src: 'b.js', async: false }); put({ src: 'c.js' }); put({ src: 'gone.js' });
            put({ src: '' }); put({}, "import './gone.js'"); put({}, "import './b.js'; tell('text ' + typeof this + document.currentScript)");
            put({ src: URL.createObjectURL(new Blob(["tell('blob')"], { type: 'text/javascript' })), id: 'x' });
            put({ src: "data:text/javascript,import 'https://site.test/app/b.js'; tell('data')" }); put({ src: 'data:text/plain,1' });
            </script>
            """,
            ("app/slow.js", "tell('slow')"),
            ("app/b.js", "tell('b')"),
            ("app/c.js", "tell('c')")
        );
        network.Hold(Site + "app/slow.js");
        using NetworkPage page = Run(network);
        string Told() =>
            string.Join(
                '|',
                page.Log.Select(line => line[..line.LastIndexOf(' ')].Split("blob:")[0]).Order(StringComparer.Ordinal)
            );
        Assert.Equal(
            "b|blob|c|content|data|error |error data:text/plain,1|error gone.js|error inline|loaded |loaded c.js|"
                + "loaded data:text/javascript,import 'https://site.test/app/b.js'; tell('data')|text undefinednull",
            Told()
        );
        page.Log.Clear();
        Arrive(network, page, "app/slow.js");
        Assert.Equal(["slow interactive", "loaded slow.js interactive", "loaded b.js interactive", "load complete"], page.Log);
        Assert.Equal(
            [
                "Module  not loaded: The reference is empty.",
                "Module https://site.test/app/gone.js not loaded: The server answered 404.",
                "Module data:text/plain,1 not loaded: The server says that it is text/plain, not a script.",
            ],
            page.Issues.Select(issue => issue.Message)
        );
    }

    [Fact]
    public void A_preloaded_module_is_there_before_it_is_needed_and_its_link_told()
    {
        FakeNetwork network = Network(
            """
            <link rel=modulepreload href=a.js onload="tell('a there')"><link rel=modulepreload href=gone.js onerror="tell('gone')">
            <link rel=modulepreload as=image href=a.js onerror="tell('no image')"><link rel=modulepreload as=json href=d.json onload="tell('json')">
            <script>
            const link = document.createElement('link'); link.rel = 'modulepreload'; link.crossOrigin = ''; link.href = 'b.js';
            link.onload = () => { tell('b there'); import('./b.js') }; document.head.append(link);
            tell([link.relList.supports('modulepreload'), link.relList.supports('x'), HTMLScriptElement.supports('importmap'), link.crossOrigin].join());
            </script><script type=module>import './a.js'; import d from './d.json' with { type: 'json' }; tell('main ' + d.n)</script>
            """,
            ("app/a.js", "import './c.js'; tell('a')"),
            ("app/b.js", "tell('b')"),
            ("app/c.js", ""),
            ("app/d.json", "{\"n\": 5}")
        );
        using NetworkPage page = Run(network);
        string[] told = [.. page.Log.Select(line => line[..line.LastIndexOf(' ')])];
        Assert.Equal("true,false,true,anonymous", told[0]);
        Assert.Equal(
            ["a", "a there", "b", "b there", "content", "gone", "json", "load", "main 5", "no image"],
            told[1..].Order(StringComparer.Ordinal)
        );
        Assert.True(Array.IndexOf(told, "b there") < Array.IndexOf(told, "b"));
        Assert.Equal(1, network.Asked.Count(address => address == Site + "app/a.js"));
        Assert.Single(page.Issues);
    }

    [Fact]
    public void Errors_inside_modules_are_the_windows_and_stand_in_their_files()
    {
        FakeNetwork network = Network(
            "<script type=module src=a.js onload=\"tell('ran')\"></script><script type=module src=b.js onload=\"tell('read')\"></script>"
                + "<script type=module>import { no } from './c.js'</script><script type=module>import d from './d.json' with { type: 'json' }</script>",
            ("app/a.js", "\nnull.x"),
            ("app/b.js", "import './bad.js'"),
            ("app/bad.js", "let = ;"),
            ("app/c.js", ""),
            ("app/d.json", "{]")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(["ran interactive", "read interactive"], page.Log.Where(line => line.StartsWith('r')));
        Assert.Equal(4, page.Log.Count(line => line.StartsWith("! Uncaught ", StringComparison.Ordinal)));
        Assert.Equal(
            ["a.js:2:6", "bad.js:1:1", "page:1:432", "d.json:1:1"],
            page.View.Report.Items.Select(item => item.Location)
        );
    }

    [Fact]
    public void Integrity_holds_for_the_file_named_and_nomodule_is_left_out()
    {
        FakeNetwork network = Network(
            "<script nomodule src=old.js></script><script nomodule>tell('never')</script>"
                + "<script type=module src=a.js integrity=sha256-1BVnvPfzqXAOoWxJn5WzD6L3S5gmUpqVXMwDdJ6cZrg= onerror=\"tell('other')\"></script>"
                + "<script type=module src=b.js integrity=sha256-47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU= onload=\"tell('same')\"></script>",
            ("app/a.js", "tell('never')"),
            ("app/b.js", "")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(["other interactive", "same interactive", "content interactive", "load complete"], page.Log);
        Assert.DoesNotContain(Site + "app/old.js", network.Asked);
        Assert.Equal(
            "Module https://site.test/app/a.js not loaded: It is not the file that the page expects: its integrity value differs.",
            Assert.Single(page.Issues).Message
        );
    }

    [Fact]
    public void An_import_map_says_what_hash_a_module_has()
    {
        const string Wrong = "sha256-1BVnvPfzqXAOoWxJn5WzD6L3S5gmUpqVXMwDdJ6cZrg=";
        const string Empty = "sha256-47DEQpj8HBSa+/TImW+5JCeuQeRkm5NMpJWZG3hSuFU=";
        FakeNetwork network = Network(
            $$"""
            <script type=importmap>{ "imports": { "c": "./c.js" }, "integrity": { "./a.js": "{{Wrong}}", "./b.js": "{{Empty}}", "/app/c.js": "{{Wrong}}",
              "./d.js": "{{Wrong}}", "./e.js": "{{Wrong}}", "bare": "{{Empty}}", "./f.js": 1 } }</script>
            <script type=importmap>{ "integrity": { "./a.js": "{{Empty}}", "./g.js": "{{Wrong}}" } }</script>
            <script type=module src=a.js onerror="tell('a refused')"></script>
            <script type=module src=b.js onload="tell('b')"></script>
            <script type=module src=d.js integrity="{{Empty}}" onload="tell('d, whose element says more')"></script>
            <script type=module src=e.js integrity="" onload="tell('e, whose element asks for none')"></script>
            <script type=module>import('c').catch(() => tell('c refused')); import('./g.js').catch(() => tell('g refused'))</script>
            <script type=module>import './g.js'; tell('never')</script>
            """,
            ("app/a.js", ""),
            ("app/b.js", ""),
            ("app/c.js", "tell('never')"),
            ("app/d.js", ""),
            ("app/e.js", ""),
            ("app/f.js", ""),
            ("app/g.js", "tell('never')")
        );
        using NetworkPage page = Run(network);

        Assert.Equal(
            ["a refused", "b", "c refused", "d, whose element says more", "e, whose element asks for none", "g refused"],
            page.Log.Where(line =>
                    !line.StartsWith("content ", StringComparison.Ordinal) && !line.StartsWith("load ", StringComparison.Ordinal)
                )
                .Select(line => line[..line.LastIndexOf(' ')])
                .Order(StringComparer.Ordinal)
        );
        Assert.Equal(3, page.Issues.Count(issue => issue.Message.Contains("its integrity value differs")));
        Assert.Equal(3, page.Issues.Count(issue => issue.Message.StartsWith("Import map: ", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_stop_and_another_page_end_what_modules_wait_for()
    {
        FakeNetwork network = Network(
            "<script type=module src=a.js onerror=\"tell('stopped')\"></script>",
            ("app/a.js", "import './b.js'"),
            ("app/b.js", "import './c.js'; tell('never')"),
            ("app/c.js", "")
        );
        network.Hold(Site + "app/b.js").Hold(Site + "app/c.js");
        network.Html(Site + "next", "<title>Next</title><p>n");
        using NetworkPage page = Run(network);
        page.View.StopLoading();
        page.Settle();
        Assert.Equal(["stopped interactive", "content interactive", "load complete"], page.Log);
        Assert.True(page.View.IsComplete);

        page.Log.Clear();
        Begin(page);
        Assert.True(page.Load(new WebNavigation { Address = Site + "next" }).IsLoaded);
        Arrive(network, page, "app/b.js");
        page.Settle();
        Assert.Empty(page.Log);
        Assert.DoesNotContain(Site + "app/c.js", network.Asked);
        Assert.Equal("Next", page.View.Title);
    }

    [Fact]
    public void A_long_module_is_read_as_a_short_one_is()
    {
        string filler = string.Concat(Enumerable.Range(0, 2000).Select(n => $"const v{n} = {n};\n"));
        FakeNetwork network = Network(
            $"<script type=module>{filler}import n from './long.js'; tell('inline ' + (v1999 + n))</script><script type=module>import './bad.js'</script>",
            ("app/long.js", filler + "export default v1; import './next.js'; tell('long')"),
            ("app/next.js", "tell('next')"),
            ("app/bad.js", filler + "let = ;")
        );
        using NetworkPage page = Run(network);
        Assert.Equal(
            [
                "next interactive",
                "long interactive",
                "inline 2000 interactive",
                "! Uncaught SyntaxError: Unexpected strict mode reserved word",
                "content interactive",
                "load complete",
            ],
            page.Log
        );
        Assert.Equal("bad.js:2001:1", Assert.Single(page.View.Report.Items).Location);
    }

    [Fact]
    public void What_a_script_writes_or_puts_before_a_module_counts_for_it()
    {
        FakeNetwork network = Network(
            "<script src=slow.js></script><script>document.write('<script type=importmap>{\"imports\":{\"b\":\"/b.js\"}}<\\/script>"
                + "<script type=module>import \"b\"; tell(\"written\")<\\/script>')</script><script type=module async>import 'a'</script>",
            (
                "app/slow.js",
                "const s = document.createElement('script'); s.type = 'importmap'; s.textContent = '{\"imports\":{\"a\":\"/a.js\"}}'; document.head.append(s)"
            ),
            ("a.js", "tell('a')"),
            ("b.js", "tell('b')")
        );
        network.Hold(Site + "app/slow.js");
        using NetworkPage page = Run(network);
        Assert.Empty(page.Log);
        Arrive(network, page, "app/slow.js");
        Assert.Equal(
            ["a", "b", "content", "load", "written"],
            page.Log.Select(line => line.Split(' ')[0]).Order(StringComparer.Ordinal)
        );
        Assert.Empty(page.Issues);
    }

    // What Chrome 150 logs for this page, but for where the calls fall among the rest.
    [Fact]
    public void Failures_are_kept_and_an_await_holds_nothing_up()
    {
        FakeNetwork network = Network(
            """
            <script type=module>import 'x'</script><script type=importmap>{"imports":{"x":"/x.js","y":"/y.js"}}</script>
            <script type=module>import 'x'; tell('after')</script><script type=module src=m.js></script>
            <script type=module>tell('before'); await new Promise(r => setTimeout(r, 200)); tell('awaited')</script>
            <script type=module>import './thrower.js'; tell('never')</script><script type=module>import './thrower.js'; tell('never')</script>
            <script>
            Promise.all([import('./gone.js').catch(e => e), import('./gone.js').catch(e => e)]).then(([a, b]) => tell('same ' + (a === b)));
            import('./thrower.js').catch(a => import('./thrower.js').catch(b => tell('thrown ' + (a === b) + a.message)));
            </script>
            <div id=d></div><script>d.innerHTML = '<script type=module>tell("no")<\/script>'; document.write('<script type=module>tell("written")<\/script>')</script>
            """,
            ("x.js", "tell('x')"),
            ("y.js", "tell('y')"),
            ("app/m.js", "import 'y'"),
            ("app/thrower.js", "throw new Error('boom')")
        );
        using NetworkPage page = Run(network);
        page.Advance(200);
        page.Settle();
        Assert.Equal(["same false", "thrown trueboom"], Calls(isCall: true).Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "! Uncaught TypeError: Failed to resolve module specifier \"x\". Relative references must start with either \"/\", \"./\", or \"../\".",
                "x interactive",
                "after interactive",
                "y interactive",
                "before interactive",
                "! Uncaught Error: boom",
                "! Uncaught Error: boom",
                "written interactive",
                "content interactive",
                "load complete",
                "awaited complete",
            ],
            Calls(isCall: false)
        );
        Assert.Equal(1, network.Asked.Count(address => address == Site + "app/gone.js"));

        IEnumerable<string> Calls(bool isCall) =>
            page
                .Log.Where(line =>
                    (line.StartsWith("same ", StringComparison.Ordinal) || line.StartsWith("thrown ", StringComparison.Ordinal))
                    == isCall
                )
                .Select(line => isCall ? line[..line.LastIndexOf(' ')] : line);
    }

    [Fact]
    public void The_modules_of_a_page_have_a_number_and_a_size()
    {
        FakeNetwork network = Network(
            "<script>let n = 0; while (n < 10000) import('x:' + n++).catch(() => 0)</script><script type=module src=a.js onerror=\"tell('one more')\"></script>",
            ("app/a.js", "")
        );
        using (NetworkPage page = Run(network))
        {
            Assert.Equal(["one more interactive", "content interactive", "load complete"], page.Log);
            Assert.Contains(page.Issues, issue => issue.Kind == PageIssueKind.Limit);
        }

        network = Network(
            "<script type=module src=a.js></script><script type=module src=b.js onerror=\"tell('too much')\"></script>",
            ("app/a.js", "tell('a') //" + new string(' ', 3_000_000)),
            ("app/b.js", "tell('b') //" + new string(' ', 3_000_000))
        );
        var limits = new WebLimits { Scripts = new ScriptLimits { MaxLiveBytes = 16_000_000 } };
        using NetworkPage large = network.Page(limits: limits);
        Begin(large);
        Assert.Equal(["a interactive", "too much interactive", "content interactive", "load complete"], large.Log);
        Assert.Equal(
            (PageIssueKind.Limit, "The page's modules are longer than it may have: the rest are not loaded."),
            Assert.Single(large.Issues)
        );
    }

    [Fact]
    public void A_page_of_a_file_runs_the_modules_written_in_it_alone()
    {
        using var folder = new TempFolder();
        folder.Write("a.js", "tell('never')");
        string path = folder.Write(
            "page.html",
            Tell
                + "<script type=module src=a.js onerror=\"tell('file')\"></script><script type=module>import './a.js'</script>"
                + "<script type=module>import n from 'https://cdn.test/n.js'; tell('web ' + n)</script><script defer src=d.js></script>"
                + "<script type=module>import n from 'data:text/javascript,export default 2'; tell('data ' + n)</script>"
        );
        folder.Write("d.js", "tell('deferred')");
        FakeNetwork network = Network("", ("https://cdn.test/n.js", "export default 1"));
        network.Hold("https://cdn.test/n.js");
        using NetworkPage page = network.Page();
        page.View.LoadAsync(path);
        page.Settle();
        Assert.Equal(["file interactive"], page.Log);
        Assert.False(page.View.IsComplete);
        Arrive(network, page, "https://cdn.test/n.js");
        Assert.Equal(
            [
                "file interactive",
                "web 1 interactive",
                "deferred interactive",
                "data 2 interactive",
                "content interactive",
                "load complete",
            ],
            page.Log
        );
        Assert.True(page.View.IsComplete);
        Assert.Equal(
            (PageIssueKind.File, "Module a.js not loaded: a page opened from a file runs only the modules written in it."),
            Assert.Single(page.Issues)
        );
    }
}
