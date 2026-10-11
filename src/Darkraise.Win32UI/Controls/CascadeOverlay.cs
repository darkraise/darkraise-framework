namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="CascadeSelect"/>'s drill-in overlay — the Popover content. Shows ONE level at a time
/// over an internal <see cref="_stack"/> of drilled-into branches, plus a pinned back header for
/// levels ≥ 2. Drilling/backing swaps the resting <see cref="_primary"/> rows view for a fresh one,
/// sliding the two past each other for ~150ms (mirrors <see cref="Carousel"/>'s slide mechanics: one
/// <see cref="FrameScheduler"/> registration, <c>SetPositionOnly</c> + <c>Opacity</c>, unregister on
/// settle) while <see cref="ComputeBoxStyle"/>'s <c>ClipChildren</c> + rounded <c>Radius</c> clips
/// BOTH level surfaces to the panel before the translate transforms apply (VisualTreeRenderer applies
/// a container's own clip before it translates each child — see RenderBoxModel's step 5 ordering).
/// </summary>
internal sealed class CascadeOverlay : ContainerControl, IFrameTickable
{
    // D3: max height 8×Cell for the whole panel; a level with a header (rows start below it) gets
    // one fewer visible row than level 1 (no header).
    private const int MaxPanelRows = 8;

    // D7: outgoing content travels ~25% of the panel width before settling off-frame.
    private const float OutgoingTravelFraction = 0.25f;

    private readonly CascadeSelect _owner;
    private CascadeLevelRows _primary;
    private CascadeLevelRows? _outgoing;

    // Branches drilled into so far — level shown = _stack.Count + 1. Empty = level 1 (Roots).
    private readonly List<CascadeNode> _stack = [];
    private int _highlightedIndex = -1;

    // ── Header cross-fade state (painted/hit-tested inline — see OnPaintContent/OnMouseDown) ──
    private bool _headerHasHeader;
    private string _headerLabel = "";
    private string? _headerOldLabel;
    private bool _headerOldHasHeader;
    private float _headerProgress = 1f;
    private bool _headerPressed;
    private bool _headerHovered;

    // ── Drill/back motion state ──
    private int _direction = 1;
    private float _progress = 1f;
    private bool _animating;
    private float _heightFrom;
    private float _heightTo;
    private int _lastReportedHeight = -1;

    public CascadeOverlay(CascadeSelect owner)
    {
        _owner = owner;
        UsesBoxModel = true;
        _primary = new CascadeLevelRows();
        _primary.RowActivated += OnRowActivated;
        Add(_primary);
    }

    /// <summary>Wired by <see cref="CascadeSelect"/> to <see cref="Popover.SyncContentSize"/> — invoked
    /// (at most once per frame, coalesced like <see cref="Collapsible"/>'s own host-layout reflow) while
    /// the panel height eases between levels with different row counts.</summary>
    public Action? RequestResize;

    protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = true, Radius = new CornerRadius(Tokens.RadiusMd) };

    /// <summary>
    /// ContainerControl's default (layout-less) arrange would fill every child back to (0,0),
    /// clobbering the manual level positions on each REAL arrange — Popover.Open arranges the
    /// content after SyncToSelection, and SyncContentSize re-arranges it EVERY FRAME of a
    /// height-easing drill. Arrange the level views below the pinned header strip instead, and
    /// re-apply the in-flight slide offsets so a mid-transition arrange doesn't snap the levels
    /// back (the Carousel.PerformLayout pattern).
    /// </summary>
    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;

        int rowsY = RowsAreaY(_headerHasHeader);
        var slot = new Rectangle(0, rowsY, Width, Math.Max(0, Height - rowsY));
        foreach (var child in Children)
            child.ArrangeOverride(slot);

        if (_animating)
            ApplyFramePositions();
    }

    private static int HeaderHeight => Tokens.Cell;

    private bool CurrentHasHeader => _stack.Count > 0;

    private CascadeNode? CurrentBranch => _stack.Count > 0 ? _stack[^1] : null;

    private IReadOnlyList<CascadeNode> CurrentItems => _stack.Count == 0 ? _owner.Roots : _stack[^1].Children;

    private static int MaxVisibleRows(bool hasHeader) => hasHeader ? MaxPanelRows - 1 : MaxPanelRows;

    private static int RowsAreaY(bool hasHeader) => hasHeader ? HeaderHeight : 0;

    // ── Test seams ──

    internal bool IsAnimatingForTest => _animating;
    internal IReadOnlyList<CascadeNode> StackForTest => _stack;
    internal CascadeLevelRows PrimaryForTest => _primary;
    internal CascadeLevelRows? OutgoingForTest => _outgoing;
    internal bool HeaderVisibleForTest => _headerHasHeader || _headerOldLabel is not null;
    internal string HeaderLabelForTest => _headerLabel;
    internal bool HeaderHoveredForTest => _headerHovered;

    internal void TickForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

    internal void SimulateRowActivatedForTest(int index, bool chevronZone) => OnRowActivated(index, chevronZone);

    internal void SimulateHeaderClickForTest() => GoBack();

    // ── Public-to-CascadeSelect operations ──

    internal CascadeNode? HighlightedNode => _primary.HighlightedNode;

    internal IReadOnlyList<CascadeNode> StackPath => _stack;

    /// <summary>Deep-open reset: discards any leftover drill state and re-derives the displayed level
    /// from the CURRENT committed <see cref="CascadeSelect.SelectedPath"/> (D4's "on reopen" contract;
    /// also what makes an Esc-cancelled drill vanish without any bespoke undo bookkeeping — nothing
    /// mutated the committed value, so the next open just re-syncs to it).</summary>
    internal void SyncToSelection()
    {
        _stack.Clear();
        var path = _owner.SelectedPath;
        for (int i = 0; i < path.Count - 1; i++)
            _stack.Add(path[i]);

        // Derive the NEW level's header state before settling — ForceSettle (and PerformLayout)
        // position the rows from _headerHasHeader, so settling first would park them at the
        // PREVIOUS level's offset (review I2).
        _headerHasHeader = CurrentHasHeader;
        _headerLabel = CurrentBranch?.Text ?? "";
        ForceSettle();

        _highlightedIndex = path.Count > 0 ? IndexOfRef(CurrentItems, path[^1]) : -1;
        ApplyLevelTo(_primary, scrollToHighlight: true);
        PerformLayout();
        Invalidate();
    }

    /// <summary>Settle any in-flight transition immediately with no animation — used on deep-open
    /// resync and when the popover closes (Esc, commit, or click-away all discard pending motion).</summary>
    internal void ForceSettle()
    {
        // Clear the motion state BEFORE Remove — Remove triggers PerformLayout, whose _animating
        // branch would otherwise re-apply frame positions against the just-disposed outgoing view.
        var outgoing = _outgoing;
        _outgoing = null;
        _animating = false;
        _progress = 1f;
        _headerOldLabel = null;
        _headerProgress = 1f;
        if (outgoing is not null)
            Remove(outgoing);
        _primary.SetPositionOnly(0, RowsAreaY(_headerHasHeader));
        _primary.Opacity = 1f;
        _primary.IsHitTestVisible = true;
        StopTicking();
    }

    internal bool DrillInto(CascadeNode branch)
    {
        if (!branch.HasChildren)
            return false;
        if (branch.Children.Count == 0 && branch.HasLazyChildren && !branch.IsLoading)
        {
            var loaded = _owner.LoadChildren?.Invoke(branch) ?? [];
            branch.Children.AddRange(loaded);
        }
        BeginTransition(
            1,
            () =>
            {
                _stack.Add(branch);
                _highlightedIndex = 0; // D6: first row highlighted after drill
            }
        );
        return true;
    }

    internal bool GoBack()
    {
        if (_stack.Count == 0)
            return false; // level 1: no-op (D6)
        var exited = _stack[^1];
        BeginTransition(
            -1,
            () =>
            {
                _stack.RemoveAt(_stack.Count - 1);
                int idx = IndexOfRef(CurrentItems, exited);
                _highlightedIndex = idx >= 0 ? idx : 0;
            }
        );
        return true;
    }

    internal void MoveHighlight(int delta)
    {
        if (_animating)
            return;
        _primary.MoveHighlight(delta);
        _highlightedIndex = _primary.HighlightedIndex;
    }

    internal void MoveToFirst()
    {
        if (_animating)
            return;
        _primary.MoveToFirst();
        _highlightedIndex = _primary.HighlightedIndex;
    }

    internal void MoveToLast()
    {
        if (_animating)
            return;
        _primary.MoveToLast();
        _highlightedIndex = _primary.HighlightedIndex;
    }

    internal bool DrillHighlighted()
    {
        var node = HighlightedNode;
        return node is not null && node.HasChildren && DrillInto(node);
    }

    // ── Row activation (mouse click, forwarded from CascadeLevelRows.RowActivated) ──

    private void OnRowActivated(int index, bool chevronZone)
    {
        if (_animating)
            return;
        var node = _primary.ItemAt(index);
        if (node is null)
            return;
        _highlightedIndex = index;

        if (node.HasChildren && (chevronZone || !_owner.AllowBranchSelection))
        {
            DrillInto(node);
            return;
        }

        var path = new List<CascadeNode>(_stack.Count + 1);
        path.AddRange(_stack);
        path.Add(node);
        _owner.CommitFromOverlay(path);
    }

    // ── Level application ──

    private void ApplyLevelTo(CascadeLevelRows view, bool scrollToHighlight)
    {
        var branch = CurrentBranch;
        bool loading = branch?.IsLoading ?? false;
        IReadOnlyList<CascadeNode> items = loading ? [] : CurrentItems;
        bool isEmpty = !loading && items.Count == 0;
        var path = _owner.SelectedPath;
        CascadeNode? onPathBranch = path.Count > 0 && _stack.Count < path.Count - 1 ? path[_stack.Count] : null;
        CascadeNode? selectedLeaf = _owner.SelectedNode;
        view.Configure(items, _highlightedIndex, selectedLeaf, onPathBranch, isEmpty, loading, MaxVisibleRows(CurrentHasHeader));
    }

    private static int IndexOfRef(IReadOnlyList<CascadeNode> items, CascadeNode node)
    {
        for (int i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], node))
                return i;
        return -1;
    }

    // ── Motion ──

    private void BeginTransition(int direction, Action mutate)
    {
        if (_animating)
            SettleTransitionNow();

        bool oldHasHeader = CurrentHasHeader;
        string oldHeaderLabel = CurrentBranch?.Text ?? "";
        float oldHeight = ComputeSteadyHeight();

        var outgoing = _primary;

        mutate();

        // Header state must be current before Add — Add triggers PerformLayout, which arranges
        // the level views at RowsAreaY(_headerHasHeader).
        bool newHasHeader = CurrentHasHeader;
        _headerOldHasHeader = oldHasHeader;
        _headerOldLabel = oldHeaderLabel;
        _headerHasHeader = newHasHeader;
        _headerLabel = CurrentBranch?.Text ?? "";
        int rowsY = RowsAreaY(newHasHeader);

        var incoming = new CascadeLevelRows();
        incoming.RowActivated += OnRowActivated;
        Add(incoming);
        ApplyLevelTo(incoming, scrollToHighlight: true);

        float newHeight = rowsY + incoming.ComputeNaturalHeight(MaxVisibleRows(newHasHeader));

        bool canAnimate =
            MotionSettings.AnimationsEnabled
            && IsVisualNode
            && Width > 0
            && Height > 0
            && OwnerWindow?.FrameScheduler is not null;

        outgoing.SetPositionOnly(0, rowsY);
        incoming.SetPositionOnly(direction * Math.Max(Width, 1), rowsY);

        if (!canAnimate)
        {
            Remove(outgoing);
            incoming.SetPositionOnly(0, rowsY);
            incoming.Opacity = 1f;
            incoming.IsHitTestVisible = true;
            _primary = incoming;
            _outgoing = null;
            _progress = 1f;
            _animating = false;
            _headerOldLabel = null;
            _headerProgress = 1f;
            _lastReportedHeight = -1;
            RequestResize?.Invoke();
            Invalidate();
            return;
        }

        outgoing.IsHitTestVisible = false;
        incoming.IsHitTestVisible = false;
        outgoing.Opacity = 1f;
        incoming.Opacity = 0f;

        _outgoing = outgoing;
        _primary = incoming;
        _direction = direction;
        _progress = 0f;
        _headerProgress = 0f;
        _heightFrom = oldHeight;
        _heightTo = newHeight;
        _animating = true;
        _lastReportedHeight = -1;

        ApplyFramePositions();
        StartTicking();
        RequestResize?.Invoke();
        Invalidate();
    }

    private void ApplyFramePositions()
    {
        if (_outgoing is null)
            return;
        float e = Easing.Movement(_progress);
        int w = Math.Max(Width, 1);
        _outgoing.SetPositionOnly((int)(-_direction * OutgoingTravelFraction * e * w), _outgoing.Y);
        _outgoing.Opacity = 1f - e;
        _primary.SetPositionOnly((int)(_direction * (1f - e) * w), _primary.Y);
        _primary.Opacity = e;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        float dur = ThemeTokens.MotionStateMs;
        _progress = dur <= 0f ? 1f : System.MathF.Min(1f, _progress + deltaMs / dur);
        _headerProgress = _progress; // one registration drives both the level slide and the header cross-fade
        ApplyFramePositions();

        int reported = (int)System.MathF.Round(ComputeAnimatedHeight());
        if (reported != _lastReportedHeight)
        {
            _lastReportedHeight = reported;
            RequestResize?.Invoke();
        }

        Invalidate();
        if (_progress >= 1f)
            SettleTransitionNow();
    }

    private void SettleTransitionNow()
    {
        // Same Remove-reentrancy ordering as ForceSettle.
        var outgoing = _outgoing;
        _outgoing = null;
        _animating = false;
        _progress = 1f;
        _headerOldLabel = null;
        _headerProgress = 1f;
        if (outgoing is not null)
            Remove(outgoing);
        _primary.SetPositionOnly(0, RowsAreaY(_headerHasHeader));
        _primary.Opacity = 1f;
        _primary.IsHitTestVisible = true;
        StopTicking();
        RequestResize?.Invoke();
        Invalidate();
    }

    private void StartTicking()
    {
        TickScheduler = OwnerWindow?.FrameScheduler;
        TickScheduler?.RegisterContinuous(this);
    }

    private void StopTicking()
    {
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    protected override void OnDisposing()
    {
        StopTicking();
        base.OnDisposing();
    }

    // ── Sizing (D7: panel height eases — Unfold — when adjacent levels differ in row count) ──

    private float ComputeSteadyHeight() =>
        RowsAreaY(CurrentHasHeader) + _primary.ComputeNaturalHeight(MaxVisibleRows(CurrentHasHeader));

    private float ComputeAnimatedHeight()
    {
        if (!_animating)
            return ComputeSteadyHeight();
        float e = Easing.Movement(_progress);
        return _heightFrom + (_heightTo - _heightFrom) * e;
    }

    public override Size MeasureOverride(Size available)
    {
        int h = (int)System.MathF.Round(_animating ? ComputeAnimatedHeight() : ComputeSteadyHeight());
        return new Size(_owner.Width > 0 ? _owner.Width : available.Width, System.Math.Max(h, Tokens.Cell));
    }

    // ── Header (painted/hit-tested inline — the strip above RowsAreaY isn't covered by any child) ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (_headerOldLabel is not null)
        {
            float eased = Easing.Movement(_headerProgress);
            if (_headerOldHasHeader)
                PaintHeader(ctx, contentArea, _headerOldLabel, 1f - eased);
            if (_headerHasHeader)
                PaintHeader(ctx, contentArea, _headerLabel, eased);
        }
        else if (_headerHasHeader)
        {
            PaintHeader(ctx, contentArea, _headerLabel, 1f);
        }
    }

    private void PaintHeader(IDrawingContext ctx, Rectangle contentArea, string label, float alpha)
    {
        if (alpha <= 0.001f)
            return;
        var tokens = Tokens;
        int h = HeaderHeight;
        bool faded = alpha < 0.999f;
        if (faded)
            ctx.PushOpacity(alpha);

        if (_headerHovered)
            ctx.FillRectangle(contentArea.X, 0, contentArea.Width, h, tokens.Surface3);

        const float chevronSize = 16f;
        float cy = (h - chevronSize) / 2f;
        IconPainter.Stroke(ctx, IconKind.ChevronLeft, contentArea.X + tokens.SpacingSm, cy, chevronSize, tokens.ForegroundMuted);

        float textX = contentArea.X + tokens.SpacingSm * 2 + chevronSize;
        ThemeRenderer.DrawText(
            ctx,
            label,
            tokens.ForegroundMuted,
            textX,
            0,
            contentArea.Width - textX - tokens.SpacingSm,
            h,
            tokens.FontSizeSm,
            tokens.FontWeightBold,
            hAlign: 0,
            vAlign: 1
        );

        ctx.FillRectangle(contentArea.X, h - 1, contentArea.Width, 1, tokens.BorderSubtle);

        if (faded)
            ctx.PopOpacity();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool overHeader = _headerHasHeader && y < HeaderHeight;
        Cursor = overHeader ? CursorType.Hand : CursorType.Arrow;
        if (overHeader == _headerHovered)
            return;
        _headerHovered = overHeader;
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (!_headerHovered)
            return;
        _headerHovered = false;
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        // Gated the same as row activation (OnRowActivated) — no interaction with a moving target.
        _headerPressed = !_animating && button == MouseButton.Left && _headerHasHeader && y < HeaderHeight;
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        if (!_headerPressed)
            return;
        _headerPressed = false;
        GoBack();
    }
}
