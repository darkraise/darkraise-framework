using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// D4: what the report says for each kind of issue, its severity, deduplication and first locations.
[Trait("Category", "Webview")]
public sealed class PageReportTests
{
    private static PageReport ReportOf(TempFolder folder, string html)
    {
        string path = folder.Write("page.html", html);
        var host = new ManualWebHost();
        (WebPage page, WebLoadResult result) = WebPages.Load(host, path);
        using (page)
        {
            Assert.True(result.IsLoaded);
            page.Update();
            host.RunUntilIdle();
            return page.Report;
        }
    }

    private static PageReportItem Item(PageIssueKind kind, string message, string? location, int count = 1) =>
        new(PageIssueSeverity.NotShown, kind, message, location, count);

    [Fact]
    public void Scripts_a_host_turned_off_do_not_run_and_are_reported()
    {
        const string Html =
            "<!doctype html><p id=p>markup</p><button id=b onclick=\"p.textContent = 'clicked'\">b</button>"
            + "<script>p.textContent = 'inline'</script><script type=module>1</script><script type='text/template'>x</script>";
        var host = new ManualWebHost();
        using WebPage page = WebPage.Create(
            new WebPageOptions { TextMeasurer = WebPages.Options().TextMeasurer, RunsScripts = false },
            host
        );
        page.LoadHtml(Html, AppContext.BaseDirectory);
        host.RunUntilIdle();
        page.Update();
        WebInteraction.Click(page, "#b");
        page.Update();

        Assert.Equal("markup", WebInteraction.Element(page, "#p").InnerText);
        Assert.Null(page.NextWake);
        PageReportItem item = Assert.Single(page.Report.Items);
        Assert.Equal(
            (PageIssueKind.Script, "Scripts do not run (the host turned them off).", 2),
            (item.Kind, item.Message, item.Count)
        );
    }

    [Fact]
    public void The_issue_count_changes_when_a_script_fails_later()
    {
        (WebPage page, ManualWebHost host) = WebInteraction.Open(
            "<!doctype html><button id=b onclick='missing()'>b</button><form><button id=s>send</button></form>"
        );
        using (page)
        {
            int before = page.IssueCount;
            Assert.Equal(0, before);
            WebInteraction.Click(page, "#b");
            Assert.Equal(1, page.IssueCount);
            WebInteraction.Click(page, "#b");
            WebInteraction.Click(page, "#s");
            Assert.Equal(3, page.IssueCount);
            Assert.Equal(3, page.Report.Items.Sum(item => item.Count));
            page.Unload();
            Assert.Equal(0, page.IssueCount);
        }
    }

    [Fact]
    public void An_inline_style_issue_counts_once_per_element_and_not_again_on_a_restyle()
    {
        using var folder = new TempFolder();
        string path = folder.Write(
            "page.html",
            "<style>p:hover { color: red }</style>"
                + string.Concat(Enumerable.Repeat("<p style='offset-distance: 1%'>A</p>", 3))
                + "<p style='color: blue; offset-distance: 1%'>B</p>"
        );
        (WebPage page, WebLoadResult result) = WebPages.Load(new ManualWebHost(), path);
        using (page)
        {
            Assert.True(result.IsLoaded);
            page.Update();
            page.DispatchPointer(new WebPointerEvent(WebPointerAction.Move, 5, 5));
            page.Update();
            PageReportItem item = Assert.Single(page.Report.Items, i => i.Message == "Unsupported property offset-distance.");
            Assert.Equal(4, item.Count);
            Assert.Equal("page.html:1:38", item.Location);
        }
    }

    // report-worst.html lists the forty issues it was written to cause in its opening comment (the viewer's
    // issues-worst state): the engine's report holds those forty and no other.
    [Fact]
    public void The_worst_case_page_reports_the_forty_issues_its_comment_lists()
    {
        string path = RepositoryFiles.Path("tests/assets/verification/webview/pages/report-worst.html");
        string comment = File.ReadAllText(path).Split("<!--", 2)[1].Split("-->", 2)[0];
        Dictionary<string, int> listed = comment
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && char.IsAsciiDigit(line[0]))
            .GroupBy(line => line.Split(' ', 3)[1])
            .ToDictionary(group => group.Key, group => group.Count());
        Assert.Equal(40, listed.Values.Sum());

        var host = new ManualWebHost();
        WebPage page = WebPage.Create(new() { TextMeasurer = WebPages.Options().TextMeasurer, SvgRasterizer = null }, host);
        Task<WebLoadResult> load = page.LoadAsync(path);
        host.RunUntilIdle();
        using (page)
        {
            Assert.True(load.IsCompletedSuccessfully && load.Result.IsLoaded);
            page.Update();
            host.RunUntilIdle();
            PageReportItem[] shown = [.. page.Report.Items.Where(item => item.Severity == PageIssueSeverity.NotShown)];
            string all = string.Join("\n", shown.Select(item => $"{item.Kind} {item.Message} x{item.Count}"));
            Assert.True(shown.Length == 40, all);
            // The comment's SVG line is the HTML kind: SVG text is not drawn by every host's rasterizer,
            // and by none here.
            Dictionary<string, int> reported = shown
                .GroupBy(item =>
                    item.Kind switch
                    {
                        PageIssueKind.Css => "CSS",
                        PageIssueKind.Html => "HTML",
                        _ => item.Kind.ToString(),
                    }
                )
                .ToDictionary(group => group.Key, group => group.Count());
            listed["HTML"] += listed.Remove("SVG", out int svg) ? svg : 0;
            Assert.Equal(listed.OrderBy(pair => pair.Key), reported.OrderBy(pair => pair.Key));
            Assert.Contains(shown, item => item.Count > 999);
            Assert.Contains(shown, item => item.Kind == PageIssueKind.File && item.Message.Length > 200);
        }
    }

    [Fact]
    public void Css_issues_carry_their_kind_severity_and_location()
    {
        using var folder = new TempFolder();
        PageReport report = ReportOf(
            folder,
            "<style>\np { offset-distance: 1%; font-kerning: normal; color: rgb(1 2 3 / 4 5); }\n@page { margin: 0 }\np::first-line { color: red }\n</style><p>A</p>"
        );

        Assert.Equal(
            [
                Item(PageIssueKind.Css, "Unsupported property offset-distance.", "page.html:2:5"),
                new PageReportItem(
                    PageIssueSeverity.Ignored,
                    PageIssueKind.Css,
                    "font-kerning has no effect.",
                    "page.html:2:26",
                    1
                ),
                Item(PageIssueKind.Css, "Unsupported value color: rgb(1 2 3 / 4 5).", "page.html:2:48"),
                new PageReportItem(
                    PageIssueSeverity.Ignored,
                    PageIssueKind.Css,
                    "@page has no effect on screen.",
                    "page.html:3:1",
                    1
                ),
                Item(PageIssueKind.Css, "Unsupported selector ::first-line: its rule is left out.", "page.html:4:1"),
            ],
            report.Items
        );
        Assert.Equal(3, report.NotShownCount);
    }

    [Fact]
    public void Every_ignored_property_parses_and_is_reported_as_ignored()
    {
        using var folder = new TempFolder();
        string declarations = string.Concat(CssProperties.Ignored.Select(name => $"{name}: inherit; "));

        PageReport report = ReportOf(folder, $"<style>p {{ {declarations} }}</style><p>A</p>");

        Assert.Equal(CssProperties.Ignored.Count, report.Items.Count);
        Assert.All(report.Items, item => Assert.Equal(PageIssueSeverity.Ignored, item.Severity));
        Assert.Equal(0, report.NotShownCount);
    }

    [Fact]
    public void Every_issue_kind_has_a_classification()
    {
        foreach (CssIssueKind kind in Enum.GetValues<CssIssueKind>())
            Assert.NotEmpty(ReportClassification.Of(kind, "x").Message);
        foreach (LayoutIssueKind kind in Enum.GetValues<LayoutIssueKind>())
            Assert.NotEmpty(ReportClassification.Of(kind, "x").Message);
        Assert.Equal(4, ReportClassification.Of((Darkraise.Text.Html.Parsing.HtmlParseLimits)15).Count());
    }

    [Fact]
    public void Sheets_not_loaded_say_why_once_with_a_count()
    {
        using var folder = new TempFolder();
        folder.Write("a.css", "@import 'a.css'; p { color: red }");
        PageReport report = ReportOf(
            folder,
            "<link rel=stylesheet href=missing.css>\n<link rel=stylesheet href=missing.css>\n"
                + "<link rel=stylesheet href='javascript:x()'>\n<link rel=stylesheet href='https://example.com/a.css'>\n"
                + "<link rel=stylesheet href=a.css>"
        );

        Assert.Equal(
            [
                Item(PageIssueKind.File, "Stylesheet missing.css not loaded: The file does not exist.", "page.html:1:1", 2),
                Item(
                    PageIssueKind.File,
                    "Stylesheet javascript:x() not loaded: The javascript: scheme is not supported.",
                    "page.html:3:1"
                ),
                Item(
                    PageIssueKind.Network,
                    "Blocked stylesheet https://example.com/a.css (network access is off)",
                    "page.html:4:1"
                ),
                Item(PageIssueKind.Css, "Style sheet a.css not loaded: an import cycle, or too deep.", "a.css:1:1"),
            ],
            report.Items
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("</script")]
    [InlineData("</script a")]
    public void A_script_without_its_end_tag_does_not_run_and_is_reported(string end)
    {
        using var folder = new TempFolder();
        PageReport report = ReportOf(folder, $"<p>x</p>\n<script>undefinedCall()</script><script>undefinedCall(){end}");

        Assert.Equal(1, report.Items.Count(item => item.Message.Contains("undefinedCall", StringComparison.Ordinal)));
        Assert.Contains(
            Item(PageIssueKind.Script, "A script without its end tag does not run: </script> is missing.", "page.html:2:33"),
            report.Items
        );
    }

    [Fact]
    public void Unsupported_elements_and_font_files_are_reported()
    {
        using var folder = new TempFolder();
        PageReport report = ReportOf(
            folder,
            "<style>@font-face { font-family: A; src: url(https://fonts.example.com/a.woff2) format('woff2'), url(fonts/a.woff2); }</style>\n"
                + "<video src=a.mp4></video><iframe src=b.html></iframe>\n<audio src=a.mp3></audio><audio controls></audio><canvas></canvas><p style='font-family:A'>x</p>"
        );

        Assert.Equal(
            [
                Item(PageIssueKind.Html, "Unsupported element <video> is not shown.", "page.html:2:1"),
                Item(PageIssueKind.Html, "Unsupported element <iframe> is not shown.", "page.html:2:26"),
                Item(PageIssueKind.Html, "Unsupported element <audio> is not shown.", "page.html:3:26"),
                Item(PageIssueKind.Html, "Unsupported element <canvas> is not shown.", "page.html:3:50"),
                Item(
                    PageIssueKind.Network,
                    "Blocked font https://fonts.example.com/a.woff2 (network access is off)",
                    "page.html"
                ),
                Item(PageIssueKind.File, "Font fonts/a.woff2 not loaded: The file does not exist.", "page.html"),
            ],
            report.Items
        );
    }

    [Fact]
    public void Parser_limits_are_reported()
    {
        using var folder = new TempFolder();
        string attributes = string.Concat(Enumerable.Range(0, 1100).Select(i => $" a{i}=x"));

        PageReport report = ReportOf(folder, $"<p{attributes}>A</p>");

        Assert.Equal(
            [
                Item(
                    PageIssueKind.Limit,
                    "An element has more attributes than the parser keeps: the rest are dropped.",
                    "page.html"
                ),
            ],
            report.Items
        );
    }

    [Fact]
    public void Markup_locations_have_no_file_name()
    {
        using var page = WebPage.Create(WebPages.Options(), new ManualWebHost());
        page.LoadHtml("<p ondragstart=x()>A</p>", Path.GetTempPath());

        PageReportItem item = Assert.Single(page.Report.Items);
        Assert.Equal("1:1", item.Location);
    }
}
