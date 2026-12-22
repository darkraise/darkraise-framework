using Darkraise.Imaging.Testing;
using Darkraise.Layout.Text;
using Darkraise.Samples.WebViewer;
using Darkraise.Text.Fonts;
using Darkraise.Web;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// The web viewer's view (samples/Shared/WebViewer) driven without a window, as WebViewHarness drives a WebView.
[Collection("ThemeManager")]
public sealed class WebViewerViewTests : IDisposable
{
    private readonly ManualWebHost _host = new();
    private readonly WebViewerView _view;
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-viewer-").FullName;
    private int _loaded;
    private int _failed;

    public WebViewerViewTests()
    {
        ThemeManager.Initialize();
        _view = new WebViewerView();
        _view.Page.Host = _host;
        _view.Page.TextMeasurer = new FontFileTextMeasurer(
            FontFile.Load(File.ReadAllBytes(VerificationAssets.Path("webview/WebBox.ttf"))).Faces[0]
        );
        _view.Page.Loaded += (_, _) => _loaded++;
        _view.Page.LoadFailed += (_, _) => _failed++;
        _view.ArrangeOverride(new Rectangle(0, 0, 800, 560));
    }

    public void Dispose()
    {
        _view.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void An_empty_page_argument_is_no_page(string page)
    {
        Assert.Null(WebViewerArguments.Parse([page], out string? error));
        Assert.Equal("no page given", error);
    }

    private static string PagePath(string name) => VerificationAssets.Path($"webview/pages/{name}");

    private void Open(string path, string? fragment = null)
    {
        _view.Open(path, fragment);
        Settle();
    }

    private void Settle()
    {
        do
        {
            _host.RunUntilIdle();
            _view.Page.Pump();
        } while (_host.PendingCount > 0);
    }

    // A page in a folder of its own whose targets are 1,000 px down.
    private string Write(string folder, string name, string body)
    {
        string path = Path.Combine(_folder, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            $"<style>body {{ margin: 0; font: 16px WebBox }} div {{ height: 1000px }}</style>{body}<div></div><p id=1a>Target</p><div></div>"
        );
        return path;
    }

    private float ScrollY => _view.Page.Frame!.ScrollY;

    [Fact]
    public void Pages_keep_loading_after_the_strip_the_panel_and_a_missing_file()
    {
        Open(PagePath("gallery-grid.html"));
        Assert.Equal(1, _loaded);
        Assert.NotEmpty(_view.Issues);

        _view.PanelOpen = true;
        _view.PanelOpen = false;
        Open(Path.Combine(Path.GetDirectoryName(PagePath("gallery-grid.html"))!, "no-such-page.html"));
        Assert.Equal(1, _failed);

        Open(PagePath("review-notes.html"));

        Assert.False(_view.Page.IsDisposed);
        Assert.Equal(2, _loaded);
        Assert.Equal(PagePath("review-notes.html"), _view.Page.Source);
    }

    [Fact]
    public void A_link_to_a_fragment_of_another_page_opens_at_it_and_a_reload_keeps_where_the_user_scrolled()
    {
        string second = Write("", "second.html", "");
        Open(Write("", "first.html", "<a id=go href='second.html#1a'>go</a>"));

        _view.Page.ClickElement("#go");
        Settle();
        Assert.Equal(second, _view.Page.Source);
        Assert.Equal(1000, ScrollY, 20f);

        _view.Page.ScrollTo(null, 0, 300);
        Assert.True(_view.HandleKey(new KeyChord(0x74, false, false, false)));
        Settle();
        Assert.Equal(300, ScrollY);

        Assert.True(_view.HandleKey(new KeyChord(0x25, false, false, true)));
        Settle();
        Assert.Equal("first.html", Path.GetFileName(_view.Path));
    }

    [Fact]
    public void A_page_below_a_folder_with_a_hash_in_its_name_opens_and_its_links_work()
    {
        string first = Write("C# notes", "first.html", "<a id=go href='second.html#1a'>go</a>");
        string second = Write("C# notes", "second.html", "");

        Open(first);
        Assert.Equal((1, first), (_loaded, _view.Page.Source));

        _view.Page.ClickElement("#go");
        Settle();
        Assert.Equal((2, second), (_loaded, _view.Page.Source));
        Assert.Equal(1000, ScrollY, 20f);
    }

    [Fact]
    public void The_issue_text_has_one_line_per_issue_and_escape_closes_the_panel()
    {
        Open(Write("", "page.html", "<img src='missing.png'><a id=mail href='mailto:me@example.com'>mail</a>"));
        _view.Page.ClickElement("#mail");
        Settle();

        Assert.Equal(
            [
                "File\tImage missing.png not loaded: The file does not exist.\tpage.html:1:76\t1",
                "File\tDid not open mailto:me@example.com: only web addresses and local HTML files open\t\t1",
            ],
            _view.IssuesText().Split("\r\n", StringSplitOptions.RemoveEmptyEntries)
        );

        _view.PanelOpen = true;
        Find<Button>(_view, b => b.Text == "Hide").IsFocused = true;
        Assert.True(_view.HandleKey(Escape));
        Assert.False(_view.PanelOpen);
        Assert.False(_view.HandleKey(Escape));
    }

    [Fact]
    public void Escape_closes_the_panel_from_the_panel_and_its_strip_only()
    {
        Open(PagePath("network-refs.html"));
        _view.PanelOpen = true;

        Assert.False(_view.HandleKey(Escape));
        _view.Page.IsFocused = true;
        Assert.False(_view.HandleKey(Escape));
        Assert.True(_view.PanelOpen);

        _view.Page.IsFocused = false;
        Find<Button>(_view, b => b.Text.StartsWith("Ignored", StringComparison.Ordinal)).IsFocused = true;
        Assert.True(_view.HandleKey(Escape));
        Assert.False(_view.PanelOpen);
    }

    [Fact]
    public void A_target_not_opened_is_one_row_with_a_count_and_goes_with_a_reload()
    {
        Open(Write("", "page.html", "<a id=mail href='mailto:me@example.com'>mail</a>"));
        _view.Page.ClickElement("#mail");
        _view.Page.ClickElement("#mail");
        Settle();
        Assert.Equal(2, Assert.Single(_view.Issues).Count);

        Assert.True(_view.HandleKey(new KeyChord(0x74, false, false, false)));
        Settle();

        Assert.Empty(_view.Issues);
    }

    [Fact]
    public void A_scripts_error_is_an_issue_at_its_place_in_the_file()
    {
        Open(PagePath("script-error.html"));

        PageReportItem issue = Assert.Single(_view.Issues);
        Assert.Equal(PageIssueKind.Script, issue.Kind);
        Assert.Equal("TypeError: Cannot read properties of undefined (reading 'name')", issue.Message);
        Assert.Equal("script-error.html:14:22", issue.Location);

        Open(PagePath("cards-from-data.html"));
        Assert.Empty(_view.Issues);
    }

    // An error that comes after the load shows the strip; one that comes again counts up in its row, which stays.
    [Fact]
    public void Errors_that_come_later_join_the_list_without_making_it_again()
    {
        _view.Page.WakeAfter = _ => { };
        Open(Write("", "page.html", "<script>setInterval(() => { throw new Error('again'); }, 300);</script>"));
        Assert.Empty(_view.Issues);

        Later(300);
        _view.PanelOpen = true;
        Assert.Equal("1 issue", Find<Label>(_view, l => l.Text.EndsWith("issue", StringComparison.Ordinal)).Text);
        Label count = Find<Label>(_view, l => l.Text == "×1");
        Assert.False(count.Visible);
        Later(300);
        Later(300);

        Assert.Equal(3, Assert.Single(_view.Issues).Count);
        Assert.Equal((true, "×3", false), (count.Visible, count.Text, count.IsDisposed));
    }

    private void Later(int milliseconds)
    {
        _host.Advance(TimeSpan.FromMilliseconds(milliseconds));
        _view.Page.Tick();
        Settle();
    }

    // The steps reference.mjs runs in Chrome, on the page as a capture shows it.
    [Fact]
    public async Task A_scenario_types_sets_a_range_and_waits()
    {
        _view.Page.UsesLiveEditor = false;
        Open(
            Write(
                "",
                "page.html",
                "<title>-</title><textarea id=t>ab</textarea><input id=r type=range value=50><script>const say = e => document.title += e.type[0] + (e.key || '');"
                    + "for (const t of ['keydown', 'input', 'change']) addEventListener(t, say);</script>"
            )
        );
        string file = Path.Combine(_folder, "steps.json");
        File.WriteAllText(
            file,
            """
            { "steps": [{ "click": "#t" }, { "key": "Home" }, { "type": { "selector": "#t", "text": "c\ud83d\ude00" } },
              { "range": { "selector": "#r", "value": 30 } }, { "range": { "selector": "#x", "value": 1 } }, { "spin": 1 },
              { "advance": 1 }] }
            """
        );
        IReadOnlyList<System.Text.Json.JsonElement> steps = WebScenario.Read(file);

        // These end at once, on the page's thread; the wait, last, may go on elsewhere.
        var problems = new List<string?>();
        foreach (System.Text.Json.JsonElement step in steps.SkipLast(1))
            problems.Add(await WebScenario.ApplyAsync(_view.Page, step));

        Assert.Equal([null, null, null, null], problems[..4]);
        Assert.StartsWith("no field matches", problems[4], StringComparison.Ordinal);
        Assert.Equal("unknown step \"spin\"", problems[5]);
        Assert.Equal("-kHomekcik\U0001F600iic", _view.Page.Title);
        _view.Page.FocusElement("#t");
        Assert.Equal("abc\U0001F600", _view.Page.Page!.FocusedField!.Value);
        Assert.Null(await WebScenario.ApplyAsync(_view.Page, steps[^1]));
    }

    private static readonly KeyChord Escape = new(0x1B, false, false, false);

    private static T Find<T>(Control root, Func<T, bool> match)
        where T : Control
    {
        var pending = new Stack<Control>([root]);
        while (pending.TryPop(out Control? control))
        {
            if (control is T found && match(found))
                return found;
            if (control is ContainerControl container)
                foreach (Control child in container.Children)
                    pending.Push(child);
        }
        throw new InvalidOperationException($"No such {typeof(T).Name}.");
    }

    [Theory]
    [InlineData("a.html", null)]
    [InlineData("--capture o.png --size 800x600 --color-scheme dark a.html", null)]
    [InlineData("--no-scripts a.html", null)]
    [InlineData("", "no page given")]
    [InlineData("a.html b.html", "more than one page given")]
    [InlineData("a.html --size", "--size needs a value")]
    [InlineData("a.html --size 50x600", "--size takes WxH, each 100 to 8000: 50x600")]
    [InlineData("a.html --color-scheme blue", "unknown option or value: --color-scheme blue")]
    public void The_command_line_is_one_page_and_known_options(string line, string? expected)
    {
        WebViewerArguments? parsed = WebViewerArguments.Parse(
            line.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            out string? error
        );

        Assert.Equal(expected, error);
        Assert.Equal(expected is null, parsed is not null);
        if (parsed is not null)
            Assert.Equal(
                (Path.GetFullPath("a.html"), !line.Contains("--no-scripts", StringComparison.Ordinal)),
                (parsed.Page, parsed.RunsScripts)
            );
    }

    // location.reload() and a link to the page itself, as a Reset button does it.
    [Theory]
    [InlineData("<a id=go href='page.html'>go</a>")]
    [InlineData("<a id=go onclick='location.reload()'>go</a>")]
    public void A_link_to_the_page_itself_loads_it_again_and_is_no_step_back(string link)
    {
        Open(Write("", "page.html", link));

        _view.Page.ClickElement("#go");
        Settle();

        Assert.Equal(2, _loaded);
        Assert.False(_view.HandleKey(new KeyChord(0x25, false, false, true)));
    }

    [Fact]
    public void The_window_s_title_follows_the_page_s()
    {
        var titles = new List<string>();
        _view.TitleChanged += titles.Add;
        Open(Write("", "page.html", "<title>One</title><a id=go onclick='document.title = `Two`'>go</a>"));
        _view.Page.ClickElement("#go");
        Settle();

        Assert.Equal(["One — page.html", "Two — page.html"], titles);
    }
}
