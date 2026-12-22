using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebReadmeTests
{
    [Fact]
    public void ReadmeSample_IsTheRunnableMethod()
    {
        string[] readme = File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Web/README.md"));
        int section = Array.FindIndex(readme, line => line.Trim() == "## Pages");
        int open = Array.FindIndex(readme, section, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.TrimStart().StartsWith("```", StringComparison.Ordinal));
        string[] sample = [.. readme[(open + 1)..close].Select(line => line.Trim())];
        string[] source = File.ReadAllLines(RepositoryFiles.Path("tests/Darkraise.Core.Tests/Web/Page/WebReadmeTests.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == "// README:pages");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");
        Assert.Equal([.. source[(start + 1)..end].Select(line => line.Trim())], sample);
    }

    [Fact]
    public void ReadmePagesSample()
    {
        using var folder = new TempFolder();
        string path = folder.Write("review.html", "<link rel=stylesheet href=missing.css><p>Review</p>");
        var measurer = WebUnitLayout.Measurer();
        // README:pages
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(new WebPageOptions { TextMeasurer = measurer }, host);
        Task<WebLoadResult> load = page.LoadAsync(path);
        host.RunUntilIdle();
        DisplayList? frame = page.Update();
        var rows = new List<string>();
        foreach (PageReportItem item in page.Report.Items)
            rows.Add($"{item.Kind}\t{item.Message}\t{item.Location}\t{item.Count}");
        // README:end

        Assert.True(load.Result.IsLoaded);
        Assert.Contains(frame!.Items.OfType<TextRunItem>(), run => run.Text == "Review");
        Assert.Equal(["File\tStylesheet missing.css not loaded: The file does not exist.\treview.html:1:1\t1"], rows);
    }
}
