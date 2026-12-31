namespace Darkraise.Samples.WebViewer;

using System.Globalization;
using System.Text;
using Darkraise.Web;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

/// <summary>
/// A page with what it could not show: a strip below it that counts the issues while there are any, and a panel above the
/// strip that lists them. The web viewer and Darkraise Browser share it.
/// </summary>
internal sealed class PageIssueView : LPC.DockPanel
{
    private const int StripHeight = 32;
    private const float MinPageShare = 0.6f;
    private const int MaxShownCount = 999;
    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    private readonly string _copyText;
    private readonly LPC.DockPanel _strip = new() { LastChildFill = false };
    private readonly Label _summary = View.Label("").VCenter().Build();
    private readonly Button _copy;
    private readonly Button _toggle;
    private readonly LPC.StackPanel _rows = new() { Gap = LPC.StackGap.Sm };
    private readonly LPC.StackPanel _ignoredRows = new() { Gap = LPC.StackGap.Sm };
    private readonly Button _ignoredToggle;
    private readonly ScrollViewer _panel;
    private readonly Resizable _split = new() { Orientation = Orientation.Vertical, LeftFraction = MinPageShare };
    private readonly List<(PageReportItem Item, Control Row, Label Count)> _shown = [];
    private bool _isOpen;
    private bool _showsIgnored;
    private bool _showsIssues = true;

    /// <summary>Creates the view around a page.</summary>
    /// <param name="page">The control that shows the page.</param>
    /// <param name="copyText">What the button that copies the list says.</param>
    public PageIssueView(Control page, string copyText = "Copy issues")
    {
        _copyText = copyText;
        LastChildFill = true;
        _copy = View.Button(copyText).Variant(ButtonVariant.Ghost).OnClick(() => _ = CopyAsync()).Build();
        _toggle = View.Button("Show").Variant(ButtonVariant.Ghost).OnClick(() => IsOpen = !IsOpen).Build();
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
        Strip = stripHost;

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
        _split.Left = page;
        _split.Right = _panel;
        _split.SetPanelCollapsed(1, true);

        Add(stripHost);
        SetDock(stripHost, DockPosition.Bottom);
        Add(_split);
        Arrange();
    }

    /// <summary>The strip below the page, visible while there are issues.</summary>
    public Control Strip { get; }

    /// <summary>The issues of <see cref="PageIssueSeverity.NotShown"/>, which the strip counts: the page's, then the host's own.</summary>
    public IReadOnlyList<PageReportItem> Issues { get; private set; } = [];

    /// <summary>Whether the strip and the panel show at all; false for a capture of the page alone.</summary>
    public bool ShowsIssues
    {
        get => _showsIssues;
        set
        {
            _showsIssues = value;
            Arrange();
        }
    }

    /// <summary>Whether the panel with the list is open.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            _toggle.Text = value ? "Hide" : "Show";
            Arrange();
        }
    }

    /// <summary>
    /// Makes a message or a location, which hold a page's text, one that may be shown. As it is by default; not used for the
    /// copied text.
    /// </summary>
    public Func<string, string> ToShown { get; init; } = text => text;

    /// <summary>Hides the strip while the panel is closed, for a host whose own button opens it.</summary>
    public bool HidesWhenClosed { get; init; }

    /// <summary>What the strip says of a number of issues; null for "3 issues".</summary>
    public Func<int, string>? SummaryOf { get; init; }

    /// <summary>What a row offers to do about its issue, such as "Allow for this site"; null, as by default, for nothing.</summary>
    public Func<PageReportItem, Button?>? ActionFor { get; init; }

    /// <summary>
    /// Shows the issues as they stand. One that only happened again, as a script's error does at every tick of its timer,
    /// counts up in its row; the rows are made again when there is another issue.
    /// </summary>
    /// <param name="report">The page's.</param>
    /// <param name="own">The host's own, after them.</param>
    public void Show(PageReport report, IReadOnlyList<PageReportItem> own)
    {
        Issues = [.. report.Items.Where(item => item.Severity == PageIssueSeverity.NotShown), .. own];
        PageReportItem[] ignored = [.. report.Items.Where(item => item.Severity == PageIssueSeverity.Ignored)];
        PageReportItem[] all = [.. Issues, .. ignored];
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
        foreach (PageReportItem item in Issues)
            _rows.Add(Row(item));
        foreach (PageReportItem item in ignored)
            _ignoredRows.Add(Row(item));
        _ignoredToggle.Text = $"Ignored ({ignored.Length})";
        _ignoredToggle.Visible = ignored.Length > 0;
        _ignoredRows.Visible = _showsIgnored && ignored.Length > 0;
        _summary.Text = SummaryOf?.Invoke(Issues.Count) ?? (Issues.Count == 1 ? "1 issue" : $"{Issues.Count} issues");
        Arrange();
    }

    /// <summary>Scrolls the panel to the first issue that matches.</summary>
    /// <param name="match">What to look for.</param>
    public void Reveal(Func<PageReportItem, bool> match)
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

    /// <summary>
    /// Closes the panel, as Escape does, when it is open and the focus is in it or in the strip, whose button opened it and
    /// takes the focus back.
    /// </summary>
    /// <param name="window">The window the view is in.</param>
    /// <returns>Whether it was closed.</returns>
    public bool CloseByKey(Window? window)
    {
        if (!_isOpen || !HasFocus(_panel) && !HasFocus(_strip))
            return false;
        IsOpen = false;
        window?.SetFocus(_toggle, focusVisible: true);
        return true;
    }

    /// <summary>Writes what the copy button puts on the clipboard: one <c>kind, message, location, count</c> line an issue.</summary>
    /// <returns>The text.</returns>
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

    // A path breaks at any character: a zero-width space between them, but none before a mark that joins its letter.
    internal static string Breakable(string path)
    {
        int[] starts = StringInfo.ParseCombiningCharacters(path);
        return string.Join(
            '\u200B',
            starts.Select((start, i) => path[start..(i + 1 < starts.Length ? starts[i + 1] : path.Length)])
        );
    }

    private static bool HasFocus(Control control) =>
        control.IsFocused || control is ContainerControl container && container.Children.Any(HasFocus);

    private static string KindName(PageIssueKind kind) =>
        kind switch
        {
            PageIssueKind.Css => "CSS",
            PageIssueKind.Html => "HTML",
            _ => kind.ToString(),
        };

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
        if (ActionFor?.Invoke(item) is { } action)
        {
            row.Add(action);
            row.SetDock(action, DockPosition.Right);
        }
        var text = new LPC.StackPanel { Gap = LPC.StackGap.Xs, Padding = new(8, 0, 8, 0) };
        text.Add(View.Label(ToShown(item.Message)).Wrap().Build());
        if (item.Location is { } location)
            text.Add(View.Label(Breakable(ToShown(location))).Muted().Wrap().Build());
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
        _showsIgnored = !_showsIgnored;
        _ignoredRows.Visible = _showsIgnored;
    }

    private async Task CopyAsync()
    {
        Clipboard.TrySetText(IssuesText());
        _copy.Text = "Copied";
        await Task.Delay(CopiedFor);
        _copy.Text = _copyText;
    }

    // The parts stay attached for the view's life: removing a control from its parent disposes it.
    private void Arrange()
    {
        bool issues = _showsIssues && Issues.Count > 0;
        bool panel = issues && _isOpen;
        if (_split.IsPanelCollapsed(1) == panel)
            _split.SetPanelCollapsed(1, !panel);
        Strip.Visible = issues && (_isOpen || !HidesWhenClosed);
        RequestHostLayout();
        Invalidate();
    }
}
