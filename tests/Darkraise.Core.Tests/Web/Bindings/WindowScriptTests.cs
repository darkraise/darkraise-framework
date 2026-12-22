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
                (PageIssueKind.Script, "Module scripts do not run.", "page.html:6:1", 1),
                (
                    PageIssueKind.Script,
                    "Event handler attributes do not run (scripting is not supported yet).",
                    "page.html:10:14",
                    2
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
        PageReportItem missing = Assert.Single(items, item => item.Kind == PageIssueKind.File);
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
}
