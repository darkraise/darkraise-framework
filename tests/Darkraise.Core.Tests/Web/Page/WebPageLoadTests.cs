using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout;
using Darkraise.Tests.Web.Bindings;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

[Trait("Category", "Webview")]
public sealed class WebPageLoadTests
{
    [Fact]
    public void A_page_that_names_too_many_style_sheets_reads_the_first_ones()
    {
        using var folder = new TempFolder();
        folder.Write("0.css", "p { width: 50px }");
        string links = string.Concat(Enumerable.Range(0, 1500).Select(i => $"<link rel=stylesheet href={i}.css>"));
        string path = folder.Write("page.html", links + "<p>x</p>");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);
        (WebPage page, _) = WebPages.Load(host, path, loader);
        using (page)
        {
            page.Update();
            Assert.Equal(1024, loader.Calls.Count(call => call.Location.EndsWith(".css", StringComparison.Ordinal)));
            Assert.Equal(50, page.BoxOf("p")!.Value.Width);
            PageReportItem row = Assert.Single(page.Report.Items, item => item.Kind == PageIssueKind.Limit);
            Assert.Equal("The page names more style sheets than it can read: the rest are left out.", row.Message);
        }
    }

    // The sizes Chrome 159 gives them. Without scripts a canvas is the text between its tags.
    [Theory]
    [InlineData("width=40 height=40", "40x40")]
    [InlineData("", "300x150")]
    [InlineData("width=100", "100x150")]
    [InlineData("width=100 height=50 style='width:50px'", "50x25")]
    [InlineData("width=0 height=20", "0x20")]
    [InlineData("width='30px' height=' 7'", "30x7")]
    [InlineData("width=-5 height=20", "300x20")]
    [InlineData("width=20 height=20 style='padding:3px;border:1px solid'", "28x28")]
    public void A_canvas_has_the_size_of_its_attributes_where_scripts_run(string attributes, string expected)
    {
        string html = $"<canvas id=c {attributes}><b id=b>text</b></canvas>";
        using (Scripted.Page page = Scripted.Open(html, "1"))
        {
            DocumentLayout layout = page.View.Layout!;
            LayoutRect box = layout.BorderBox(page.View.Document!.GetElementById("c")!)!.Value;
            Assert.Equal(expected, FormattableString.Invariant($"{box.Width}x{box.Height}"));
            Assert.Null(layout.BorderBox(page.View.Document.GetElementById("b")!));
        }
        (WebPage still, _) = WebInteraction.Open(
            html,
            new WebPageOptions { TextMeasurer = WebUnitLayout.Measurer(), RunsScripts = false }
        );
        using (still)
            Assert.NotNull(still.Layout!.BorderBox(still.Document!.GetElementById("b")!));
    }

    [Fact]
    public void A_file_loads_with_its_linked_and_imported_sheets()
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<link rel=stylesheet href='css/main.css'><style>@import 'extra.css';</style><div id=a>A</div><div id=b>B</div>"
        );
        folder.Write("css/main.css", "@import url(parts/a.css); body { margin: 0 }");
        folder.Write("css/parts/a.css", "#a { width: 120px }");
        folder.Write("extra.css", "#b { width: 60px }");
        var host = new ManualWebHost();
        var loader = new SpyLoader(LocalResourceLoader.Instance);

        (WebPage page, WebLoadResult result) = WebPages.Load(host, path, loader);
        using (page)
        {
            Assert.Same(WebLoadResult.Loaded, result);
            DisplayList? frame = page.Update();
            Assert.NotNull(frame);
            Assert.Null(page.Update());
            Assert.Equal(120, page.Layout!.BorderBox(page.Document!.GetElementById("a")!)!.Value.Width);
            Assert.Equal(60, page.Layout.BorderBox(page.Document.GetElementById("b")!)!.Value.Width);
            Assert.Equal(0, page.Layout.BorderBox(page.Document.GetElementById("a")!)!.Value.X);
            Assert.Equal(
                [
                    path,
                    Path.Combine(folder.Path, "css", "main.css"),
                    Path.Combine(folder.Path, "extra.css"),
                    Path.Combine(folder.Path, "css", "parts", "a.css"),
                ],
                loader.Calls.Select(call => call.Location)
            );
            Assert.Empty(page.Report.Items);
        }
    }

    [Fact]
    public void Markup_loads_with_sheets_relative_to_its_directory()
    {
        using var folder = new TempFolder();
        folder.Write("a.css", "#a { height: 33px }");
        var host = new ManualWebHost();
        using var page = WebPage.Create(WebPages.Options(), host);

        Task<WebLoadResult> load = page.LoadHtml("<link rel=stylesheet href=a.css><div id=a></div>", folder.Path);
        Assert.False(load.IsCompleted);
        Assert.Null(page.Update());
        host.RunUntilIdle();

        Assert.True(load.IsCompletedSuccessfully);
        Assert.NotNull(page.Update());
        Assert.Equal(33, page.Layout!.BorderBox(page.Document!.GetElementById("a")!)!.Value.Height);
    }

    [Fact]
    public void Markup_without_sheets_loads_at_once()
    {
        using var page = WebPage.Create(WebPages.Options(), new ManualWebHost());

        Task<WebLoadResult> load = page.LoadHtml("<p>A</p>", Path.GetTempPath());

        Assert.True(load.IsCompletedSuccessfully);
        Assert.NotNull(page.Update());
    }

    [Fact]
    public void A_missing_file_loads_nothing_and_says_why()
    {
        using var folder = new TempFolder();
        var host = new ManualWebHost();

        (WebPage page, WebLoadResult result) = WebPages.Load(host, Path.Combine(folder.Path, "missing.html"));
        using (page)
        {
            Assert.False(result.IsLoaded);
            Assert.Equal((ResourceFailure.NotFound, "The file does not exist."), (result.Failure, result.Reason));
            Assert.Null(page.Update());
            Assert.Same(PageReport.Empty, page.Report);
        }
    }

    [Fact]
    public void A_failed_load_keeps_the_page_shown_so_far()
    {
        using var folder = new TempFolder();
        string first = folder.Write("first.html", "<div id=first></div>");
        var host = new ManualWebHost();
        (WebPage page, _) = WebPages.Load(host, first);
        using (page)
        {
            page.Update();
            Task<WebLoadResult> second = page.LoadAsync(Path.Combine(folder.Path, "gone.html"));
            host.RunUntilIdle();

            Assert.False(second.Result.IsLoaded);
            Assert.NotNull(page.Document!.GetElementById("first"));
            Assert.NotNull(page.HitTest(1, 1));
        }
    }

    [Fact]
    public void A_later_load_cancels_an_earlier_one()
    {
        using var folder = new TempFolder();
        string a = folder.Write("a.html", "<div id=a></div>");
        string b = folder.Write("b.html", "<div id=b></div>");
        var host = new ManualWebHost();
        using var page = WebPage.Create(WebPages.Options(), host);

        Task<WebLoadResult> first = page.LoadAsync(a);
        Task<WebLoadResult> second = page.LoadAsync(b);
        host.RunUntilIdle();

        Assert.True(first.IsCanceled);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.NotNull(page.Document!.GetElementById("b"));
    }

    [Fact]
    public void The_callers_token_cancels_a_load()
    {
        using var folder = new TempFolder();
        string path = folder.Write("a.html", "<div></div>");
        var host = new ManualWebHost();
        using var page = WebPage.Create(WebPages.Options(), host);
        using var cancellation = new CancellationTokenSource();

        Task<WebLoadResult> load = page.LoadAsync(path, cancellation.Token);
        cancellation.Cancel();
        host.RunUntilIdle();

        Assert.True(load.IsCanceled);
        Assert.Null(page.Document);
    }

    [Fact]
    public void Scrolling_repaints_without_a_layout_and_clamps_to_the_page()
    {
        using var page = WebPage.Create(WebPages.Options(), new ManualWebHost());
        page.LoadHtml("<body style='margin:0'><div id=a style='height:2000px'></div></body>", Path.GetTempPath());
        Assert.False(page.ScrollBy(0, 10));
        page.Update();
        DocumentLayout layout = page.Layout!;

        Assert.True(page.ScrollBy(0, 100));
        DisplayList? scrolled = page.Update();
        Assert.Equal(100, scrolled!.ScrollY);
        Assert.Same(layout, page.Layout);
        Assert.True(page.ScrollBy(0, 5000));
        Assert.Equal(1200, page.Update()!.ScrollY);
        Assert.False(page.ScrollBy(0, 1));
        Assert.False(page.ScrollBy(float.NaN, 0));
        Assert.Null(page.Update());
        Assert.Equal("a", page.HitTest(10, 10)?.Id);
    }

    [Fact]
    public void A_layout_past_the_timeout_is_shown_once_and_reported()
    {
        var host = new SteppedHost();
        using var page = WebPage.Create(
            WebPages.Options(limits: new WebLimits { LayoutTimeout = TimeSpan.FromSeconds(2) }),
            host
        );
        page.LoadHtml("<body style='height:3000px'>A</body>", Path.GetTempPath());
        host.StepPerRead = TimeSpan.FromSeconds(3);

        Assert.NotNull(page.Update());
        Assert.True(page.ScrollBy(0, 10));
        Assert.Null(page.Update());
        PageReportItem item = Assert.Single(page.Report.Items);
        Assert.Equal(PageIssueKind.Limit, item.Kind);
        Assert.Equal("Layout took 3000 ms, past the 2000 ms limit: the page stopped updating.", item.Message);
    }

    [Fact]
    public void Limits_refuse_values_out_of_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebLimits { MaxBoxLayouts = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebLimits { LayoutTimeout = TimeSpan.Zero });
        Assert.Throws<ArgumentOutOfRangeException>(() => new WebLimits { MaxResourceBytes = 0 });
        Assert.Equal(256, WebLimits.MaxTreeDepth);
        Assert.Equal(GradientRasterizer.MaxPixels, WebLimits.MaxGradientPixels);
    }
}
