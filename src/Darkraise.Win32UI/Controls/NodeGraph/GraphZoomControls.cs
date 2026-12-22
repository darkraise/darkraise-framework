namespace Darkraise.Win32UI.Controls;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

internal sealed class GraphZoomControls : ContainerControl, IGraphPanelContent
{
    private readonly NodeGraph _graph;
    private readonly ScrollViewer _scroll;
    private readonly ToolbarGrid _grid;
    private readonly Dictionary<Control, Tooltip> _tips = [];
    private bool _syncing;
    private Size _available = new(int.MaxValue, int.MaxValue);

    internal GraphZoomControls(NodeGraph graph)
    {
        _graph = graph;
        IsVisualNode = true;
        UsesBoxModel = true;
        _grid = new ToolbarGrid();
        _scroll = new ScrollViewer { IsVisualNode = true };
        _scroll.Add(_grid);
        Add(_scroll);
        AddButton(IconKind.Plus, "Zoom in", () => graph.ZoomIn());
        AddButton(IconKind.Minus, "Zoom out", () => graph.ZoomOut());
        AddButton(IconKind.Maximize, "Fit graph to view", () => graph.FitView());
        SelectionForTests = AddButton(IconKind.Focus, "Zoom to selection", () => graph.FitSelection());
        ResetForTests = AddButton(IconKind.Ratio, "Zoom to 100%", ResetZoom);
        TidyForTests = AddButton(IconKind.LayoutGrid, "Tidy graph", () => graph.Options.Toolbar.Tidy?.Invoke());
        LockForTests = AddToggle(IconKind.LockOpen, "Lock graph", locked => graph.Options.Interaction.Interactive = !locked);
        MinimapForTests = AddToggle(
            IconKind.Map,
            "Show minimap",
            enabled =>
            {
                if (graph.Options.Toolbar.SetMinimap is { } set)
                    set(enabled);
                else
                    graph.Options.Chrome.ShowMinimap = enabled;
            }
        );
        GridForTests = AddToggle(
            IconKind.Grid3x3,
            "Show grid",
            enabled =>
            {
                if (graph.Options.Toolbar.SetGrid is { } set)
                    set(enabled);
                else
                    graph.Options.Chrome.Background = enabled ? GraphBackground.Dots : GraphBackground.None;
            }
        );
        SnapForTests = AddToggle(
            IconKind.Magnet,
            "Enable snap to grid",
            enabled =>
            {
                if (graph.Options.Toolbar.SetSnap is { } set)
                    set(enabled);
                else
                    graph.Options.Viewport.SnapToGrid = enabled;
            }
        );
        SettingsForTests = AddButton(IconKind.Settings, "Graph settings", () => graph.Options.Toolbar.OpenSettings?.Invoke());
        SyncState();
    }

    internal IReadOnlyList<Control> ItemsForTests => _grid.Children;
    internal Button SelectionForTests { get; }
    internal Button ResetForTests { get; }
    internal Button TidyForTests { get; }
    internal Button SettingsForTests { get; }
    internal Toggle LockForTests { get; }
    internal Toggle MinimapForTests { get; }
    internal Toggle GridForTests { get; }
    internal Toggle SnapForTests { get; }
    internal ScrollViewer ScrollerForTests => _scroll;

    internal string? TooltipForTests(Control target) => _tips[target].Text;

    // Opaque because the bar floats over the canvas: a disabled button paints at reduced opacity, background and all, and
    // without a backing a node under it showed through.
    protected override BoxStyle ComputeBoxStyle() =>
        new() { Background = Tokens.SurfaceOverlay, Radius = new CornerRadius(Tokens.RadiusMd) };

    private Button AddButton(IconKind icon, string text, Action action)
    {
        var button = new Button { Icon = icon, Variant = ButtonVariant.Secondary };
        button.Command = new RelayCommand(() =>
        {
            if (button.Enabled)
                action();
        });
        AddItem(button, text);
        return button;
    }

    private Toggle AddToggle(IconKind icon, string text, Action<bool> action)
    {
        var toggle = new Toggle { Icon = icon };
        toggle.IsOnChanged += enabled =>
        {
            if (_syncing)
                return;
            if (toggle.Enabled)
                action(enabled);
            SyncState();
        };
        AddItem(toggle, text);
        return toggle;
    }

    private void AddItem(Control item, string text)
    {
        _grid.Add(item);
        _tips.Add(item, new Tooltip { Target = item, Text = text });
    }

    internal void SyncState()
    {
        if (_syncing)
            return;
        _syncing = true;
        try
        {
            var options = _graph.Options;
            bool locked = !options.Interaction.Interactive;
            bool editable = !locked && !options.Toolbar.ReadOnly && !options.Toolbar.Busy;
            SelectionForTests.Enabled = _graph.SelectedNodes.Any(node => node.Visible);
            TidyForTests.Enabled = editable && options.Toolbar.Tidy is not null;
            SettingsForTests.Enabled = options.Toolbar.OpenSettings is not null;
            LockForTests.Enabled = !options.Toolbar.ReadOnly && !options.Toolbar.Busy;
            LockForTests.Icon = locked ? IconKind.Lock : IconKind.LockOpen;
            LockForTests.IsOn = locked;
            _tips[LockForTests].Text =
                options.Toolbar.ReadOnly ? "Read-only graph"
                : options.Toolbar.Busy ? "Graph operation in progress"
                : locked ? "Unlock graph"
                : "Lock graph";
            MinimapForTests.IsOn = options.Chrome.ShowMinimap;
            _tips[MinimapForTests].Text = MinimapForTests.IsOn ? "Hide minimap" : "Show minimap";
            GridForTests.IsOn = options.Chrome.Background != GraphBackground.None;
            _tips[GridForTests].Text = GridForTests.IsOn ? "Hide grid" : "Show grid";
            SnapForTests.Enabled = editable && options.Toolbar.CanSnap;
            SnapForTests.IsOn = options.Toolbar.SnapEnabled ?? options.Viewport.SnapToGrid;
            _tips[SnapForTests].Text = SnapForTests.IsOn ? "Disable snap to grid" : "Enable snap to grid";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ResetZoom()
    {
        var center = _graph.ScreenToGraph(_graph.Width / 2f, _graph.Height / 2f);
        float zoom = Math.Clamp(1f, _graph.Options.Viewport.MinZoom, _graph.Options.Viewport.MaxZoom);
        _graph.SetViewport(new GraphViewport(_graph.Width / 2f - center.X * zoom, _graph.Height / 2f - center.Y * zoom, zoom));
    }

    public void SetAvailableSize(int width, int height) => _available = new(Math.Max(1, width), Math.Max(1, height));

    public override Size MeasureOverride(Size available)
    {
        // A row first: as many cells as the canvas will take, never more than there are items. The
        // toolbar wraps into further rows only where a canvas is too narrow to hold one — it is a
        // toolbar along an edge, not a cluster in a corner.
        _grid.Columns = ColumnsFor(_available.Width - MinimapShare);
        var content = _grid.Measure(new Size(int.MaxValue, int.MaxValue));

        // A wrapped toolbar tall enough to scroll loses a strip of its width to the scrollbar, so the
        // columns are worked out again against what is left rather than collapsed to a single one —
        // one lost strip should cost one cell, not the whole row.
        int reserve = content.Height > _available.Height ? ScrollbarPainter.StripWidth : 0;
        if (reserve > 0 && content.Width + reserve > _available.Width - MinimapShare)
        {
            _grid.Columns = ColumnsFor(_available.Width - MinimapShare - reserve);
            content = _grid.Measure(new Size(int.MaxValue, int.MaxValue));
        }
        return new Size(Math.Min(content.Width + reserve, _available.Width), Math.Min(content.Height, _available.Height));
    }

    /// <summary>The smallest minimap the graph will still show — below this on either axis it hides
    /// the panel rather than drawing a map nobody could read.</summary>
    internal const int MinimapFloor = 48;

    /// <summary>
    /// Width this toolbar leaves alone for a minimap sharing its edge. A row claims the whole width
    /// it is offered, and on a narrow canvas that is the entire edge — which pushed the minimap under
    /// its own floor and made the graph hide it. Reserving the floor keeps both: the toolbar still
    /// gets a single row wherever the canvas can hold one, and wraps first where it cannot.
    /// </summary>
    private int MinimapShare
    {
        get
        {
            var chrome = _graph.Options.Chrome;
            bool sharesEdge = chrome.ShowMinimap && IsBottom(chrome.MinimapPosition) == IsBottom(chrome.ZoomControlsPosition);
            return sharesEdge ? MinimapFloor + Tokens.SpacingMd : 0;
        }
    }

    private static bool IsBottom(GraphPanelPosition position) =>
        position is GraphPanelPosition.BottomLeft or GraphPanelPosition.BottomCenter or GraphPanelPosition.BottomRight;

    /// <summary>How many cells fit across <paramref name="width"/>, at least one and never more than
    /// there are items to place.</summary>
    private int ColumnsFor(int width) =>
        Math.Clamp((width + Tokens.SpacingXs) / (Tokens.Cell + Tokens.SpacingXs), 1, Math.Max(1, _grid.Children.Count));

    public override void PerformLayout() => _scroll.ArrangeOverride(new Rectangle(0, 0, Width, Height));

    protected override void OnDisposing()
    {
        foreach (var tip in _tips.Values)
            tip.Dispose();
        base.OnDisposing();
    }

    private sealed class ToolbarGrid : ContainerControl
    {
        internal int Columns { get; set; } = 2;

        public override Size MeasureOverride(Size available) =>
            new(
                Columns * Tokens.Cell + (Columns - 1) * Tokens.SpacingXs,
                ((Children.Count + Columns - 1) / Columns) * (Tokens.Cell + Tokens.SpacingXs) - Tokens.SpacingXs
            );

        public override void PerformLayout()
        {
            for (int index = 0; index < Children.Count; index++)
            {
                // Authored, not dropped: a Toggle caps its arrange at its natural size unless it is
                // explicitly sized, so the cell size must stay its authored size.
                Children[index].SetAuthoredWidth(Tokens.Cell);
                Children[index].SetAuthoredHeight(Tokens.Cell);
                Children[index]
                    .ArrangeOverride(
                        new Rectangle(
                            index % Columns * (Tokens.Cell + Tokens.SpacingXs),
                            index / Columns * (Tokens.Cell + Tokens.SpacingXs),
                            Tokens.Cell,
                            Tokens.Cell
                        )
                    );
            }
        }
    }
}
