namespace Darkraise.Samples.WebViewer;

using System.ComponentModel;
using System.Globalization;
using System.Text;
using Darkraise.Web;
using Darkraise.Win32UI.Automation.Input;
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
    private const int StripHeight = 32;
    private const float MinPageShare = 0.6f;
    private const int MaxShownCount = 999;
    private const int MaxShownAddress = 256;
    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    private readonly LPC.DockPanel _strip = new() { LastChildFill = false };
    private readonly Label _summary = View.Label("").VCenter().Build();
    private readonly Button _copy;
    private readonly Button _toggle;
    private readonly LPC.StackPanel _rows = new() { Gap = LPC.StackGap.Sm };
    private readonly LPC.StackPanel _ignoredRows = new() { Gap = LPC.StackGap.Sm };
    private readonly Button _ignoredToggle;
    private readonly ScrollViewer _panel;
    private readonly Resizable _split = new() { Orientation = Orientation.Vertical, LeftFraction = MinPageShare };
    private readonly Panel _content = new();
    private readonly Control _missing;
    private readonly Label _missingPath = View.Label("").Muted().Wrap().Center().Build();
    private readonly Label _missingReason = View.Label("").Wrap().Center().Build();
    private readonly Stack<(string Path, float ScrollY)> _back = new();
    private readonly List<PageReportItem> _viewerIssues = [];
    private readonly List<(PageReportItem Item, Control Row, Label Count)> _shown = [];
    private string? _path;
    private string? _fragment;
    private float? _restoreScroll;
    private bool _panelOpen;
    private bool _ignoredOpen;
    private bool _pageOnly;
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

        _copy = View.Button("Copy issues").Variant(ButtonVariant.Ghost).OnClick(() => _ = CopyIssuesAsync()).Build();
        _toggle = View.Button("Show").Variant(ButtonVariant.Ghost).OnClick(() => PanelOpen = !PanelOpen).Build();
        _ignoredToggle = View.Button("").Variant(ButtonVariant.Ghost).OnClick(ToggleIgnored).Build();

        var left = new LPC.Inline { Gap = LPC.StackGap.Sm, Padding = new(12, 0, 0, 0) };
        left.Add(View.Icon(IconKind.TriangleAlert).Build());
        left.Add(_summary);
        var right = new LPC.Inline { Gap = LPC.StackGap.Sm };
        right.Add(_copy);
        right.Add(_toggle);
        _strip.Add(new Divider());
        _strip.SetDock(_strip.Children[0], DockPosition.Top);
        _strip.Add(left);
        _strip.SetDock(left, DockPosition.Left);
        _strip.Add(right);
        _strip.SetDock(right, DockPosition.Right);
        var stripHost = new Panel { Surface = SurfaceLevel.Surface1, Height = StripHeight };
        stripHost.Add(_strip);

        var panelBody = new LPC.StackPanel { Gap = LPC.StackGap.Md, Padding = new(12) };
        panelBody.Add(_rows);
        panelBody.Add(_ignoredToggle);
        panelBody.Add(_ignoredRows);
        _panel = View.ScrollViewer(panelBody).Build();
        _split.LeftFractionCommitted += share =>
        {
            if (share < MinPageShare)
                _split.LeftFraction = MinPageShare;
        };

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

        _split.Left = Page;
        _split.Right = _panel;
        _split.SetPanelCollapsed(1, true);
        _missing.Visible = false;
        _content.Add(_split);
        _content.Add(_missing);

        Add(stripHost);
        SetDock(stripHost, DockPosition.Bottom);
        Add(_content);
        Arrange();
    }

    /// <summary>The page control.</summary>
    public WebView Page { get; }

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
        get => _pageOnly;
        set
        {
            _pageOnly = value;
            Arrange();
        }
    }

    /// <summary>Whether the issue panel is open (UX-13).</summary>
    public bool PanelOpen
    {
        get => _panelOpen;
        set
        {
            if (_panelOpen == value)
                return;
            _panelOpen = value;
            _toggle.Text = value ? "Hide" : "Show";
            Arrange();
        }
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
        if (chord.KeyCode == Escape && _panelOpen && (HasFocus(_panel) || HasFocus(_strip)))
        {
            PanelOpen = false;
            HostWindow?.SetFocus(_toggle, focusVisible: true);
            return true;
        }
        return false;
    }

    private static bool HasFocus(Control control) =>
        control.IsFocused || control is ContainerControl container && container.Children.Any(HasFocus);

    /// <summary>Scrolls the panel to the first issue that matches.</summary>
    public void RevealIssue(Func<PageReportItem, bool> match)
    {
        foreach ((PageReportItem item, Control row, _) in _shown)
        {
            if (match(item))
            {
                _panel.ScrollIntoView(row);
                return;
            }
        }
    }

    /// <summary>The text "Copy issues" puts on the clipboard: one <c>kind, message, location, count</c> line per issue (UX-12).</summary>
    public string IssuesText()
    {
        var text = new StringBuilder();
        foreach (PageReportItem item in Issues)
            text.Append(KindName(item.Kind))
                .Append('\t')
                .Append(item.Message)
                .Append('\t')
                .Append(item.Location ?? "")
                .Append('\t')
                .Append(item.Count.ToString(CultureInfo.InvariantCulture))
                .Append("\r\n");
        return text.ToString();
    }

    private static string KindName(PageIssueKind kind) =>
        kind switch
        {
            PageIssueKind.Css => "CSS",
            PageIssueKind.Html => "HTML",
            _ => kind.ToString(),
        };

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
        _missingPath.Text = Breakable(path);
        _missingReason.Text = reason;
        Arrange();
        TitleChanged?.Invoke(System.IO.Path.GetFileName(path));
    }

    // A path breaks at any character: a zero-width space between them, but none before a mark that joins its letter.
    internal static string Breakable(string path)
    {
        int[] starts = StringInfo.ParseCombiningCharacters(path);
        return string.Join(
            '\u200B',
            starts.Select((start, i) => path[start..(i + 1 < starts.Length ? starts[i + 1] : path.Length)])
        );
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

    // Shows the page's issues as they stand. One that only happened again, as a script's error does at every tick of its
    // timer, counts up in its row; the rows are made again when there is another issue.
    private void Refresh()
    {
        IReadOnlyList<PageReportItem> issues = Issues;
        PageReportItem[] ignored = [.. Page.Report.Items.Where(item => item.Severity == PageIssueSeverity.Ignored)];
        PageReportItem[] all = [.. issues, .. ignored];
        if (all.Select(item => item with { Count = 0 }).SequenceEqual(_shown.Select(row => row.Item with { Count = 0 })))
        {
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i].Count == _shown[i].Item.Count)
                    continue;
                ShowCount(_shown[i].Count, all[i].Count);
                _shown[i] = _shown[i] with { Item = all[i] };
            }
            Arrange();
            return;
        }
        _rows.ReplaceChildren([]);
        _ignoredRows.ReplaceChildren([]);
        _shown.Clear();
        foreach (PageReportItem item in issues)
            _rows.Add(Row(item));
        foreach (PageReportItem item in ignored)
            _ignoredRows.Add(Row(item));
        _ignoredToggle.Text = $"Ignored ({ignored.Length})";
        _ignoredToggle.Visible = ignored.Length > 0;
        _ignoredRows.Visible = _ignoredOpen && ignored.Length > 0;
        _summary.Text = issues.Count == 1 ? "1 issue" : $"{issues.Count} issues";
        Arrange();
    }

    private LPC.DockPanel Row(PageReportItem item)
    {
        var row = new LPC.DockPanel { LastChildFill = true };
        var badge = new Badge { Text = KindName(item.Kind), Variant = Badge.BadgeVariant.Secondary };
        // A docked child takes the row's height; the badge keeps its own inside a stack.
        var kind = new LPC.StackPanel { Align = StackAlign.Start };
        kind.Add(badge);
        row.Add(kind);
        row.SetDock(kind, DockPosition.Left);
        Label count = View.Label("").Muted().Build();
        ShowCount(count, item.Count);
        row.Add(count);
        row.SetDock(count, DockPosition.Right);
        var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Padding = new(8, 0, 8, 0) };
        text.Add(View.Label(item.Message).Wrap().Build());
        if (item.Location is { } location)
            text.Add(View.Label(Breakable(location)).Muted().Wrap().Build());
        row.Add(text);
        _shown.Add((item, row, count));
        return row;
    }

    private static void ShowCount(Label label, int count)
    {
        label.Text = count > MaxShownCount ? $"×{MaxShownCount}+" : $"×{count}";
        label.Visible = count > 1;
    }

    private void ToggleIgnored()
    {
        _ignoredOpen = !_ignoredOpen;
        _ignoredRows.Visible = _ignoredOpen;
    }

    private async Task CopyIssuesAsync()
    {
        Clipboard.TrySetText(IssuesText());
        _copy.Text = "Copied";
        await Task.Delay(CopiedFor);
        _copy.Text = "Copy issues";
    }

    // Shows the page (with the issue panel beside it while it is open) or the missing-file state, and the strip. The
    // parts stay attached for the view's life: removing a control from its parent disposes it.
    private void Arrange()
    {
        bool issues = !_pageOnly && !_failed && Issues.Count > 0;
        bool panel = issues && _panelOpen;
        if (_split.IsPanelCollapsed(1) == panel)
            _split.SetPanelCollapsed(1, !panel);
        _split.Visible = !_failed;
        _missing.Visible = _failed;
        Children[0].Visible = issues;
        RequestHostLayout();
        Invalidate();
    }
}
