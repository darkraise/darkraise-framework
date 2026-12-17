namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public record struct TreeViewItemContext
{
    public TreeNode Node { get; init; }
    public Layout.Rectangle Bounds { get; init; }
    public bool IsSelected { get; init; }
    public bool IsHovered { get; init; }

    /// <summary>True when the owning tree has keyboard focus (drives focus-dependent painting).</summary>
    public bool IsFocused { get; init; }

    /// <summary>False when the owning tree is disabled.</summary>
    public bool Enabled { get; init; }

    public ThemeTokens Tokens { get; init; }

    /// <summary>Pointer position relative to <see cref="Bounds"/>, or null when not over this row.</summary>
    public (int X, int Y)? MousePosition { get; init; }

    /// <summary>Draw a row icon. <paramref name="strokeWidth"/> is in the glyph's own 24-unit grid,
    /// not device pixels, and scales down with <paramref name="size"/> — see
    /// <see cref="IconPainter.Stroke"/>.</summary>
    public void DrawIcon(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        float strokeWidth = IconPainter.DefaultStrokeWidth
    )
    {
        var color = Node?.Foreground ?? Tokens.Foreground;
        DrawIcon(ctx, kind, x, y, size, color, strokeWidth);
    }

    public static void DrawIcon(
        IDrawingContext ctx,
        IconKind kind,
        float x,
        float y,
        float size,
        Color color,
        float strokeWidth = IconPainter.DefaultStrokeWidth
    )
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;

        var scale = size / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);

        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            strokeWidth * scale,
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }
}

public partial class TreeView : Control, IFrameTickable, IScrollable
{
    public TreeView()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<TreeNode> _flatNodes = [];

    // Parent flat-index per flat node (-1 for roots); drives indent-guide ancestry.
    private readonly List<int> _flatParent = [];

    // Flat-list index of each visible node, keyed by reference — the O(1) inverse of _flatNodes,
    // rebuilt with it. Keeps per-frame/per-input lookups (focus outline, selection, keyboard
    // navigation, hosted-drag, rename, drop) O(1) instead of a linear _flatNodes.IndexOf scan, so
    // painting/input cost tracks the visible window rather than the total node count.
    private readonly Dictionary<TreeNode, int> _flatIndex = new(ReferenceEqualityComparer.Instance);
    private TreeNode? _selectedNode;
    private int _hoveredIndex = -1;

    // The node behind _hoveredIndex. A rebuild renumbers the flat list, so the index alone would
    // silently name a different node; the reference is what HoveredNodeChanged reports.
    private TreeNode? _hoveredNode;
    private readonly SmoothScroller _scroller = new();
    private int _contentHeight;
    private readonly ScrollbarPainter _scrollbar = new();
    private Layout.Rectangle _scrollbarTrack;

    // The folder currently sliding open or shut, whose chevron turns with the reveal. One at a time.
    private TreeNode? _animNode;
    private readonly TreeReveal _reveal = new();

    // Loading-spinner rotation, shared by every visible node with IsLoading set.
    private float _spinAngle;
    private bool _anyLoading;

    private const int WheelLinesPerDetent = 3;
    private const int LineScrollAmount = 20;
    private const int ArrowAreaSize = 16;
    private const int IconSize = 16;

    // data.md TreeView row layout: "16px node icon -> SpacingSm gap -> Body (13px) label".
    private static int IconGap => Tokens.SpacingSm;

    [ThemeExempt(
        "spec is silent on the label-to-trailing-decoration gap (data.md only right-aligns the count); 6 sits in "
            + "the trailing-accessory fine-geometry family the specs themselves use (TabControl close 6px, ToolBar "
            + "separator 6px inset) — snapping it to a scale token would be an unspecced visual change"
    )]
    private const int DecorationGap = 6;
    private const int BadgePadH = 6;

    // Last pointer position in control-content coordinates (drives hover-action chips + context).
    private int _mouseX = -1;
    private int _mouseY = -1;

    // Hover-action hit zones rebuilt each paint, in control-content coordinates.
    private readonly List<(TreeNode Node, TreeNodeAction Action, Layout.Rectangle Rect)> _actionRects = [];

    // Rows whose name or description the last paint cut short (or hid); the row tooltip offers them whole.
    private readonly HashSet<TreeNode> _cutRows = new(ReferenceEqualityComparer.Instance);
    private RowTooltip? _rowTooltip;
    private TreeNode? _rowTooltipNode;

    internal Tooltip? RowTooltipForTest => _rowTooltip;

    /// <summary>
    /// Test seam: lets the row tooltip attach without a window, opening without one
    /// (<see cref="Popover.HwndFreeOpenForTest"/>). Without it the tooltip attaches only to a tree in a shown window,
    /// so no other test can open a popup by hovering a cut row while another test's tooltip is warm.
    /// </summary>
    internal bool RowTooltipWithoutWindowForTest { get; set; }

    internal int ScrollOffsetForTest => _scroller.Offset;
    internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;
    internal bool IsArrowAnimatingForTest => _reveal.IsLive;
    internal bool IsRevealLiveForTest => _reveal.IsLive;
    internal float RevealProgressForTest => _reveal.Progress;
    internal int HoveredIndexForTest => _hoveredIndex;

    internal float ChevronAngleForTest(TreeNode node) => ChevronAngle(node);

    internal void ToggleNodeForTest(TreeNode node, bool animate) => ToggleExpand(node, animate);

    internal bool HasLoadingNodeForTest => _anyLoading;

    internal void RebuildForTest() => RebuildFlatList();

    internal int IndexOfFlatForTest(TreeNode node) => IndexOfFlat(node);

    internal void ToggleNodeForTest(TreeNode node) => ToggleExpand(node);

    public List<TreeNode> Nodes { get; } = [];

    public TreeNode? SelectedNode
    {
        get => _selectedNode;
        set => SelectOnly(value);
    }

    public int IndentSize { get; set; } = 20;

    /// <summary>
    /// Leading inset before a row's first glyph, on top of its depth indent. Unlike
    /// <see cref="Control.Padding"/> — which the box model applies to PAINTING only, while this
    /// control hit-tests against its own left edge — this shifts paint and hit-testing together, so
    /// the chevron stays clickable where it is drawn. Row backgrounds are untouched: they still span
    /// the full width, which is what a flush, edge-to-edge tree needs.
    /// </summary>
    public int ContentIndent { get; set; }

    /// <summary>
    /// Where a row at <paramref name="level"/> starts its column stack. The single origin every
    /// painter and hit-test resolves through, so the two can never disagree about where the chevron,
    /// the checkbox or the content begins.
    /// </summary>
    private int IndentFor(int level) => ContentIndent + level * IndentSize;

    public int NodeHeight { get; set; }

    /// <summary>Rows without an explicit <see cref="NodeHeight"/> follow the theme's list row height. Defaults to false.</summary>
    public bool UseListRowHeight { get; set; }

    /// <summary>
    /// The pixel height of one row: the explicit <see cref="NodeHeight"/>, else the theme's list row height when
    /// <see cref="UseListRowHeight"/> is set, else the theme control height.
    /// </summary>
    public int ItemHeight =>
        NodeHeight > 0 ? NodeHeight
        : UseListRowHeight ? Tokens.ListRowHeight
        : Tokens.ControlHeight;

    internal int RowHeightForTest => ItemHeight;

    /// <summary>Draw vertical 1px guides at each ancestor depth, with the selected branch highlighted.</summary>
    public bool ShowIndentGuides { get; set; } = true;

    /// <summary>
    /// How the current (primary) selected node is called out, on top of the constant
    /// <see cref="ThemeTokens.SelectionFill"/> every selected row paints. Default
    /// <see cref="TreeSelectionStyle.Outlined"/> matches the framework's original look.
    /// </summary>
    public TreeSelectionStyle SelectionStyle { get; set; } = TreeSelectionStyle.Outlined;

    /// <summary>
    /// Semantic colour for the selection fill and, where <see cref="SelectionStyle"/> paints a
    /// current-node cue, that cue too — the <see cref="TreeSelectionStyle.Outlined"/> stroke and the
    /// <see cref="TreeSelectionStyle.LeftIndicator"/> bar both switch from the neutral
    /// <see cref="ThemeTokens.BorderFocus"/>/<see cref="ThemeTokens.Primary"/> to the variant's
    /// <c>ColorSet.Base</c>. The two axes compose: <see cref="SelectionStyle"/> picks the cue's SHAPE,
    /// this picks its COLOUR. Default (and <see cref="SemanticVariant.Custom"/>, which resolves no
    /// <c>ColorSet</c>) keep the original neutral look byte-for-byte.
    /// </summary>
    public SemanticVariant SelectionVariant { get; set; } = SemanticVariant.Default;

    /// <summary>
    /// Keep the current-node cue (<see cref="SelectionStyle"/>'s outline/bar) drawn while the tree
    /// lacks focus, instead of hiding it. The constant <see cref="ThemeTokens.SelectionFill"/> alone is
    /// a translucent tint (Primary.Base at low alpha over the surface) that reads at roughly 1.16:1
    /// contrast — well under the 3:1 guideline for a colour-only state cue — so a consumer whose
    /// current selection must stay legible once focus moves elsewhere (e.g. a file tree tracking which
    /// document is open in an editor pane) opts in here. The unfocused cue itself renders
    /// de-emphasised — <see cref="ThemeTokens.Border"/> in place of <see cref="ThemeTokens.BorderFocus"/>
    /// for the Outlined stroke, same for the LeftIndicator bar in place of <see cref="ThemeTokens.Primary"/>
    /// — unless <see cref="SelectionVariant"/> resolves an explicit colour, which then applies regardless
    /// of focus (an intentional semantic colour, not the neutral default this dims). Default false: every
    /// other <see cref="TreeView"/> consumer keeps today's focus-gated behaviour unchanged.
    /// </summary>
    public bool ShowCurrentNodeCueUnfocused { get; set; }

    public Action<IDrawingContext, TreeViewItemContext>? ItemTemplate { get; set; }

    public event Action<TreeNode>? SelectionChanged;

    /// <summary>
    /// Raised when the vertical scroll offset actually changes. A consumer that materializes per-row
    /// resources from <see cref="FirstVisibleIndex"/>/<see cref="LastVisibleIndex"/> has no other way
    /// to learn that its window moved — the tree owns its scroller and otherwise only invalidates.
    /// </summary>
    public event Action? ScrollChanged;

    /// <summary>Raised before a node expands, so a consumer can lazily populate its children.</summary>
    public event Action<TreeNode>? NodeExpanding;
    public event Action<TreeNode>? NodeExpanded;
    public event Action<TreeNode>? NodeCollapsed;

    /// <summary>
    /// Raised on a right-click. The node under the cursor (or <c>null</c> when the click misses every
    /// row) is selected first, then passed to the handler so a host can show a context menu.
    /// </summary>
    public event Action<TreeNode?>? NodeRightClicked;

    /// <summary>
    /// Raised for a key press after the built-in navigation handling, carrying the Win32 virtual-key
    /// code. Lets a host add shortcuts (e.g. F2 to rename, Delete to remove) without subclassing.
    /// </summary>
    public event Action<int>? KeyPressed;

    /// <summary>Raised when a left press lands on a row's body, whether or not it changed the selection (a click on the
    /// row that is already selected still raises it). A click on the chevron or a checkbox does not.</summary>
    public event Action<TreeNode>? NodeClicked;

    /// <summary>Raised when a leaf node is activated (double-clicked or Enter). Folders toggle instead, unless
    /// <see cref="EnterActivatesParents"/> is set.</summary>
    public event Action<TreeNode>? NodeActivated;

    /// <summary>Enter activates a row with children too instead of toggling it, for a tree whose every row is a
    /// destination (an outline). The arrow keys and the chevron still expand and collapse; a double-click still toggles.</summary>
    public bool EnterActivatesParents { get; set; }

    private const long DoubleClickMs = 500;
    private long _lastClickTicks;
    private TreeNode? _lastClickNode;

    protected override string GetWindowClassName() => "DarkraiseTreeView";

    // ── Scroll metrics & wheel routing (themed, app-rendered scrollbar) ──
    // The tree paints its own scrollbar thumb in OnPaintContent and consumes the wheel through
    // IScrollable (routed by the Window in visual-node mode), matching DataGrid/ListBox. It does
    // NOT use the native WS_VSCROLL bar, which Windows paints outside the Direct2D theme.

    private int ViewHeight => Math.Max(0, Height - 2 * BorderInset);

    private int BorderInset => ShowBorder ? 1 : 0;

    // _contentHeight stays the settled height; while a folder slides, the rows below it sit Shift away
    // from it, so the range, the thumb and every clamp use the visual height instead.
    private int VisualContentHeight => _contentHeight + _reveal.Shift(ItemHeight);

    private int MaxScroll => Math.Max(0, VisualContentHeight - ViewHeight);

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        SettleReveal();
        if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
            return false;

        // A high-resolution wheel — every precision touchpad, and a free-spin mouse — reports
        // fractions of a WHEEL_DELTA detent. Dividing in integers first floors those to zero pixels,
        // which makes ScrollByPixels report nothing moved and this report the wheel unconsumed, so the
        // Window walks straight past the tree to an ancestor and the list never scrolls at all.
        // ScrollViewer already scales in floating point for the same reason.
        int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount);
        if (!_scroller.ScrollByPixels(scrollAmount, MaxScroll))
            return false;
        RaiseScrollChangedIfMoved();
        CancelRename();
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        return true;
    }

    // ── Virtualization ──
    // The tree realizes only the rows inside the viewport: OnPaintContent paints the flat range
    // [FirstVisibleIndex, LastVisibleIndex] and skips everything else, and per-frame/per-input index
    // lookups go through the O(1) _flatIndex map — so a paint or a keystroke costs O(visible rows),
    // independent of the total node count. The only per-row retained UI object is opt-in
    // TreeNode.HostedContent, realized lazily the first time its row scrolls into view.

    /// <summary>
    /// Flat-list index of the first row currently within the viewport, or -1 when the tree is empty.
    /// With <see cref="LastVisibleIndex"/> this is the realized (painted) row window.
    /// </summary>
    public int FirstVisibleIndex =>
        _flatNodes.Count == 0 ? -1 : Math.Clamp(_scroller.Offset / ItemHeight, 0, _flatNodes.Count - 1);

    /// <summary>
    /// Flat-list index of the last row currently within the viewport, or -1 when the tree is empty.
    /// With <see cref="FirstVisibleIndex"/> this is the realized (painted) row window.
    /// </summary>
    public int LastVisibleIndex =>
        _flatNodes.Count == 0 ? -1 : Math.Clamp((_scroller.Offset + ViewHeight) / ItemHeight, 0, _flatNodes.Count - 1);

    /// <summary>How many rows the flattened (expansion-aware) list holds. The upper bound for
    /// <see cref="FirstVisibleIndex"/>/<see cref="LastVisibleIndex"/>, which are meaningless to an
    /// outside caller without it.</summary>
    public int VisibleNodeCount => _flatNodes.Count;

    /// <summary>The node at a flattened index, or null when the index is out of range. Lets a consumer
    /// resolve the visible row window to the nodes it covers — the tree has no per-row release
    /// callback, so a consumer holding per-row resources has to diff that window itself.</summary>
    public TreeNode? VisibleNodeAt(int flatIndex) =>
        flatIndex >= 0 && flatIndex < _flatNodes.Count ? _flatNodes[flatIndex] : null;

    private int _lastRaisedOffset;

    // The offset is an eased sample of the clock, so it keeps moving for as long as a gesture is in
    // flight and this is reached on many frames per gesture. Raising only on a real change keeps a
    // consumer's handler off the per-frame path.
    private void RaiseScrollChangedIfMoved()
    {
        int offset = _scroller.Offset;
        if (offset == _lastRaisedOffset)
            return;
        _lastRaisedOffset = offset;
        ScrollChanged?.Invoke();
        HideTrimmedTooltip();
        RefreshHoverAfterScroll();
    }

    // A scroll moves rows under a still pointer with no mouse move to say so. _mouseX/_mouseY survive a
    // leave, so IsPointerWithin is what stops a pointer that already left from hovering a phantom row.
    // After ScrollChanged, so a handler that closes on scroll sees the new row second.
    private void RefreshHoverAfterScroll()
    {
        if (!IsPointerWithin || _mouseY < 0 || _scrollbar.IsDragging || _scrollbar.IsHovered)
            return;
        SetHoveredIndex(FlatIndexAtY(_mouseY));
    }

    /// <summary>
    /// Raised when the node under the pointer changes: the pointer moved onto another row, off every
    /// row or out of the tree (null), a scroll moved a different row under a pointer still inside the
    /// tree, or a rebuild removed the hovered node (null, raised once the rebuild has finished and the
    /// scroll is clamped). Never for a move within one row. A rebuild
    /// that only renumbers the hovered node is silent. A scroll's change is raised after its
    /// <see cref="ScrollChanged"/>, and can be raised from inside paint.
    /// </summary>
    public event Action<TreeNode?>? HoveredNodeChanged;

    /// <summary>
    /// The row of <paramref name="node"/> in this control's own coordinates under the current scroll
    /// and folder slide — the space <see cref="Popover.AnchorRect"/> takes. Null when the node is not
    /// in the flattened list or its row lies wholly outside the viewport.
    /// </summary>
    public Layout.Rectangle? RowBounds(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        int index = IndexOfFlat(node);
        if (index < 0)
            return null;
        int border = BorderInset;
        int itemHeight = ItemHeight;
        int y = border + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
        if (y + itemHeight <= border || y >= border + ViewHeight)
            return null;
        return new Layout.Rectangle(border, y, Math.Max(0, Width - 2 * border), itemHeight);
    }

    private void SetHoveredIndex(int index)
    {
        var node = index >= 0 && index < _flatNodes.Count ? _flatNodes[index] : null;
        int resolved = node is null ? -1 : index;
        if (resolved != _hoveredIndex)
        {
            _hoveredIndex = resolved;
            Invalidate();
        }
        if (ReferenceEquals(node, _hoveredNode))
            return;
        _hoveredNode = node;
        HoveredNodeChanged?.Invoke(node);
        SyncRowTooltip();
    }

    /// <summary>
    /// Points the row tooltip at the hovered row when the last paint cut its name or its description: the tooltip
    /// holds the whole name and, on a second line, the whole description. Another row attaches it again, since an
    /// open popup never reads its text again; a row shown whole, or no row, detaches it.
    /// </summary>
    private void SyncRowTooltip()
    {
        bool hosted = RowTooltipWithoutWindowForTest || FindOwnerWindow() is { Handle: not 0 };
        // A tree with ShowsTrimmedTooltips shows the node's own tooltip instead: one tip per row.
        TreeNode? node =
            hosted && Enabled && !_showsTrimmedTooltips && _hoveredNode is { } hovered && _cutRows.Contains(hovered)
                ? hovered
                : null;
        if (node is null)
        {
            if (_rowTooltip is not null)
                _rowTooltip.Target = null;
            _rowTooltipNode = null;
            return;
        }

        string text = string.IsNullOrEmpty(node.Description) ? node.Text : $"{node.Text}\n{node.Description}";
        _rowTooltip ??= new RowTooltip { HwndFreeOpenForTest = RowTooltipWithoutWindowForTest };
        if (ReferenceEquals(_rowTooltip.Target, this) && ReferenceEquals(_rowTooltipNode, node) && _rowTooltip.Text == text)
            return;

        _rowTooltipNode = node;
        _rowTooltip.Text = text;
        _rowTooltip.Target = this;
        _rowTooltip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
    }

    // Closes without the leave fade: a tooltip opened again while its window fades out would reuse that window, at
    // the previous row's place and width.
    private sealed class RowTooltip : Tooltip
    {
        protected override bool AnimateTransitions => false;
    }

    /// <summary>
    /// Scroll the viewport the minimum distance needed to bring <paramref name="node"/> fully into
    /// view. No-op when the node is not in the flattened (visible) list — expand its ancestors first.
    /// </summary>
    public void ScrollIntoView(TreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        EnsureVisible(node);
    }

    // ── Box Model ──

    /// <summary>
    /// When false, the tree draws no border or surface fill and blends into its parent
    /// panel (a flush, VS Code "Explorer" look). Defaults to true (bordered card).
    /// </summary>
    public bool ShowBorder { get; set; } = true;

    // D-27 (data.md): the frame is 1px Border at RadiusLg; focus is expressed ONLY by the §6
    // keyboard ring — a mouse click must not recolor the whole frame.
    protected override BoxStyle ComputeBoxStyle() =>
        ShowBorder
            ? new BoxStyle
            {
                Background = Tokens.SurfaceBase,
                BorderColor = Tokens.Border,
                BorderWidth = 1f,
                Radius = new CornerRadius(Tokens.RadiusLg),
                FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
            }
            : new BoxStyle { Background = Color.Transparent, FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null };

    // Inner radius of the rounded border, for clipping content/foreground so rows never spill past
    // the corners. RadiusLg minus the 1px border; 0 (square) when borderless. Mirrors ListBox/DataGrid.
    private float InnerClipRadius => ShowBorder ? Math.Max(Tokens.RadiusLg - 1f, 0f) : 0f;

    private bool _alignTrailingColumns;

    /// <summary>
    /// When true, trailing decorations are laid out in fixed, reserved columns keyed by
    /// <see cref="TreeDecoration.Column"/> instead of being packed against the right edge. Each
    /// column is sized to its widest content across the flattened nodes; a node missing a column
    /// still reserves that column's width, so badges, counts, and labels line up across rows.
    /// Column widths are measured once and cached until the flat list rebuilds, so a consumer that
    /// mutates a node's <see cref="TreeNode.TrailingDecorations"/> in place should trigger a node
    /// refresh (e.g. <see cref="RefreshNodes"/>) to force re-measurement. Default false (legacy
    /// packed layout).
    /// </summary>
    public bool AlignTrailingColumns
    {
        get => _alignTrailingColumns;
        set
        {
            if (_alignTrailingColumns == value)
                return;
            _alignTrailingColumns = value;
            _trailingColWidths = null;
            Invalidate();
        }
    }

    // Per-column max content width across the flattened nodes, index = TreeDecoration.Column.
    // Cached; invalidated whenever the flat list rebuilds or AlignTrailingColumns changes.
    private List<int>? _trailingColWidths;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (_flatNodes.Count == 0 && Nodes.Count > 0)
            RebuildFlatList();

        if (_flatNodes.Count == 0)
            return;

        _scroller.ClampTo(MaxScroll);
        // Backstop for the offset moves that reach paint without a frame tick first — a keyboard
        // scroll, a scrollbar stepper, or content shrinking under the current offset.
        RaiseScrollChangedIfMoved();

        var w = contentArea.Width;
        var h = contentArea.Height;
        var itemHeight = ItemHeight;

        // Clip to the content area, rounded to the inner border curve so row fills near the top/bottom
        // corners don't poke past the rounded border (square SetClip would spill — see ListBox 2026-06-16).
        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(contentArea.X, contentArea.Y, w, h, new CornerRadius(InnerClipRadius));

        bool overflowing = VisualContentHeight > h;
        int reserve = overflowing ? ScrollbarPainter.StripWidth : 0;
        (int firstVisible, int lastVisible) = RowWindow.Compute(_scroller.Offset, h, itemHeight, _flatNodes.Count);

        // Hover-action hit zones are rebuilt every paint (only hovered rows contribute).
        _actionRects.Clear();
        _cutRows.Clear();

        // The selected branch (for the active indent-guide highlight).
        int selIndex = IndexOfFlat(_selectedNode);
        int selLevel = selIndex >= 0 ? _flatNodes[selIndex].Level : -1;

        bool anyLoading = false;

        IReadOnlyList<int>? trailingCols = null;
        if (AlignTrailingColumns)
            trailingCols = _trailingColWidths ??= ComputeTrailingColumns(ctx) ?? [];

        if (_reveal.IsLive)
        {
            firstVisible = Math.Max(0, firstVisible - _reveal.Count);
            lastVisible = Math.Min(_flatNodes.Count - 1, lastVisible + _reveal.Count);
        }
        int bandTop = contentArea.Y + _reveal.BandTop(itemHeight) - _scroller.Offset;
        int bandBottom = bandTop + _reveal.BandHeight(itemHeight);

        for (int i = firstVisible; i <= lastVisible && i < _flatNodes.Count; i++)
        {
            int nodeY = contentArea.Y + _reveal.RowTop(i, itemHeight) - _scroller.Offset;
            if (nodeY + itemHeight <= contentArea.Y || nodeY >= contentArea.Y + h)
                continue;
            if (_reveal.IsInBand(i))
            {
                if (nodeY >= bandBottom)
                    continue;
                var band = ctx.SaveState();
                ctx.SetClip(contentArea.X, bandTop, w, bandBottom - bandTop);
                anyLoading |= PaintRow(ctx, _flatNodes[i], i, nodeY, contentArea, reserve, selIndex, selLevel, trailingCols);
                ctx.RestoreState(band);
                continue;
            }
            anyLoading |= PaintRow(ctx, _flatNodes[i], i, nodeY, contentArea, reserve, selIndex, selLevel, trailingCols);
        }

        // A collapse took its rows out of the list already; they are painted from the snapshot inside the
        // band while it shrinks.
        if (_reveal.IsLive && !_reveal.Expanding && bandBottom > bandTop)
        {
            var band = ctx.SaveState();
            ctx.SetClip(contentArea.X, bandTop, w, bandBottom - bandTop);
            for (int j = 0; j < _reveal.Departed.Count; j++)
            {
                int y = bandTop + j * itemHeight;
                if (y >= bandBottom || y >= contentArea.Y + h)
                    break;
                if (y + itemHeight <= contentArea.Y)
                    continue;
                anyLoading |= PaintRow(ctx, _reveal.Departed[j], -1, y, contentArea, reserve, selIndex, selLevel, trailingCols);
            }
            ctx.RestoreState(band);
        }

        // Keep the loading spinner animating while any visible node loads.
        _anyLoading = anyLoading;
        if (anyLoading)
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);

        // Themed scrollbar thumb — drawn by the app so it follows the active theme tokens (the
        // native WS_VSCROLL bar is not used). Mirrors DataGrid/ListBox.
        if (overflowing)
        {
            _scrollbarTrack = new Layout.Rectangle(
                contentArea.X + w - ScrollbarPainter.StripWidth,
                contentArea.Y,
                ScrollbarPainter.StripWidth,
                h
            );
            _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, VisualContentHeight, h, Tokens);
            if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                Invalidate();
        }

        ctx.RestoreState(state);

        // A resize can cut or uncut the row under a resting pointer.
        SyncRowTooltip();
    }

    /// <returns>Whether the row shows a loading spinner.</returns>
    private bool PaintRow(
        IDrawingContext ctx,
        TreeNode node,
        int flatIndex,
        int nodeY,
        Layout.Rectangle contentArea,
        int reserve,
        int selIndex,
        int selLevel,
        IReadOnlyList<int>? trailingCols
    )
    {
        var w = contentArea.Width;
        var itemHeight = ItemHeight;
        int indent = IndentFor(node.Level);
        // Every member of the selected set paints the fill (multi-select shows them all), not just
        // the primary/current node — that additionally gets the focus outline in OnPaintForeground.
        bool isSelected = node.IsSelected;
        bool isHovered = flatIndex >= 0 && flatIndex == _hoveredIndex;

        // Row background: the hover step paints first (beneath), then the constant SelectionFill
        // composites on top — hover is no longer mutually exclusive with selection (data.md: "hover
        // paints its neutral surface step beneath the constant fill"). The pill stays SelectionFill
        // regardless of focus (TreeView keeps its accent when unfocused). Fills are rounded with
        // SelectionRadius so they match the cursor outline.
        if (isHovered && Enabled)
            ctx.FillRoundedRect(contentArea.X, nodeY, w - reserve, itemHeight, SelectionRadius, Tokens.Surface2);
        if (isSelected)
        {
            // SelectionVariant recolours the shared 14% recipe (T-2.6); Default/Custom resolve no
            // ColorSet and fall back to the constant SelectionFill, keeping the neutral look intact.
            var fill = SelectionVariant.Colors(Tokens) is { } variantSet
                ? ThemeTokens.SelectionFillFor(variantSet)
                : Tokens.SelectionFill;
            ctx.FillRoundedRect(contentArea.X, nodeY, w - reserve, itemHeight, SelectionRadius, fill);
        }

        // Indent guides: a vertical line per ancestor depth; the selected branch is highlighted.
        if (ShowIndentGuides && node.Level > 0)
        {
            for (int d = 0; d < node.Level; d++)
            {
                // Snapped to a pixel centre for the same reason every other hairline is: a 1px
                // stroke on an integer axis straddles two pixel columns at half coverage each and
                // reads as a soft 2px rail. It cannot go through ThemeRenderer.DrawDivider, which owns
                // its colour, because the selected branch's guide is highlighted.
                float gx = ThemeRenderer.SnapToPixelCentre(contentArea.X + IndentFor(d) + ArrowAreaSize / 2);
                bool active =
                    flatIndex >= 0
                    && selIndex >= 0
                    && d < selLevel
                    && AncestorAtDepth(flatIndex, d) == AncestorAtDepth(selIndex, d);
                ctx.DrawLine(gx, nodeY, gx, nodeY + itemHeight, active ? Tokens.BorderHover : Tokens.Border, 1f);
            }
        }

        // Expand/collapse arrow (or a spinner while the node loads its children).
        if (node.ShowsExpander || node.IsLoading)
            DrawArrow(ctx, contentArea.X + indent, nodeY, itemHeight, node);

        // Checkbox column (when enabled): drawn between the expander and the content; the content
        // shifts right by a fixed column for every node so labels stay aligned even where the box
        // is suppressed (a non-checkable node reserves the space but paints no glyph).
        if (ShowCheckBoxes)
            DrawNodeCheckBox(ctx, node, contentArea.X + CheckBoxX(indent), nodeY, itemHeight);
        int contentX = contentArea.X + NodeContentX(node);

        // Node content — precedence: per-node paint hook → global template → structured.
        int contentW = contentArea.X + w - contentX - 4 - reserve;
        var bounds = new Layout.Rectangle(contentX, nodeY, contentW, itemHeight);

        if (node.HostedContent is not null)
        {
            // A departed row's hosted control was pruned with the rebuild; realizing it again for a few
            // frames of a shrinking band would only churn it.
            if (flatIndex >= 0)
                RenderHostedNode(ctx, node, bounds);
        }
        else if (node.PaintContent is not null)
            node.PaintContent(ctx, BuildItemContext(node, bounds, isSelected, isHovered));
        else if (ItemTemplate is not null)
            ItemTemplate(ctx, BuildItemContext(node, bounds, isSelected, isHovered));
        else
            PaintStructuredContent(ctx, node, bounds, isHovered, isSelected, trailingCols);

        return node.IsLoading;
    }

    private static float SelectionRadius => Tokens.RadiusSm;

    // Current-node cue: by default a 1px BorderFocus rounded outline around the primary (current)
    // selected row, shown only while the tree has keyboard focus (IsFocusVisible: a click focuses the tree
    // without it, an arrow key turns it on, as the frame's ring) — other selected members (multi-select) show
    // the fill only, never their own cue (data.md: current ≠ selected in multi-select). SelectionStyle
    // swaps this cue: Filled paints none (the fill alone reads as current since only one outline-style
    // node exists per tree); LeftIndicator swaps the outline for a Primary.Base bar. SelectionVariant is
    // the orthogonal colour axis — a resolved ColorSet tints whichever cue SelectionStyle chose (outline
    // or bar) to match the recoloured fill; Default leaves both neutral. Painted in the foreground pass
    // so it sits above the row fill and content. Mirrors DataGrid's focus outline.
    // ShowCurrentNodeCueUnfocused widens the "shown only while focused" gate to include an opted-in
    // unfocused draw, de-emphasised to the neutral Border/Primary fallback (see its own doc comment).
    protected internal override void OnPaintForeground(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);

        if (_dragging && _dropTarget is not null)
            PaintDropIndicator(ctx, contentArea);
        else if (DropHighlightNode is { } highlighted)
            DrawDropIndicator(ctx, contentArea, highlighted, TreeDropPosition.Into);

        // The rename editor renders above the row content through the host's slot — the hosted
        // TextBox draws its own themed box; the host paints no chrome of its own.
        bool renameOpen = _renaming && _renameHost is { IsOpen: true };
        bool currentNodeCue =
            (IsFocusVisible || ShowCurrentNodeCueUnfocused)
            && _selectedNode is not null
            && SelectionStyle != TreeSelectionStyle.Filled;
        if (!renameOpen && !currentNodeCue)
            return;

        var state = ctx.SaveState();
        ctx.SetClipRoundedRect(
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            new CornerRadius(InnerClipRadius)
        );

        if (currentNodeCue)
        {
            int index = IndexOfFlat(_selectedNode);
            var itemHeight = ItemHeight;
            int nodeY = contentArea.Y + _reveal.RowTop(index, itemHeight) - _scroller.Offset;
            bool visible = nodeY + itemHeight > contentArea.Y && nodeY < contentArea.Y + contentArea.Height;
            if (index >= 0 && visible)
            {
                int reserve = VisualContentHeight > contentArea.Height ? ScrollbarPainter.StripWidth : 0;
                if (SelectionStyle == TreeSelectionStyle.Outlined)
                {
                    // Follows SelectionVariant: a resolved ColorSet tints the outline to match the fill;
                    // Default/Custom keep the neutral focus ring.
                    var strokeColor =
                        SelectionVariant.Colors(Tokens) is { } variantSet ? variantSet.Base
                        : IsFocusVisible ? Tokens.BorderFocus
                        : Tokens.Border;
                    ctx.DrawRoundedRect(
                        contentArea.X,
                        nodeY,
                        contentArea.Width - reserve,
                        itemHeight,
                        SelectionRadius,
                        strokeColor,
                        1f
                    );
                }
                else // LeftIndicator
                {
                    DrawSelectionIndicatorBar(ctx, contentArea.X, nodeY, itemHeight);
                }
            }
        }

        if (renameOpen)
            _renameHost!.Paint(ctx);

        ctx.RestoreState(state);
    }

    // The bar is inset vertically by SelectionRadius so its square top/bottom corners clear the
    // fill's own rounding instead of poking a nub past it. Follows SelectionVariant like the Outlined
    // stroke it replaces: a resolved ColorSet swaps the neutral Primary.Base for the variant's Base.
    // De-emphasises to Border when the cue is showing unfocused (ShowCurrentNodeCueUnfocused), same as
    // the Outlined stroke.
    private void DrawSelectionIndicatorBar(IDrawingContext ctx, int x, int nodeY, int itemHeight)
    {
        float barWidth = Tokens.SpacingXs;
        float inset = SelectionRadius;
        var barColor =
            SelectionVariant.Colors(Tokens) is { } variantSet ? variantSet.Base
            : IsFocusVisible ? Tokens.Primary.Base
            : Tokens.Border;
        ctx.FillRoundedRect(x, nodeY + inset, barWidth, itemHeight - inset * 2, barWidth / 2f, barColor);
    }

    private TreeViewItemContext BuildItemContext(TreeNode node, Layout.Rectangle bounds, bool isSelected, bool isHovered) =>
        new()
        {
            Node = node,
            Bounds = bounds,
            IsSelected = isSelected,
            IsHovered = isHovered,
            IsFocused = IsFocused,
            Enabled = Enabled,
            Tokens = Tokens,
            MousePosition = isHovered ? (_mouseX - bounds.X, _mouseY - bounds.Y) : null,
        };

    // Paints the default node layout: leading icon, label, and a right-aligned trailing zone that
    // shows hover actions when the row is hovered, else the node's decorations.
    private void PaintStructuredContent(
        IDrawingContext ctx,
        TreeNode node,
        Layout.Rectangle content,
        bool isHovered,
        bool isSelected,
        IReadOnlyList<int>? trailingCols
    )
    {
        int cx = content.X;
        float cy = content.Y + content.Height / 2f;

        IconKind? icon = (node.IsExpanded ? node.ExpandedIcon : null) ?? node.Icon;
        if (icon is { } kind)
        {
            var iconColor = node.IconColor ?? node.Foreground ?? Tokens.Foreground;
            IconPainter.Stroke(ctx, kind, cx, cy - IconSize / 2f, IconSize, iconColor);
            cx += IconSize + IconGap;
        }

        int trailingLeft = content.X + content.Width;
        if (isHovered && node.Actions.Count > 0)
        {
            trailingLeft = PaintActions(ctx, node, content, isSelected);
            if (trailingCols is { Count: > 0 })
                trailingLeft = Math.Min(trailingLeft, TrailingBlockLeft(content, trailingCols));
        }
        else if (trailingCols is { Count: > 0 })
            trailingLeft = PaintAlignedDecorations(ctx, node, content, trailingCols);
        else if (node.TrailingDecorations.Count > 0)
            trailingLeft = PaintDecorations(ctx, node, content);

        bool hasTrailing = trailingLeft < content.X + content.Width;
        int labelW = Math.Max(0, trailingLeft - cx - (hasTrailing ? DecorationGap : 0));
        var textColor = node.Foreground ?? Tokens.Foreground;
        float textW = ThemeRenderer
            .MeasureText(ctx, node.Text, Tokens.FontSizeMd, Tokens.FontWeightNormal, italic: node.Italic)
            .Width;
        if (!string.IsNullOrEmpty(node.Description))
        {
            // One spare pixel so a box exactly the text's measured width never trims its last glyph.
            int nameW = (int)MathF.Ceiling(textW) + 1;
            int descriptionX = cx + nameW + IconGap;
            int descriptionW = cx + labelW - descriptionX;
            // Narrower than a few characters and an ellipsis, a description reads as a stray glyph, not a hint.
            string least = node.Description.Length > 3 ? node.Description[..3] + "…" : node.Description;
            if (descriptionW < ThemeRenderer.MeasureText(ctx, least, Tokens.FontSizeMd, Tokens.FontWeightNormal).Width)
                _cutRows.Add(node); // the description is not shown at all
            else
            {
                if (
                    ThemeRenderer.MeasureText(ctx, node.Description, Tokens.FontSizeMd, Tokens.FontWeightNormal).Width
                    > descriptionW
                )
                    _cutRows.Add(node);
                ThemeRenderer.DrawText(
                    ctx,
                    node.Description,
                    Tokens.ForegroundMuted,
                    descriptionX,
                    content.Y,
                    descriptionW,
                    content.Height,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1,
                    trim: true
                );
                labelW = nameW;
            }
        }
        // A cut name is offered whole by the row tooltip, or by the node's own with ShowsTrimmedTooltips.
        node.IsTextTrimmed = textW > labelW;
        if (node.IsTextTrimmed)
            _cutRows.Add(node);
        ThemeRenderer.DrawText(
            ctx,
            node.Text,
            textColor,
            cx,
            content.Y,
            labelW,
            content.Height,
            Tokens.FontSizeMd,
            Tokens.FontWeightNormal,
            hAlign: 0,
            vAlign: 1,
            trim: true,
            italic: node.Italic
        );
    }

    // Draws decorations right-to-left; returns the left edge they consumed.
    private static int PaintDecorations(IDrawingContext ctx, TreeNode node, Layout.Rectangle content)
    {
        int right = content.X + content.Width;
        for (int i = node.TrailingDecorations.Count - 1; i >= 0; i--)
        {
            int w = PaintDecoration(ctx, node.TrailingDecorations[i], right, content);
            right -= w + DecorationGap;
        }
        return right;
    }

    // Draws one decoration whose RIGHT edge sits at rightEdge; returns its drawn width.
    private static int PaintDecoration(IDrawingContext ctx, TreeDecoration d, int rightEdge, Layout.Rectangle content)
    {
        float cy = content.Y + content.Height / 2f;
        switch (d.Kind)
        {
            case TreeDecorationKind.Badge:
            {
                string text = d.Text ?? "";
                int w = (int)ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm).Width + BadgePadH * 2;
                int h = Math.Min(content.Height - 6, 18);
                int x = rightEdge - w;
                int y = content.Y + (content.Height - h) / 2;
                var set = d.Variant.Colors(Tokens);
                ctx.FillRoundedRect(x, y, w, h, h / 2f, set?.Base ?? Tokens.Surface3);
                ThemeRenderer.DrawText(
                    ctx,
                    text,
                    set?.Foreground ?? Tokens.Foreground,
                    x,
                    y,
                    w,
                    h,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightBold,
                    hAlign: 1,
                    vAlign: 1
                );
                return w;
            }
            case TreeDecorationKind.Glyph:
            {
                int x = rightEdge - IconSize;
                if (d.Glyph is { } g)
                    IconPainter.Stroke(ctx, g, x, cy - IconSize / 2f, IconSize, d.Color ?? Tokens.ForegroundMuted);
                return IconSize;
            }
            default: // Text
            {
                string text = d.Text ?? "";
                int w = (int)ThemeRenderer.MeasureText(ctx, text, Tokens.FontSizeSm).Width;
                int x = rightEdge - w;
                ThemeRenderer.DrawText(
                    ctx,
                    text,
                    d.Color ?? Tokens.ForegroundMuted,
                    x,
                    content.Y,
                    w,
                    content.Height,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
                return w;
            }
        }
    }

    // Widest content per trailing column across all flattened nodes (measurement mirrors PaintDecoration
    // exactly). Null when no node carries any trailing decoration.
    private List<int>? ComputeTrailingColumns(IDrawingContext ctx)
    {
        List<int>? widths = null;
        foreach (var node in _flatNodes)
        {
            foreach (var d in node.TrailingDecorations)
            {
                if (d.Column < 0)
                    continue;
                widths ??= [];
                while (widths.Count <= d.Column)
                    widths.Add(0);
                int w = MeasureDecoration(ctx, d);
                if (w > widths[d.Column])
                    widths[d.Column] = w;
            }
        }
        return widths;
    }

    // The drawn width of a decoration — identical to what PaintDecoration returns for each kind.
    private static int MeasureDecoration(IDrawingContext ctx, TreeDecoration d) =>
        d.Kind switch
        {
            TreeDecorationKind.Badge => (int)ThemeRenderer.MeasureText(ctx, d.Text ?? "", Tokens.FontSizeSm).Width
                + BadgePadH * 2,
            TreeDecorationKind.Glyph => IconSize,
            _ => (int)ThemeRenderer.MeasureText(ctx, d.Text ?? "", Tokens.FontSizeSm).Width,
        };

    // Left edge of the reserved trailing block — the same x for every row (the block is right-anchored
    // to the row's constant right edge), so labels clip uniformly.
    private static int TrailingBlockLeft(Layout.Rectangle content, IReadOnlyList<int> cols)
    {
        int total = 0;
        for (int c = 0; c < cols.Count; c++)
            total += cols[c];
        total += DecorationGap * Math.Max(0, cols.Count - 1);
        return content.X + content.Width - total;
    }

    // Paints this node's decorations into their reserved columns (right-aligned within each column);
    // returns the block's left edge for the label to clip to. Absent columns stay empty but reserved.
    private static int PaintAlignedDecorations(
        IDrawingContext ctx,
        TreeNode node,
        Layout.Rectangle content,
        IReadOnlyList<int> cols
    )
    {
        int blockLeft = TrailingBlockLeft(content, cols);
        int x = blockLeft;
        var colRight = new int[cols.Count];
        for (int c = 0; c < cols.Count; c++)
        {
            if (c > 0)
                x += DecorationGap;
            x += cols[c];
            colRight[c] = x;
        }
        foreach (var d in node.TrailingDecorations)
            if (d.Column >= 0 && d.Column < cols.Count)
                PaintDecoration(ctx, d, colRight[d.Column], content);
        return blockLeft;
    }

    // Draws hover actions right-to-left as icon chips, recording each hit zone; returns the left edge.
    private int PaintActions(IDrawingContext ctx, TreeNode node, Layout.Rectangle content, bool isSelected)
    {
        int right = content.X + content.Width;
        int chip = IconSize + 6;
        float cy = content.Y + content.Height / 2f;
        // The selected row's fill is Surface3-based, so the chip wash must step above it to stay visible.
        var chipHover = isSelected ? Tokens.BorderHover : Tokens.Surface3;
        for (int i = node.Actions.Count - 1; i >= 0; i--)
        {
            var a = node.Actions[i];
            int x = right - chip;
            var rect = new Layout.Rectangle(x, content.Y, chip, content.Height);
            _actionRects.Add((node, a, rect));

            bool over = _mouseX >= x && _mouseX < x + chip && _mouseY >= content.Y && _mouseY < content.Y + content.Height;
            if (over)
                ctx.FillRoundedRect(x, content.Y + (content.Height - chip) / 2f, chip, chip, Tokens.RadiusSm, chipHover);

            IconPainter.Stroke(ctx, a.Icon, x + (chip - IconSize) / 2f, cy - IconSize / 2f, IconSize, Tokens.ForegroundMuted);
            right = x - 2;
        }
        return right;
    }

    // Returns the hover action hit at (x, y), or null. Used to route a click before row selection.
    private (TreeNode Node, TreeNodeAction Action)? ActionAt(int x, int y)
    {
        foreach (var (node, action, rect) in _actionRects)
            if (x >= rect.X && x < rect.X + rect.Width && y >= rect.Y && y < rect.Y + rect.Height)
                return (node, action);
        return null;
    }

    private void DrawArrow(IDrawingContext ctx, int indent, int nodeY, int itemHeight, TreeNode node)
    {
        const float iconSize = 14f;
        float cx = indent + ArrowAreaSize / 2f;
        float cy = nodeY + itemHeight / 2f;

        // A loading node shows a spinning loader instead of the disclosure chevron.
        if (node.IsLoading)
        {
            IconPainter.Stroke(
                ctx,
                IconKind.LoaderCircle,
                cx - iconSize / 2f,
                cy - iconSize / 2f,
                iconSize,
                Tokens.ForegroundMuted,
                rotationDeg: _spinAngle
            );
            return;
        }

        // ChevronRight rotated 0° (collapsed) → 90° (expanded), turning with the reveal of a sliding folder.
        float angle = ChevronAngle(node);
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronRight,
            cx - iconSize / 2f,
            cy - iconSize / 2f,
            iconSize,
            Tokens.ForegroundMuted,
            rotationDeg: angle
        );
    }

    // ── Flattening ──

    private void RebuildFlatList()
    {
        if (RebuildFlatList(clamp: true, fromToggle: false))
            HoveredNodeChanged?.Invoke(null);
    }

    /// <param name="clamp">False only from <see cref="ToggleExpand"/>, which clamps after its reveal starts so
    /// the range it clamps to is the visual one.</param>
    /// <param name="fromToggle">A rebuild any other path asks for replaces the list a live reveal indexes, so
    /// it settles the reveal first.</param>
    /// <returns>Whether the hovered node left the list. The caller raises <see cref="HoveredNodeChanged"/>
    /// once the scroll is clamped, so a handler never reads a half-rebuilt tree.</returns>
    private bool RebuildFlatList(bool clamp, bool fromToggle)
    {
        if (!fromToggle)
            SettleReveal();
        // A structure change (expand/collapse/refresh/binding) invalidates any open rename position.
        CancelRename();

        _flatNodes.Clear();
        _flatParent.Clear();
        _flatIndex.Clear();
        _trailingColWidths = null;
        foreach (var node in Nodes)
            FlattenNode(node, 0, -1);

        bool hoverLost = false;
        if (_hoveredNode is not null)
        {
            int hovered = IndexOfFlat(_hoveredNode);
            hoverLost = hovered < 0;
            if (hoverLost)
                _hoveredNode = null;
            _hoveredIndex = hovered;
        }

        var effectiveHeight = ItemHeight;
        _contentHeight = _flatNodes.Count * effectiveHeight;
        if (clamp)
            ClampScroll();

        if (_hosted.Count > 0)
            PruneHostedControls();

        // When hosted in a scrolling container (e.g. a ScrollViewer in visual-node mode), the
        // content height just changed — ask the container to re-measure so its scroll range and
        // scrollbar track the new size. Without this, expanding a node grows the list but the
        // viewport can't scroll.
        //
        // The walk has to go past the immediate parent: arranging a parent that is itself an
        // unmeasured visual node does nothing, so a tree whose nodes grow inside a collapsed or
        // freshly-attached pane would keep the height it was first measured at forever.
        RequestHostLayout();
        Parent?.Invalidate();

        Invalidate();
        return hoverLost;
    }

    private void FlattenNode(TreeNode node, int level, int parentIndex)
    {
        node.Level = level;
        int myIndex = _flatNodes.Count;
        _flatNodes.Add(node);
        _flatParent.Add(parentIndex);
        _flatIndex[node] = myIndex;

        if (node.IsExpanded)
        {
            foreach (var child in node.Children)
                FlattenNode(child, level + 1, myIndex);
        }
    }

    /// <summary>O(1) flat-list index of <paramref name="node"/> (the inverse of <see cref="_flatNodes"/>), or -1 when it is not currently visible.</summary>
    private int IndexOfFlat(TreeNode? node) => node is not null && _flatIndex.TryGetValue(node, out var i) ? i : -1;

    /// <summary>Flat index of the ancestor of <paramref name="flatIndex"/> at <paramref name="depth"/>, or -1.</summary>
    private int AncestorAtDepth(int flatIndex, int depth)
    {
        int i = flatIndex;
        while (i >= 0 && _flatNodes[i].Level > depth)
            i = _flatParent[i];
        return i;
    }

    /// <summary>
    /// Call after modifying Nodes to refresh the visible list and repaint.
    /// </summary>
    public void RefreshNodes() => RebuildFlatList();

    // ── Message routing ──

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        return msg switch
        {
            NativeConstants.WM_MOUSEWHEEL => HandleMouseWheel(wParam),
            NativeConstants.WM_LBUTTONDBLCLK => HandleDoubleClick(lParam),
            _ => base.HandleMessage(msg, wParam, lParam),
        };
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        _mouseX = x;
        _mouseY = y;

        if (RouteHostedMouseMove(x, y))
            return;

        if (UpdateDrag(x, y))
            return;

        if (_scrollbar.IsDragging)
        {
            _scroller.SnapTo(Math.Clamp(_scrollbar.DragTo(_scrollbarTrack, x, y, VisualContentHeight, ViewHeight), 0, MaxScroll));
            RaiseScrollChangedIfMoved();
            Invalidate();
            return;
        }

        bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
        if (hoverChanged)
            Invalidate();

        int newHovered = -1;
        if (!_scrollbar.IsHovered)
        {
            newHovered = FlatIndexAtY(y);
        }

        if (newHovered != _hoveredIndex)
            SetHoveredIndex(newHovered);
        else if (newHovered >= 0 && newHovered < _flatNodes.Count && _flatNodes[newHovered].Actions.Count > 0)
            Invalidate(); // moving within a row that shows hover actions: keep the chip highlight live
        SyncTrimmedTooltip();

        Cursor =
            IsInsideRenameEditor(x, y) ? CursorType.IBeam
            : newHovered != -1 ? CursorType.Hand
            : CursorType.Arrow;
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_scrollbar.ClearHover())
            Invalidate();

        SetHoveredIndex(-1);
        SyncTrimmedTooltip();
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        SyncRowTooltip();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y) =>
        PressNode(button, x, y, ControlIsDown(), ShiftIsDown());

    /// <summary>
    /// The press path with its Ctrl/Shift state SUPPLIED rather than read from the Win32 key-state
    /// table, mirroring the shape <c>NodeGraph.PressCanvas</c> already has.
    ///
    /// <para>
    /// <b>Why the seam is here and not below it.</b> <see cref="SelectFromClickForTest"/> already takes
    /// explicit modifiers, but it enters past the hit-testing, the chevron and checkbox columns, the
    /// hosted-control routing and the drag arming — so a caller that needs a real click cannot use it,
    /// and every such caller inherited whatever modifiers the MACHINE had latched. <c>GetKeyState</c> is
    /// process-wide and set by real input from any process, so a headless test clicking one row saw two
    /// selected whenever anything on the desktop was holding Ctrl.
    /// </para>
    ///
    /// <para>
    /// <b>protected as well as internal</b>, unlike <see cref="ListBox.ClickRow"/>: a derived control in
    /// ANOTHER assembly overrides <see cref="OnMouseDown"/> to intercept its own row chrome and then
    /// needs this to finish the press deterministically, and internals are visible only to this
    /// framework's own test assembly. No default arguments, deliberately — a production caller states
    /// where its modifiers came from, and a test states what it means to press.
    /// </para>
    /// </summary>
    protected internal void PressNode(MouseButton button, int x, int y, bool ctrl, bool shift)
    {
        SettleReveal();
        base.OnMouseDown(button, x, y);

        // A painted rename editor has no visible HWND of its own, so its clicks arrive here rather
        // than at a native EDIT: a press inside the editor rect routes to the hosted TextBox instead
        // of falling through to the node paths, which would commit-and-close the very session the
        // click belongs to. Both buttons forward — left places the caret, right opens the field's own
        // cut/copy/paste menu — so this sits above the right-button branch. It also sits above the
        // SetFocus below, which would pull OS keyboard focus off the editor's hidden EDIT and let the
        // resulting blur commit.
        if (button is MouseButton.Left or MouseButton.Right && _renaming && _renameHost is { IsOpen: true } openRenameHost)
        {
            var editorRect = openRenameHost.EditorRect;
            if (x >= editorRect.X && x < editorRect.Right && y >= editorRect.Y && y < editorRect.Bottom)
            {
                if (openRenameHost.HitTest(x, y) is { } editorHit)
                    editorHit.Target.OnMouseDown(button, editorHit.X, editorHit.Y);
                RefocusRenameEditor();
                return;
            }
        }

        FocusOwnHandle();

        if (button == MouseButton.Right)
        {
            if (InScrollbarStrip(x, y))
                return;
            var hit = NodeAt(y);
            // Right-clicking inside a multi-selection keeps it (context menu over many nodes);
            // right-clicking elsewhere selects just that node.
            if (hit is not null && !_selected.Contains(hit))
                SelectOnly(hit);
            NodeRightClicked?.Invoke(hit);
            ShowNodeContextMenu(hit);
            return;
        }

        if (button != MouseButton.Left)
            return;

        if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, VisualContentHeight, ViewHeight) is int offset)
        {
            _scroller.SnapTo(Math.Clamp(offset, 0, MaxScroll));
            if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
            Invalidate();
            return;
        }

        // A hover-action chip swallows the click (does not select the row).
        if (ActionAt(x, y) is { } action)
        {
            action.Action.OnClick(action.Node);
            return;
        }

        // A hosted control consumes the press (routed into its subtree).
        if (TryHostedMouseDown(x, y))
            return;

        var node = NodeAt(y);
        if (node is null)
            return;

        int indent = IndentFor(node.Level);

        long now = Environment.TickCount64;
        bool isDoubleClick = ReferenceEquals(node, _lastClickNode) && (now - _lastClickTicks) <= DoubleClickMs;
        _lastClickNode = node;
        _lastClickTicks = now;

        // Click in arrow area
        if (x >= indent && x < indent + ArrowAreaSize && node.ShowsExpander)
        {
            ToggleExpand(node);
        }
        // Click on the checkbox toggles its check (with propagation) and consumes the click — it does
        // not move the highlight selection, toggle expand, or arm a drag.
        else if (ShowCheckBoxes && node.IsCheckable && InCheckBox(x, indent))
        {
            ToggleCheck(node);
        }
        else
        {
            SelectFromClick(node, ctrl, shift);
            NodeClicked?.Invoke(node);
            if (isDoubleClick)
            {
                // Double-click a folder/section name toggles it; a leaf is activated.
                if (node.ShowsExpander)
                    ToggleExpand(node);
                else
                    NodeActivated?.Invoke(node);
            }
            else if (AllowDragDrop)
            {
                ArmDrag(node, x, y);
            }
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;

        // Balance a press forwarded to the painted rename editor (see OnMouseDown) so the field's
        // drag-selection state releases. Rect-scoped exactly like the press, and the bounds test has
        // to be explicit: HostedControlSlot.HitTest ends in `?? host` so it never misses, and
        // InlineEditorHost.HitTest returns null only while the host is closed — leaning on it would
        // make this branch swallow every left release during a rename, wherever it landed. A pressed
        // hosted control, an armed node drag and a scrollbar drag keep their own release paths below;
        // those presses never started inside the editor.
        if (
            _renaming
            && _renameHost is { IsOpen: true } openRenameHost
            && _pressedHost is null
            && !_dragArmed
            && !_scrollbar.IsDragging
        )
        {
            var editorRect = openRenameHost.EditorRect;
            if (x >= editorRect.X && x < editorRect.Right && y >= editorRect.Y && y < editorRect.Bottom)
            {
                if (openRenameHost.HitTest(x, y) is { } editorHit)
                {
                    RenameEditorReleasesForTest++;
                    editorHit.Target.OnMouseUp(MouseButton.Left, editorHit.X, editorHit.Y);
                }
                return;
            }
        }

        if (RouteHostedMouseUp(x, y))
            return;

        if (FinishDragOnUp(x, y))
            return;

        if (_scrollbar.IsDragging)
        {
            _scrollbar.EndDrag();
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
        }
    }

    private IntPtr HandleDoubleClick(IntPtr lParam)
    {
        SettleReveal();
        int y = ToLogicalHere(HighWord(lParam));

        var node = NodeAt(y);
        if (node is not null && node.ShowsExpander)
            ToggleExpand(node);

        return IntPtr.Zero;
    }

    /// <summary>Test seam: how many presses asked the OS to focus this tree's own window.</summary>
    internal int NativeFocusGrabsForTest { get; private set; }

    /// <summary>Test seam: how many releases the tree forwarded into the open rename editor.</summary>
    internal int RenameEditorReleasesForTest { get; private set; }

    // Pull OS keyboard focus to this tree's own window on a press — but ONLY when it has one. A
    // visual-node TreeView has no HWND (handles exist only after an explicit CreateHandle), and
    // SetFocus(NULL) does not merely fail: it strips keyboard focus from the whole THREAD. The
    // router does not reliably undo that. InputRouter.SetFocus early-returns on a same-control
    // refocus ABOVE its own NativeMethods.SetFocus(_window.Handle) restore, so a second press on an
    // already-focused tree never heals; and the post-dispatch focus block does not run at all for a
    // middle press, which does not arm one. Either leaves the app with no focus window, so every
    // later keystroke — F2 included — goes nowhere.
    private void FocusOwnHandle()
    {
        if (Handle == IntPtr.Zero)
            return;

        NativeFocusGrabsForTest++;
        Window.TakeNativeFocus(Handle);
    }

    /// <summary>Maps a content-area Y coordinate to the visible flat-list node, or null when out of range.</summary>
    /// <summary>
    /// The live Ctrl/Shift state, for the paths a real person drives. Every OTHER path takes its
    /// modifiers as arguments: this table is process-wide, so reading it anywhere a test can reach
    /// makes that test depend on what the rest of the desktop is holding down.
    /// </summary>
    private static bool ControlIsDown() => InputState.IsKeyDown(0x11); // VK_CONTROL

    private static bool ShiftIsDown() => InputState.IsKeyDown(0x10); // VK_SHIFT

    private TreeNode? NodeAt(int y)
    {
        int index = FlatIndexAtY(y);
        return index >= 0 ? _flatNodes[index] : null;
    }

    // Rows paint from the content area, which starts inside the border; a pointer y is in control space.
    private int FlatIndexAtY(int y) => _reveal.FlatIndexAt(y - BorderInset + _scroller.Offset, ItemHeight, _flatNodes.Count);

    private bool InScrollbarStrip(int x, int y) =>
        VisualContentHeight > ViewHeight && x >= _scrollbarTrack.X && x < _scrollbarTrack.X + _scrollbarTrack.Width;

    private void ToggleExpand(TreeNode node, bool animate = true)
    {
        SettleReveal();
        bool nowExpanded = !node.IsExpanded;

        // Fire before the flip so a handler can populate children (or set IsLoading) first.
        if (nowExpanded)
            NodeExpanding?.Invoke(node);

        int anchor = IndexOfFlat(node);
        int before = _flatNodes.Count;
        List<TreeNode> departed = [];
        if (!nowExpanded && anchor >= 0)
        {
            int end = anchor + 1;
            while (end < _flatNodes.Count && _flatNodes[end].Level > node.Level)
                end++;
            departed = _flatNodes.GetRange(anchor + 1, end - anchor - 1);
        }

        node.IsExpanded = nowExpanded;
        bool hoverLost = RebuildFlatList(clamp: false, fromToggle: true);

        if (animate && anchor >= 0 && CanReveal())
        {
            int count = nowExpanded ? _flatNodes.Count - before : departed.Count;
            float duration = nowExpanded ? ThemeTokens.MotionOpenMs : ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor;
            _reveal.Start(nowExpanded, anchor, count, departed, duration);
            if (_reveal.IsLive)
            {
                _animNode = node;
                (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            }
        }
        ClampScroll();
        if (hoverLost)
            HoveredNodeChanged?.Invoke(null);

        if (nowExpanded)
            NodeExpanded?.Invoke(node);
        else
            NodeCollapsed?.Invoke(node);
    }

    private bool CanReveal() => IsVisualNode && Width > 0 && Height > 0 && OwnerWindow?.FrameScheduler is not null;

    /// <summary>Jump a live reveal to its end, so whatever runs next sees settled rows.</summary>
    private void SettleReveal()
    {
        if (!_reveal.IsLive)
            return;
        _reveal.Stop();
        EndReveal();
    }

    private void EndReveal()
    {
        _animNode = null;
        ClampScroll();
        if (MeasureToContent)
            RequestHostLayout();
        Invalidate();
    }

    private float ChevronAngle(TreeNode node) =>
        ReferenceEquals(node, _animNode) && _reveal.IsLive ? _reveal.Progress * 90f
        : node.IsExpanded ? 90f
        : 0f;

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool scrolling = _scroller.Tick(deltaMs, MaxScroll);
        RaiseScrollChangedIfMoved();
        bool wasRevealing = _reveal.IsLive;
        bool revealing = _reveal.Tick(deltaMs);
        if (wasRevealing && !revealing)
            EndReveal();
        else if (revealing && MeasureToContent)
            RequestHostLayout();
        if (_anyLoading)
            _spinAngle = (_spinAngle + deltaMs * 0.36f) % 360f; // ~one revolution per second
        Invalidate();
        if (!scrolling && !revealing && !_anyLoading)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    // ── Keyboard interaction ──

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);
        bool handled = HandleKey(keyCode, ControlIsDown(), ShiftIsDown());
        // Keys move the current node, so it becomes the keyboard's and its cue shows (Calendar does the same).
        if (handled)
            IsFocusVisible = true;
        return handled;
    }

    private bool HandleKey(int keyCode, bool ctrl, bool shift)
    {
        SettleReveal();
        if (_flatNodes.Count == 0)
            return false;

        // Ctrl+A selects every visible node (Extended mode only).
        if (ctrl && keyCode == 0x41) // 'A'
        {
            SelectAllVisible();
            KeyPressed?.Invoke(keyCode);
            return true;
        }

        int currentIndex = IndexOfFlat(_selectedNode);
        bool handled;

        switch (keyCode)
        {
            case 0x28: // VK_DOWN
                if (currentIndex < _flatNodes.Count - 1)
                {
                    MoveCursor(_flatNodes[currentIndex + 1], shift);
                    handled = true;
                }
                else if (currentIndex < 0 && _flatNodes.Count > 0)
                {
                    MoveCursor(_flatNodes[0], shift);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x26: // VK_UP
                if (currentIndex > 0)
                {
                    MoveCursor(_flatNodes[currentIndex - 1], shift);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x25: // VK_LEFT
                if (_selectedNode is not null)
                {
                    if (_selectedNode.IsExpanded && _selectedNode.ShowsExpander)
                    {
                        ToggleExpand(_selectedNode);
                    }
                    else
                    {
                        var parent = FindParent(_selectedNode);
                        if (parent is not null)
                            MoveCursor(parent, shift: false);
                    }
                    EnsureVisible(_selectedNode);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x27: // VK_RIGHT
                if (_selectedNode is not null)
                {
                    if (_selectedNode.ShowsExpander)
                    {
                        if (!_selectedNode.IsExpanded)
                            ToggleExpand(_selectedNode);
                        else if (_selectedNode.Children.Count > 0)
                            MoveCursor(_selectedNode.Children[0], shift: false);
                    }
                    EnsureVisible(_selectedNode);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x0D: // VK_RETURN
                if (_selectedNode is not null)
                {
                    if (_selectedNode.ShowsExpander && !EnterActivatesParents)
                        ToggleExpand(_selectedNode);
                    else
                        NodeActivated?.Invoke(_selectedNode);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x71: // VK_F2 — inline rename
                if (_selectedNode is not null)
                {
                    BeginRename(_selectedNode);
                    handled = true;
                }
                else
                    handled = false;
                break;

            case 0x20: // VK_SPACE — toggle the highlighted node's checkbox
                if (ShowCheckBoxes && _selectedNode is { IsCheckable: true })
                {
                    ToggleCheck(_selectedNode);
                    handled = true;
                }
                else
                    handled = false;
                break;

            // Guarded on MeasureToContent: such a tree is arranged at its full content height and
            // defers scrolling to its host, so its own Height is the whole list rather than a
            // viewport — a page computed from it would be the entire list. The host ScrollViewer
            // owns the viewport and implements these keys, but ignores a key bubbled from a control
            // focused inside it, so the tree hands the key to it directly (and declines, letting it
            // bubble on, when no host can move).
            case 0x21 when MeasureToContent:
            case 0x22 when MeasureToContent:
                handled = PageHostViewer(keyCode);
                break;
            case 0x21 when !MeasureToContent: // VK_PRIOR — PageUp jumps a viewport of rows (mirrors DataGrid, data.md:81)
            case 0x22 when !MeasureToContent: // VK_NEXT — PageDown
            {
                int page = Math.Max(1, ViewHeight / Math.Max(ItemHeight, 1));
                // No cursor yet means the press establishes one at the top rather than jumping a page
                // from an imaginary position — the convention VK_DOWN and DataGrid.MoveFocus both use.
                int target =
                    currentIndex < 0 ? 0 : Math.Clamp(currentIndex + (keyCode == 0x21 ? -page : page), 0, _flatNodes.Count - 1);
                MoveCursor(_flatNodes[target], shift);
                handled = true;
                break;
            }

            case 0x24: // VK_HOME
                MoveCursor(_flatNodes[0], shift);
                handled = true;
                break;

            case 0x23: // VK_END
                MoveCursor(_flatNodes[^1], shift);
                handled = true;
                break;

            default:
                handled = false;
                break;
        }

        // Surface any other key (F2, Delete, …) so a host can add shortcuts — regardless of
        // whether TreeView itself consumed it.
        KeyPressed?.Invoke(keyCode);
        return handled;
    }

    private bool PageHostViewer(int keyCode)
    {
        for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor is ScrollViewer viewer && viewer.ScrollByKey(keyCode) == true)
                return true;
        return false;
    }

    private TreeNode? FindParent(TreeNode target)
    {
        foreach (var root in Nodes)
        {
            var result = FindParentIn(root, target);
            if (result is not null)
                return result;
        }
        return null;
    }

    private static TreeNode? FindParentIn(TreeNode current, TreeNode target)
    {
        foreach (var child in current.Children)
        {
            if (child == target)
                return current;
            var result = FindParentIn(child, target);
            if (result is not null)
                return result;
        }
        return null;
    }

    private void EnsureVisible(TreeNode? node)
    {
        if (node is null)
            return;

        int index = IndexOfFlat(node);
        if (index < 0)
            return;

        var itemHeight = ItemHeight;
        int viewHeight = ViewHeight;

        int itemTop = index * itemHeight;
        int itemBottom = itemTop + itemHeight;

        // ScrollToY clamps to [0, MaxScroll].
        if (itemTop < _scroller.Offset)
            ScrollToY(itemTop);
        else if (itemBottom > _scroller.Offset + viewHeight)
            ScrollToY(itemBottom - viewHeight);
    }

    // ── Scroll handling ──

    // HWND-mode wheel fallback. In visual-node mode the wheel is routed through
    // IScrollable.HandleScroll by the Window instead, so this is only hit when the tree owns a HWND.
    private IntPtr HandleMouseWheel(IntPtr wParam)
    {
        SettleReveal();
        int delta = HighWord(wParam);
        // Floating point for the same reason as IScrollable.HandleScroll above.
        int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * WheelLinesPerDetent * LineScrollAmount);
        if (_scroller.ScrollByPixels(scrollAmount, MaxScroll))
        {
            CancelRename();
            (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
            Invalidate();
        }
        return IntPtr.Zero;
    }

    private void ScrollToY(int newY)
    {
        int n = Math.Clamp(newY, 0, MaxScroll);
        if (n == _scroller.Offset)
            return;
        CancelRename(); // the editor is pinned to a row position that just moved
        _scroller.SnapTo(n);
        Invalidate();
    }

    // Re-clamp the scroll offset after the content height or viewport changes so the thumb and
    // first/last visible rows stay in range (replaces the native SetScrollInfo bookkeeping).
    private void ClampScroll()
    {
        _scroller.ClampTo(MaxScroll);
    }

    // ── Focus ──

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        InvalidateBoxStyle();
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        InvalidateBoxStyle();
    }

    // ── Layout ──

    protected override void OnHandleCreated()
    {
        base.OnHandleCreated();
        RebuildFlatList();
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        ClampScroll();
        Invalidate();
    }

    /// <summary>
    /// When true, <see cref="MeasureOverride"/> reports the full height of all visible rows
    /// instead of capping at a default visible-row count. Use when hosting the tree in a
    /// <see cref="ScrollViewer"/> so its scroll range covers the entire list. With this set the
    /// tree reports full height and never scrolls internally, deferring scrolling to the host.
    /// </summary>
    public bool MeasureToContent { get; set; }

    public override Size MeasureOverride(Size available)
    {
        var itemHeight = ItemHeight;
        int h;
        if (MeasureToContent)
            // Always report full content height, so expanding a node grows the scroll range.
            h = Math.Max(VisualContentHeight, itemHeight);
        else if (HasExplicitHeight)
            h = AuthoredHeight;
        else
        {
            var defaultVisibleItems = Math.Min(Math.Max(_flatNodes.Count, 1), 8);
            h = Math.Max(defaultVisibleItems * itemHeight, itemHeight * 3);
        }
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(250, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        SettleReveal();
        CancelRename();
        InvalidateBoxStyle();
        var itemHeight = ItemHeight;
        _contentHeight = _flatNodes.Count * itemHeight;
        ClampScroll();
    }

    // ── Win32 helpers ──

    private static int LowWord(IntPtr value) => unchecked((short)(long)value);

    private static int HighWord(IntPtr value) => unchecked((short)((long)value >> 16));
}
