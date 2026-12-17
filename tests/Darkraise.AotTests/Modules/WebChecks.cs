using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Text.Fonts;
using Darkraise.Web;

namespace Darkraise.AotTests.Modules;

internal static class WebChecks
{
    // A data: URI sheet (read by the default loader on the background queue), a network script and an ignored property.
    private const string Page = """
        <!DOCTYPE html><html><head>
        <link rel=stylesheet href="data:text/css;base64,I2EgeyB3aWR0aDogNzBweDsgaGVpZ2h0OiAyMHB4OyBiYWNrZ3JvdW5kOiByZWQgfQ==">
        <script src="https://cdn.example.com/app.js"></script>
        <style>body { margin: 0; transition: color 1s }</style>
        </head><body><div id=a></div></body></html>
        """;

    internal static void Register(List<Check> checks) =>
        checks.Add(
            new(
                "Web",
                "A page loads its data: URI sheet through the host's background queue, lays out and paints, scrolls, hit-tests"
                    + " and reports its blocked script and ignored property",
                Page_loads_and_reports
            )
        );

    private static void Page_loads_and_reports(CheckContext context)
    {
        var host = new ManualWebHost();
        var options = new WebPageOptions
        {
            TextMeasurer = new FontFileTextMeasurer(FontFile.Load(FontSamples.TrueType).Faces[0]),
        };
        using WebPage page = WebPage.Create(options, host);
        Task<WebLoadResult> load = page.LoadHtml(Page, AppContext.BaseDirectory);
        context.Require(!load.IsCompleted, "the sheet was read before the host ran its background queue");
        host.RunUntilIdle();
        context.Require(load.IsCompletedSuccessfully && load.Result.IsLoaded, $"load ended {load.Status}");

        DisplayList? frame = page.Update();
        FillItem? fill = frame?.Items.OfType<FillItem>().FirstOrDefault(item => item.Element?.Id == "a");
        context.Require(fill is { Bounds.Width: 70, Bounds.Height: 20 }, $"#a filled at {fill?.Bounds}");
        context.Require(page.HitTest(10, 10)?.Id == "a", "the hit test missed #a");
        context.Require(!page.ScrollBy(0, 10) && page.Update() is null, "a page shorter than its viewport scrolled");

        string[] items = [.. page.Report.Items.Select(item => $"{item.Severity} {item.Kind} {item.Message}")];
        context.Require(
            items
                is [
                    "NotShown Network Blocked script https://cdn.example.com/app.js (network access is off)",
                    "Ignored Css transition has no effect.",
                ],
            $"report [{string.Join("; ", items)}]"
        );
    }
}
