namespace Darkraise.Samples.WebViewer;

using System.ComponentModel;
using Darkraise.Web;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// The web viewer's view (UI contract, "View 'Web viewer'"): a local page filling the view, an issue strip below it
/// while the page has issues it could not show, an issue panel above the strip, and the missing-file state. Linked into
/// the viewer (<c>darkraise-webview</c>) and the Win32UI Demo's "Web viewer" page.
/// </summary>
internal sealed class WebViewerView : LPC.DockPanel
{
    private const int MaxShownAddress = 256;

    private readonly PageIssueView _issues;
    private readonly Panel _content = new();
    private readonly Control _missing;
    private readonly Label _missingPath = View.Label("").Muted().Wrap().Center().Build();
    private readonly Label _missingReason = View.Label("").Wrap().Center().Build();
    private readonly Stack<(string Path, float ScrollY)> _back = new();
    private readonly List<PageReportItem> _viewerIssues = [];
    private string? _path;
    private string? _fragment;
    private float? _restoreScroll;
    private bool _failed;

    public WebViewerView()
    {
        LastChildFill = true;
        Page = View.WebView().AutoReload().Build();
        Page.Loaded += (_, _) => OnLoaded();
        Page.ReportChanged += (_, _) => Refresh();
        Page.TitleChanged += (_, _) => ShowTitle();
        Page.LoadFailed += (_, e) => ShowMissing(e.Path, e.Reason);
        Page.NavigationRequested += (_, e) => Follow(e.Location);

        _issues = new PageIssueView(Page);
        var missing = new LPC.StackPanel
        {
            Gap = LPC.StackGap.Md,
            MaxWidth = 560,
            Align = StackAlign.Center,
        };
        missing.Add(View.Label("This file could not be opened").Bold().FontSize(FontSize.Lg).Center().Build());
        missing.Add(_missingPath);
        missing.Add(_missingReason);
        missing.Add(View.Button("Try again").Variant(ButtonVariant.Outline).OnClick(Retry).Build());
        var center = new LPC.Center();
        center.Add(missing);
        _missing = center;

        _missing.Visible = false;
        _content.Add(_issues);
        _content.Add(_missing);

        Add(_content);
        Arrange();
    }

    /// <summary>The page control.</summary>
    public WebView Page { get; }

    /// <summary>The strip that counts the issues, below the page.</summary>
    public Control IssueStrip => _issues.Strip;

    /// <summary>The file shown, or null before the first <see cref="Open"/>.</summary>
    public string? Path => _path;

    /// <summary>Raised with the window title: the page's title, " — " and the file name; the file name alone without a title.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>The window the view is in, which Escape in the panel moves the focus through (UX-13).</summary>
    public Window? HostWindow { get; set; }

    /// <summary>Opens a web address the user clicked (UX-15); the viewer passes it to the default browser.</summary>
    public Action<string> OpenExternal { get; set; } = _ => { };

    /// <summary>Shows the page alone, never the strip or the panel: what a pixel capture shows.</summary>
    public bool PageOnly
    {
        get => !_issues.ShowsIssues;
        set => _issues.ShowsIssues = !value;
    }

    /// <summary>Whether the issue panel is open (UX-13).</summary>
    public bool PanelOpen
    {
        get => _issues.IsOpen;
        set => _issues.IsOpen = value;
    }

    /// <summary>The issues of <see cref="PageIssueSeverity.NotShown"/> the strip counts: the page's and the viewer's own.</summary>
    public IReadOnlyList<PageReportItem> Issues =>
        [.. Page.Report.Items.Where(item => item.Severity == PageIssueSeverity.NotShown), .. _viewerIssues];

    /// <summary>Shows the file at a path, taken as it is, at the top or at a fragment's target.</summary>
    public void Open(string path, string? fragment = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        _fragment = fragment;
        _path = path;
        _viewerIssues.Clear();
        Page.Source = _path;
    }

    /// <summary>
    /// Handles the viewer's keys: F5 reloads, Alt+Left goes back, Escape closes the panel when the focus is in it or in
    /// the strip, whose button opened it. True when handled.
    /// </summary>
    public bool HandleKey(KeyChord chord)
    {
        const int Escape = 0x1B,
            Left = 0x25,
            F5 = 0x74;
        if (chord is { KeyCode: F5, Ctrl: false, Alt: false })
        {
            Retry();
            return true;
        }
        if (chord is { KeyCode: Left, Alt: true, Ctrl: false } && _back.TryPop(out var previous))
        {
            _restoreScroll = previous.ScrollY;
            Open(previous.Path);
            return true;
        }
        return chord.KeyCode == Escape && _issues.CloseByKey(HostWindow);
    }

    /// <summary>Scrolls the panel to the first issue that matches.</summary>
    public void RevealIssue(Func<PageReportItem, bool> match) => _issues.Reveal(match);

    /// <summary>The text "Copy issues" puts on the clipboard: one <c>kind, message, location, count</c> line per issue (UX-12).</summary>
    public string IssuesText() => _issues.IssuesText();

    private void OnLoaded()
    {
        _failed = false;
        _viewerIssues.Clear();
        if (_restoreScroll is { } y)
        {
            _restoreScroll = null;
            Page.ScrollTo(null, 0, y);
        }
        else if (_fragment is { } fragment)
        {
            Page.ScrollToFragment(fragment);
        }
        // Once: a reload keeps where the user scrolled since.
        _fragment = null;
        Refresh();
        ShowTitle();
    }

    private void ShowTitle()
    {
        string name = System.IO.Path.GetFileName(_path ?? "");
        TitleChanged?.Invoke(Page.Title.Length > 0 ? $"{Page.Title} — {name}" : name);
    }

    private void ShowMissing(string path, string reason)
    {
        _failed = true;
        _missingPath.Text = PageIssueView.Breakable(path);
        _missingReason.Text = reason;
        Arrange();
        TitleChanged?.Invoke(System.IO.Path.GetFileName(path));
    }

    private void Retry()
    {
        if (_path is null)
            return;
        if (Page.Source == _path)
            Page.Reload();
        else
            Page.Source = _path;
    }

    // UX-15: web addresses go to the browser, local pages open here, anything else is reported.
    private void Follow(string location)
    {
        if (
            location.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || location.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        )
        {
            try
            {
                OpenExternal(location);
            }
            // The shell has no program for the address, may not start it, or finds it too long.
            catch (Exception e) when (e is Win32Exception or InvalidOperationException)
            {
                // .NET's own message repeats the whole address.
                string reason = e is Win32Exception refusal ? new Win32Exception(refusal.NativeErrorCode).Message : e.Message;
                AddIssue($"Could not open {Shown(location)}: {reason}");
            }
            return;
        }
        (string file, string? fragment) = SplitFragment(location);
        if (
            System.IO.Path.IsPathFullyQualified(file)
            // Another computer's.
            && !(file.Length > 1 && file[0] is '/' or '\\' && file[1] is '/' or '\\')
            && (
                file.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                || file.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            // location.reload() and a link to the page itself load it again, which is no step back.
            if (file == Page.Source && !_failed)
            {
                _fragment = fragment;
                _viewerIssues.Clear();
                Page.Reload();
                return;
            }
            if (_path is not null)
                _back.Push((_path, CurrentScroll()));
            Open(file, fragment);
            return;
        }
        AddIssue($"Did not open {Shown(location)}: only web addresses and local HTML files open");
    }

    // A data: address can hold a whole file.
    private static string Shown(string location) =>
        location.Length <= MaxShownAddress ? location : string.Concat(location.AsSpan(0, MaxShownAddress), "…");

    private void AddIssue(string message)
    {
        int known = _viewerIssues.FindIndex(item => item.Message == message);
        if (known >= 0)
            _viewerIssues[known] = _viewerIssues[known] with { Count = _viewerIssues[known].Count + 1 };
        else
            _viewerIssues.Add(new PageReportItem(PageIssueSeverity.NotShown, PageIssueKind.File, message, null, 1));
        Refresh();
    }

    // A folder's name may hold a # too: the fragment starts at the first one after an HTML file's name.
    private static (string File, string? Fragment) SplitFragment(string location)
    {
        for (int hash = location.IndexOf('#'); hash >= 0; hash = location.IndexOf('#', hash + 1))
            if (
                location.AsSpan(0, hash).EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                || location.AsSpan(0, hash).EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            )
                return (location[..hash], location[(hash + 1)..]);
        return (location, null);
    }

    private float CurrentScroll() => Page.BoxOf(":root") is { } root ? (float)(-root.Y / Page.Zoom) : 0;

    private void Refresh() => _issues.Show(Page.Report, _viewerIssues);

    // Shows the page with its issues, or the missing-file state. The parts stay attached for the view's life: removing a
    // control from its parent disposes it.
    private void Arrange()
    {
        _issues.Visible = !_failed;
        _missing.Visible = _failed;
        RequestHostLayout();
        Invalidate();
    }
}
