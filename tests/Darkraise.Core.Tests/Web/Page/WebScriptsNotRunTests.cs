using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// Milestone A: scripts are found and reported, never run, and a script's file is never read.
[Trait("Category", "Webview")]
public sealed class WebScriptsNotRunTests
{
    private const string Html = """
        <!doctype html>
        <html><head>
        <script>document.body.textContent = 'changed';</script>
        <script src="local.js"></script>
        <script src="https://cdn.jsdelivr.net/npm/chart.js"></script>
        <script type="module" src="app.mjs"></script>
        <script type="application/json">{"a": 1}</script>
        <script type="text/template"><p>x</p></script>
        </head><body><p id=p onclick="this.remove()" onmouseover="x()">Original</p><script>alert(1)</script></body></html>
        """;

    [Fact]
    public void Scripts_and_handlers_are_reported_and_not_run()
    {
        using var folder = new TempFolder();
        string path = folder.Write("page.html", Html);
        folder.Write("local.js", "document.title = 'ran';");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);

        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();

            Assert.Equal("Original", page.Document!.GetElementById("p")!.InnerText);
            Assert.Equal([path], loader.Calls.Select(call => call.Location));
            Assert.Equal(
                [
                    new PageReportItem(
                        PageIssueSeverity.NotShown,
                        PageIssueKind.Script,
                        "Scripts do not run (scripting is not supported yet).",
                        "page.html:3:1",
                        3
                    ),
                    new PageReportItem(
                        PageIssueSeverity.NotShown,
                        PageIssueKind.Network,
                        "Blocked script https://cdn.jsdelivr.net/npm/chart.js (network access is off)",
                        "page.html:5:1",
                        1
                    ),
                    new PageReportItem(
                        PageIssueSeverity.NotShown,
                        PageIssueKind.Script,
                        "Module scripts do not run.",
                        "page.html:6:1",
                        1
                    ),
                    new PageReportItem(
                        PageIssueSeverity.NotShown,
                        PageIssueKind.Script,
                        "Event handler attributes do not run (scripting is not supported yet).",
                        "page.html:9:14",
                        2
                    ),
                ],
                page.Report.Items
            );
        }
    }
}
