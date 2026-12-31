using Darkraise.Web;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The README's "Web pages" sample is the code of this test.
[Collection("ThemeManager")]
public sealed class WebViewReadmeTests
{
    public WebViewReadmeTests() => ThemeManager.Initialize();

    [Fact]
    public void The_readme_sample_is_the_runnable_method()
    {
        string root = Scenes.ScenesProjectTests.RepositoryRoot();
        string[] readme = File.ReadAllLines(Path.Combine(root, "src", "Darkraise.Win32UI", "README.md"));
        int section = Array.IndexOf(readme, "## Web pages");
        Assert.True(section >= 0, "the README has no 'Web pages' section");
        int open = Array.FindIndex(readme, section, line => line.StartsWith("```", StringComparison.Ordinal));
        int close = Array.FindIndex(readme, open + 1, line => line.StartsWith("```", StringComparison.Ordinal));

        string[] source = File.ReadAllLines(Path.Combine(root, "tests", "Darkraise.Win32UI.Tests", "WebViewReadmeTests.cs"));
        int start = Array.FindIndex(source, line => line.Trim() == "// README:web-pages");
        int end = Array.FindIndex(source, start + 1, line => line.Trim() == "// README:end");

        Assert.Equal(source[(start + 1)..end].Select(line => line.Trim()), readme[(open + 1)..close].Select(line => line.Trim()));
    }

    [Fact]
    public void ReadmeWebPagesSample()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "no-such-page.html");
        List<string> links = [],
            issues = [];
        SynchronizationContext? before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new NoLoopContext());
        try
        {
            // README:web-pages
            WebView web = View.WebView().Source(path).AutoReload().OnNavigationRequested((_, e) => links.Add(e.Location)).Build();
            web.Loaded += (_, _) =>
            {
                foreach (PageReportItem item in web.Report.Items)
                    issues.Add($"{item.Kind}: {item.Message}");
            };
            // README:end

            Assert.Equal(path, web.Source);
            Assert.True(web.AutoReload);
            web.Dispose();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
        Assert.Empty(links);
        Assert.Empty(issues);
    }

    // The base context posts to the thread pool, where a page may not be used.
    private sealed class NoLoopContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }
}
