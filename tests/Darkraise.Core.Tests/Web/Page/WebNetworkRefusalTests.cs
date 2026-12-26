using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// A5 (asked 5): network-refs.html lays out, runs nothing, asks the loader for nothing but itself, and reports its
// network stylesheet, script and image as blocked.
[Trait("Category", "Webview")]
public sealed class WebNetworkRefusalTests
{
    [Fact]
    public void The_network_page_lays_out_and_reports_what_it_blocked()
    {
        string path = RepositoryFiles.Path("tests/assets/verification/webview/pages/network-refs.html");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);

        (WebPage page, WebLoadResult result) = WebPages.Load(host, path, loader);
        using (page)
        {
            Assert.True(result.IsLoaded);
            Assert.NotNull(page.Update());
            host.RunUntilIdle();
            page.Update();
            Assert.Equal([path], loader.Calls.Select(call => call.Location));
            Assert.Equal(
                [
                    (
                        PageIssueKind.Network,
                        "Blocked stylesheet https://fonts.googleapis.com/css2?family=Inter (network access is off)"
                    ),
                    (PageIssueKind.Network, "Blocked script https://cdn.jsdelivr.net/npm/chart.js (network access is off)"),
                    (PageIssueKind.Network, "Blocked image https://picsum.photos/400 (network access is off)"),
                ],
                page.Report.Items.Where(item => item.Severity == PageIssueSeverity.NotShown)
                    .Select(item => (item.Kind, item.Message))
            );
            Assert.Equal(
                ["-webkit-font-smoothing has no effect.", "transition has no effect."],
                page.Report.Items.Where(item => item.Severity == PageIssueSeverity.Ignored)
                    .Select(item => item.Message)
                    .Order(StringComparer.Ordinal)
            );
        }
    }
}
