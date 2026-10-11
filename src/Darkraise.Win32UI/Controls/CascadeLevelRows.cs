namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Paints and hit-tests ONE <see cref="CascadeSelect"/> drill-in level's rows (branch/leaf), scrolled
/// and highlighted independently of any sibling level. <see cref="CascadeOverlay"/> owns one resting
/// instance plus, for the ~150ms of a drill/back transition, a second transient instance it slides
/// past this one (mirrors <see cref="ComboBox.ComboBoxList"/>'s row recipe — hover/selection fill,
/// check glyph — extended with the branch chevron and an on-path branch's fill + check + text colour).
/// </summary>
internal sealed class CascadeLevelRows : Control, IScrollable, IFrameTickable
{
    // 16px per design-system.md §8 (icon size inside controls); inset SpacingSm from the row's right
    // edge, matching ComboBox's check-glyph placement.
    private const float ChevronSize = 16f;
    private const float CheckGlyphSize = 16f;
    private const int SkeletonRowCount = 3;

    private IReadOnlyList<CascadeNode> _items = [];
    private int _highlightedIndex = -1;
    private CascadeNode? _selectedLeaf;
    private CascadeNode? _onPathBranch;
    private bool _isEmpty;
    private bool _isLoading;
    private int _maxVisibleRows = 8;
    private readonly SmoothScroller _scroller = new();
    private bool _scrolledToHighlight;
    private bool _lastClickWasChevronZone;

    public CascadeLevelRows() => Cursor = CursorType.Hand;

    /// <summary>Fired on a row click/tap: the row index and whether the click landed in the branch chevron zone.</summary>
    internal event Action<int, bool>? RowActivated;

    private static int ItemHeight => Math.Max(1, Tokens.Cell);

    private int RowCount =>
        _isLoading ? SkeletonRowCount
        : _isEmpty ? 1
        : _items.Count;

    private int VisibleHeight => ComputeNaturalHeight(_maxVisibleRows);

    private int MaxScroll => Math.Max(0, RowCount * ItemHeight - VisibleHeight);

    internal IReadOnlyList<CascadeNode> Items => _items;

    internal CascadeNode? ItemAt(int index) => index >= 0 && index < _items.Count ? _items[index] : null;

    internal int HighlightedIndex
    {
        get => _highlightedIndex;
        set
        {
            _highlightedIndex = value;
            Invalidate();
        }
    }

    internal CascadeNode? HighlightedNode => ItemAt(_highlightedIndex);

    internal int ScrollOffsetForTest => _scroller.Offset;

    /// <summary>Natural (unclipped-by-current-arrange) height for this level's content, capped at
    /// <paramref name="maxVisibleRows"/> rows — used by <see cref="CascadeOverlay"/> to ease the
    /// panel height between levels with different row counts.</summary>
    internal int ComputeNaturalHeight(int maxVisibleRows) =>
        Math.Min(Math.Max(RowCount, 1), Math.Max(maxVisibleRows, 1)) * ItemHeight;

    /// <summary>Replace this view's displayed level. Resets scroll — the caller re-derives the
    /// highlight/scroll target for the new level (deep-open, drill, or back).</summary>
    internal void Configure(
        IReadOnlyList<CascadeNode> items,
        int highlightedIndex,
        CascadeNode? selectedLeaf,
        CascadeNode? onPathBranch,
        bool isEmpty,
        bool isLoading,
        int maxVisibleRows
    )
    {
        _items = items;
        _highlightedIndex = highlightedIndex;
        _selectedLeaf = selectedLeaf;
        _onPathBranch = onPathBranch;
        _isEmpty = isEmpty;
        _isLoading = isLoading;
        _maxVisibleRows = Math.Max(1, maxVisibleRows);
        _scrolledToHighlight = false;
        _scroller.SnapTo(0);
        Invalidate();
    }

    internal void MoveHighlight(int delta)
    {
        if (_items.Count == 0)
            return;
        _highlightedIndex = Math.Clamp((_highlightedIndex < 0 ? 0 : _highlightedIndex) + delta, 0, _items.Count - 1);
        EnsureVisible(_highlightedIndex);
        Invalidate();
    }

    internal void MoveToFirst()
    {
        if (_items.Count == 0)
            return;
        _highlightedIndex = 0;
        EnsureVisible(0);
        Invalidate();
    }

    internal void MoveToLast()
    {
        if (_items.Count == 0)
            return;
        _highlightedIndex = _items.Count - 1;
        EnsureVisible(_highlightedIndex);
        Invalidate();
    }

    /// <summary>Scroll so the row at <paramref name="index"/> is fully within the visible window.</summary>
    private void EnsureVisible(int index)
    {
        int ih = ItemHeight;
        int top = index * ih;
        int bottom = top + ih;
        int offset = _scroller.Offset;
        if (top < offset)
            offset = top;
        else if (bottom > offset + VisibleHeight)
            offset = bottom - VisibleHeight;
        _scroller.SnapTo(Math.Clamp(offset, 0, MaxScroll));
    }

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        if (horizontal || MaxScroll <= 0)
            return false;
        // Scaled in floating point, not integer-divided: a sub-detent delta (every precision
        // touchpad sends them) would floor to a zero-pixel step, and a zero step makes HandleScroll
        // report the wheel unconsumed, so the Window routes past this control instead of scrolling it.
        int scrollAmount = (int)((double)delta / NativeConstants.WHEEL_DELTA * ItemHeight * 3);
        if (!_scroller.ScrollByPixels(scrollAmount, MaxScroll))
            return false;
        (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler?.RegisterContinuous(this);
        Invalidate();
        return true;
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool animating = _scroller.Tick(deltaMs, MaxScroll);
        Invalidate();
        if (!animating)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        var w = contentArea.Width;
        var itemHeight = ItemHeight;
        var padding = tokens.SpacingSm + 2;

        if (!_scrolledToHighlight)
        {
            EnsureVisible(_highlightedIndex >= 0 ? _highlightedIndex : 0);
            _scrolledToHighlight = true;
        }

        if (_isLoading)
        {
            // D2D notes: skeleton rows are STATIC (no pulse) — no FrameScheduler registration.
            for (int i = 0; i < SkeletonRowCount; i++)
            {
                var y = contentArea.Y + i * itemHeight;
                float barW = Math.Max(20f, w - padding * 2 - 40f);
                ctx.FillRoundedRect(
                    contentArea.X + padding,
                    y + itemHeight / 2f - 6f,
                    barW,
                    12f,
                    tokens.RadiusSm,
                    tokens.Surface3
                );
            }
            return;
        }

        if (_isEmpty)
        {
            ThemeRenderer.DrawText(
                ctx,
                "No options at this level",
                tokens.ForegroundSubtle,
                contentArea.X + padding,
                contentArea.Y,
                w - padding * 2,
                itemHeight,
                tokens.FontSizeMd,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
            return;
        }

        // RowWindow returns an INCLUSIVE last; +1 converts to this loop's exclusive bound (Math.Min
        // re-clamps to count, since RowWindow itself never clamps against it — see its doc comment).
        (int first, int lastVisible) = RowWindow.Compute(_scroller.Offset, VisibleHeight, itemHeight, _items.Count);
        int last = Math.Min(_items.Count, lastVisible + 1);
        for (int i = first; i < last; i++)
        {
            var node = _items[i];
            var itemY = contentArea.Y + i * itemHeight - _scroller.Offset;
            bool isBranch = node.HasChildren;
            bool isHighlighted = i == _highlightedIndex;
            bool isSelectedLeaf = !isBranch && ReferenceEquals(node, _selectedLeaf);
            bool isOnPath = isBranch && ReferenceEquals(node, _onPathBranch);

            if (isHighlighted)
                // Surface3, not Surface2 — the overlay sits on SurfaceOverlay (== Surface2 in dark
                // mode), so a Surface2 hover fill would be invisible against it.
                ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, tokens.Surface3);
            if (isSelectedLeaf || isOnPath)
                ctx.FillRectangle(contentArea.X, itemY, w, itemHeight, tokens.SelectionFill);

            // On-path branches show the check glyph alongside their own chevron (selection.md: the
            // trail reads with a fill + check, not colored text alone) — reserve BOTH slots so the
            // label never runs under either glyph. The check sits left of the chevron's reserve.
            bool showCheck = isSelectedLeaf || isOnPath;
            float chevronReserve = isBranch ? ChevronSize + tokens.SpacingSm : 0f;
            float checkReserve = showCheck ? CheckGlyphSize + tokens.SpacingSm : 0f;
            var labelColor = isOnPath ? tokens.Primary.Base : tokens.Foreground;

            ThemeRenderer.DrawText(
                ctx,
                node.Text,
                labelColor,
                contentArea.X + padding,
                itemY,
                Math.Max(0f, w - padding * 2 - chevronReserve - checkReserve),
                itemHeight,
                tokens.FontSizeMd,
                tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );

            if (isBranch)
            {
                float chevronX = contentArea.X + w - tokens.SpacingSm - ChevronSize;
                float chevronY = itemY + (itemHeight - ChevronSize) / 2f;
                IconPainter.Stroke(ctx, IconKind.ChevronRight, chevronX, chevronY, ChevronSize, tokens.ForegroundMuted);

                if (isOnPath)
                {
                    // Own SpacingSm gap from the chevron's reserved zone, mirroring the gap the
                    // chevron itself keeps from the row's right edge — the two glyphs never touch.
                    float checkX = chevronX - tokens.SpacingSm - CheckGlyphSize;
                    float checkY = itemY + (itemHeight - CheckGlyphSize) / 2f;
                    IconPainter.Stroke(ctx, IconKind.Check, checkX, checkY, CheckGlyphSize, tokens.Primary.Base);
                }
            }
            else if (isSelectedLeaf)
            {
                float cx = contentArea.X + w - tokens.SpacingSm - CheckGlyphSize;
                float cy = itemY + (itemHeight - CheckGlyphSize) / 2f;
                IconPainter.Stroke(ctx, IconKind.Check, cx, cy, CheckGlyphSize, tokens.Primary.Base);
            }
        }
    }

    /// <summary>The right-aligned hit zone over a branch row's chevron glyph (SpacingSm inset).</summary>
    private bool IsChevronZone(int x, int index)
    {
        var node = ItemAt(index);
        if (node is null || !node.HasChildren)
            return false;
        float zoneLeft = Width - Tokens.SpacingSm - ChevronSize;
        return x >= zoneLeft;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_isLoading || _isEmpty || _items.Count == 0)
            return;
        int idx = Math.Clamp((y + _scroller.Offset) / ItemHeight, 0, _items.Count - 1);
        if (idx != _highlightedIndex)
        {
            _highlightedIndex = idx;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || _isLoading || _isEmpty || _items.Count == 0)
            return;
        int idx = Math.Clamp((y + _scroller.Offset) / ItemHeight, 0, _items.Count - 1);
        _highlightedIndex = idx;
        _lastClickWasChevronZone = IsChevronZone(x, idx);
        Invalidate();
    }

    protected internal override void OnClick()
    {
        base.OnClick();
        if (_isLoading || _isEmpty || _highlightedIndex < 0 || _highlightedIndex >= _items.Count)
            return;
        RowActivated?.Invoke(_highlightedIndex, _lastClickWasChevronZone);
    }

    public override Size MeasureOverride(Size available) => new(available.Width, VisibleHeight);
}
