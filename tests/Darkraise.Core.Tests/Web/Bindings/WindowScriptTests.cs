using Darkraise.Scripting;
using Darkraise.Tests.Web.Page;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Bindings;

// A page's classic scripts: found, read with the sheets, run in document order with the deferred ones last, sharing
// their globals, and each error reported where it stands in the page's files.
[Trait("Category", "Webview")]
public sealed class WindowScriptTests
{
    private const string Html = """
        <!doctype html>
        <html><head>
        <script>var order = ['inline 1'];</script>
        <script src="local.js"></script>
        <script src="https://cdn.jsdelivr.net/npm/chart.js"></script>
        <script type="module" src="app.mjs"></script>
        <script type="application/json">{"a": 1}</script>
        <script src="missing.js"></script>
        <script defer src="later.js"></script>
        </head><body><p id=p onclick="this.remove()" onmouseover="x()">Original</p>
        <script>order.push('inline 2'); var u; u.name;</script>
        </body></html>
        """;

    private const string Failing = "order.push('inline 2'); var u; u.name;";

    [Fact]
    public void Scripts_run_in_order_and_what_does_not_run_is_reported()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", Html);
        folder.Write("local.js", "order.push('file');\ndocument.title = 'ran';");
        folder.Write("later.js", "order.push('deferred');");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        var log = new List<string>();
        using WebPage page = WebPage.Create(
            new WebPageOptions
            {
                TextMeasurer = Darkraise.Tests.Layout.WebUnitLayout.Measurer(),
                ResourceLoader = loader,
                ScriptConsole = (_, line) => log.Add(line),
            },
            host
        );
        Task<WebLoadResult> load = page.LoadAsync(path);
        host.RunUntilIdle();
        Assert.True(load.IsCompletedSuccessfully);

        Assert.Equal(
            "inline 1,file,inline 2,deferred|ran",
            page.Dom!.Engine.Evaluate("order.join() + '|' + document.title").Value.ToString()
        );
        Assert.Equal(
            [
                path,
                Path.Combine(folder.Path, "local.js"),
                Path.Combine(folder.Path, "missing.js"),
                Path.Combine(folder.Path, "later.js"),
            ],
            loader.Calls.Select(call => call.Location)
        );
        var alone = new ScriptEngine();
        alone.Evaluate("var order = [];");
        int column = alone.Evaluate(Failing).Error!.Column;
        PageReportItem[] items = [.. page.Report.Items];
        Assert.Equal(
            [
                (
                    PageIssueKind.Network,
                    "Blocked script https://cdn.jsdelivr.net/npm/chart.js (network access is off)",
                    "page.html:5:1",
                    1
                ),
                (
                    PageIssueKind.Script,
                    "TypeError: Cannot read properties of undefined (reading 'name')",
                    $"page.html:11:{8 + column}",
                    1
                ),
            ],
            items
                .Where(item => item.Kind != PageIssueKind.File)
                .Select(item => (item.Kind, item.Message, item.Location, item.Count))
        );
        Assert.Equal(
            ("Module app.mjs not loaded: a page opened from a file runs only the modules written in it.", "page.html:6:1"),
            Assert.Single(items.Where(item => item.Location == "page.html:6:1").Select(item => (item.Message, item.Location)))
        );
        PageReportItem missing = Assert.Single(
            items,
            item => item.Kind == PageIssueKind.File && item.Location != "page.html:6:1"
        );
        Assert.Equal(
            ("page.html:8:1", true),
            (missing.Location, missing.Message.Contains("missing.js", StringComparison.Ordinal))
        );
        Assert.Equal("Original", page.Document!.GetElementById("p")!.InnerText);
    }

    [Fact]
    public void Scripts_share_globals_and_report_syntax_errors_and_rejections_where_they_are()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><html><body>
            <script>let shared = 1;</script>
            <script>var seen = shared + 1;</script>
            <script>
            var broken = ;
            </script>
            <script>let document = 1;</script>
            <script>Promise.reject(new Error('nope')); console.log('logged', seen);</script>
            </body></html>
            """
        );
        Assert.Equal("2", page.Eval("seen"));
        Assert.Equal("undefined", page.Eval("typeof broken"));
        Assert.Equal(["logged 2"], page.Log);
        Assert.Equal(
            [
                ("SyntaxError: Unexpected token ';'", "5:14"),
                ("SyntaxError: Identifier 'document' has already been declared", "7:9"),
                ("Uncaught (in promise) Error: nope", "8:24"),
            ],
            page.ScriptIssues.Select(item => (item.Message, item.Location))
        );
    }

    // The order, the values and the messages are Chrome's for this page.
    [Fact]
    public void Inline_modules_run_after_the_document_in_a_strict_scope_of_their_own()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><html><head>
            <script>var order = ['classic'], errors = []; onerror = (m, f, l, c, e) => { errors.push(m + '@' + l + ':' + c); };
            document.addEventListener('DOMContentLoaded', () => order.push('ready'));
            onload = () => { order.push('load'); };</script>
            <script type="module">order.push('module 1 ' + (document.body !== null) + ' ' + document.readyState);
            const local = 1; var hidden = 2; function inner() { return typeof this; }
            order.push(typeof this, inner(), typeof arguments, String(document.currentScript));
            try { undeclared = 1; } catch (e) { order.push(e.name); }
            globalThis.address = typeof import.meta.url;</script>
            <script nomodule>order.push('nomodule');</script>
            </head><body>
            <script type="module" onerror="order.push('never')">order.push('never'); import x from './x.js';</script>
            <script type="module">export const a = 1; export default function () {} export { a as b, late }; let late = 2;
            order.push('module 2 ' + typeof local + ' ' + typeof hidden + ' ' + typeof inner);
            await null; order.push('after await'); await new Promise(r => setTimeout(r, 0)); null.late;</script>
            <script type="module">order.push('module 3'); missing();</script>
            <script type="module">order.push('module 4');
            let bad = ;</script>
            <script type="module">import('bare').catch(e => order.push(e.message)); order.push('module 5');</script>
            <script>order.push('classic 2');</script>
            </body></html>
            """
        );
        page.Settle();
        Assert.Equal(
            "classic|classic 2|module 1 true interactive|undefined|undefined|undefined|null|ReferenceError|"
                + "module 2 undefined undefined undefined|after await|module 3|module 5|"
                + "Failed to resolve module specifier 'bare'|ready|load",
            page.Eval("order.join('|')")
        );
        Assert.Equal(
            "Uncaught TypeError: Failed to resolve module specifier \"./x.js\". Invalid relative url or base scheme isn't hierarchical.@12:74|"
                + "Uncaught ReferenceError: missing is not defined@16:47|Uncaught SyntaxError: Unexpected token ';'@18:11|"
                + "Uncaught TypeError: Cannot read properties of null (reading 'late')@15:87",
            page.Eval("errors.join('|')")
        );
        Assert.Equal("string", page.Eval("address"));
    }

    // Chrome's order for this page.
    [Fact]
    public void An_exported_declaration_ends_without_a_semicolon_and_import_meta_is_a_value()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            """
            <!doctype html><script>var order = [];</script>
            <script type=module>export default function () { order.push('called') }
            (function () { order.push('beside') })();</script>
            <script type=module>export default class { constructor() { order.push('made') } } (() => order.push('beside class'))();</script>
            <script type=module>export default async function () { order.push('called') } order.push('beside async');</script>
            <script type=module>order.push(delete import.meta, typeof import.meta?.url);
            try { new import.meta.constructor } catch (e) { order.push(e.name) }</script>
            <script type=module>var a; var a; function f() { function g() {} function g() {} var g; } order.push('twice in a function')</script>
            """
        );
        page.Settle();
        Assert.Equal("beside|beside class|beside async|true|string|TypeError|twice in a function", page.Eval("order.join('|')"));
        Assert.Empty(page.ScriptIssues);
    }

    [Fact]
    public void A_module_that_a_script_inserts_runs_once_that_script_has_ended()
    {
        using Scripted.Page page = Scripted.Open(
            "",
            """
            var order = [];
            const script = document.createElement('script');
            script.type = 'module';
            script.textContent = "order.push('inserted ' + typeof this)";
            document.head.append(script);
            script.textContent = "order.push('changed later')";
            order.push('after insert');
            """
        );
        page.Settle();
        Assert.Equal("after insert,inserted undefined", page.Eval("order.join()"));
    }

    [Fact]
    public void A_module_without_an_end_is_stopped()
    {
        using Scripted.Page page = Scripted.OpenHtml(
            "<!doctype html><script type=module>for (;;) await null;</script>",
            limits: new WebLimits { Scripts = new ScriptLimits { TaskTimeout = TimeSpan.FromMilliseconds(50) } }
        );
        Assert.NotEmpty(page.ScriptIssues);
    }
}
