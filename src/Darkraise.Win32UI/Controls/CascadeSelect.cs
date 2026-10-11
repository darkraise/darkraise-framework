namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Single choice from a hierarchy (region → city → district) presented as one ComboBox-identical
/// trigger with a drill-in dropdown (selection.md §CascadeSelect) — the overlay shows one level at a
/// time and slides deeper as branches are chosen. Full rebuild of the earlier N-ComboBox anti-pattern
/// (Phase 7.7, finding S-5): that control's <c>Panel</c> base and <c>SetLevels</c> API are gone.
/// </summary>
public class CascadeSelect : Control, IFrameTickable
{
    public CascadeSelect()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<CascadeNode> _roots = [];
    private readonly List<CascadeNode> _selectedPath = [];
    private List<CascadeNode>? _preOpenSnapshot;
    private bool _committing;
    private Popover? _popover;
    private CascadeOverlay? _overlay;

    // Dropdown chevron rotation: 0° points down (closed), 180° points up (open) — identical to ComboBox.
    private readonly AngleTween _chevron = new();

    /// <summary>Top-level nodes. Populate directly (mirrors <see cref="ComboBox.Items"/>).</summary>
    public List<CascadeNode> Roots => _roots;

    /// <summary>
    /// Invoked ONCE, synchronously, the first time the user drills into a branch whose
    /// <see cref="CascadeNode.HasLazyChildren"/> is true and whose <see cref="CascadeNode.Children"/>
    /// is still empty; the result is cached into <see cref="CascadeNode.Children"/>. Async completion
    /// is out of scope — a branch whose loader is slow is the consumer's problem (mark it
    /// <see cref="CascadeNode.IsLoading"/> to show skeleton rows instead).
    /// </summary>
    public Func<CascadeNode, IReadOnlyList<CascadeNode>>? LoadChildren { get; set; }

    /// <summary>
    /// Default false: only leaves commit — click/Enter on a branch always drills. When true, Enter on
    /// a highlighted branch COMMITS it (while a click on its chevron-right zone, or Right, still
    /// drills) — selection.md's discouraged "any-node" variant. Prefer modeling an explicit "All of
    /// {branch}" leaf instead of enabling this; it exists for hierarchies where an intermediate level
    /// is itself a meaningful, commit-worthy value.
    /// </summary>
    public bool AllowBranchSelection { get; set; }

    public string Placeholder { get; set; } = "";

    /// <summary>The committed leaf (or branch, under <see cref="AllowBranchSelection"/>), or null when nothing is selected.</summary>
    public CascadeNode? SelectedNode
    {
        get => _selectedPath.Count > 0 ? _selectedPath[^1] : null;
        set
        {
            if (value is null)
            {
                SetSelectionPath([], raiseEvent: true);
                return;
            }
            var path = FindPath(_roots, value);
            SetSelectionPath(path ?? [value], raiseEvent: true);
        }
    }

    /// <summary>The full committed path from a root to <see cref="SelectedNode"/>, inclusive. Empty when nothing is selected.</summary>
    public IReadOnlyList<CascadeNode> SelectedPath => _selectedPath;

    public event Action<CascadeNode?>? SelectionChanged;

    public bool IsOpen => _popover?.IsOpen ?? false;

    protected override string GetWindowClassName() => "DarkraiseCascadeSelect";

    // ── Trigger (D1: ComboBox-identical recipes) ──

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor =
            IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.BorderHover
            : Tokens.Border;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible ? FocusRing.Default(Tokens) : null,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        float iconSize = 16f;
        float iconX = contentArea.X + w - padding - 2 - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        IconPainter.Stroke(
            ctx,
            IconKind.ChevronDown,
            iconX,
            iconY,
            iconSize,
            Tokens.ForegroundMuted,
            rotationDeg: _chevron.Current
        );

        var textRight = iconX - padding;
        var textX = contentArea.X + padding + 2;
        var textW = System.Math.Max(0f, textRight - textX);

        if (_selectedPath.Count > 0)
        {
            var (prefix, leaf) = ComputeDisplaySegments(textW);
            float x = textX;
            if (!string.IsNullOrEmpty(prefix))
            {
                float pw = ThemeRenderer.MeasureText(prefix, Tokens.FontSizeMd).Width;
                ThemeRenderer.DrawText(
                    ctx,
                    prefix,
                    Tokens.ForegroundMuted,
                    x,
                    contentArea.Y,
                    pw,
                    h,
                    Tokens.FontSizeMd,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1
                );
                x += pw;
            }
            ThemeRenderer.DrawText(
                ctx,
                leaf,
                Tokens.Foreground,
                x,
                contentArea.Y,
                System.Math.Max(0f, textRight - x),
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
        else if (!string.IsNullOrEmpty(Placeholder))
        {
            ThemeRenderer.DrawText(
                ctx,
                Placeholder,
                Tokens.ForegroundSubtle,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
    }

    /// <summary>
    /// Own minimal middle-truncation (BreadcrumbBar is visual precedent only, not shared code): the
    /// leaf always survives; ancestors elide from the front first. Measures with the same
    /// <see cref="Darkraise.Win32UI.Graphics.ThemeRenderer.MeasureText(string, float?, int, float, bool, bool)"/> API used to draw.
    /// </summary>
    private (string Prefix, string Leaf) ComputeDisplaySegments(float availableWidth)
    {
        var texts = new string[_selectedPath.Count];
        for (int i = 0; i < _selectedPath.Count; i++)
            texts[i] = _selectedPath[i].Text;

        string leaf = texts[^1];
        if (texts.Length == 1)
            return FitsWidth(leaf, availableWidth) ? ("", leaf) : ("", TruncateTail(leaf, availableWidth));

        var ancestors = texts[..^1];
        string fullPrefix = string.Join(" / ", ancestors) + " / ";
        if (FitsWidth(fullPrefix + leaf, availableWidth))
            return (fullPrefix, leaf);

        for (int drop = 1; drop <= ancestors.Length; drop++)
        {
            var remaining = ancestors[drop..];
            string prefix = "… / " + (remaining.Length > 0 ? string.Join(" / ", remaining) + " / " : "");
            if (FitsWidth(prefix + leaf, availableWidth))
                return (prefix, leaf);
        }

        const string minimalPrefix = "… / ";
        float remainingWidth = System.Math.Max(0f, availableWidth - MeasureWidth(minimalPrefix));
        return (minimalPrefix, TruncateTail(leaf, remainingWidth));
    }

    private static float MeasureWidth(string s) => ThemeRenderer.MeasureText(s, Tokens.FontSizeMd).Width;

    private static bool FitsWidth(string s, float w) => MeasureWidth(s) <= w;

    private static string TruncateTail(string s, float w)
    {
        if (FitsWidth(s, w))
            return s;
        for (int len = s.Length - 1; len > 0; len--)
        {
            string candidate = s[..len] + "…";
            if (FitsWidth(candidate, w))
                return candidate;
        }
        return "…";
    }

    // ── Selection plumbing ──

    private void SetSelectionPath(List<CascadeNode> path, bool raiseEvent)
    {
        if (PathEquals(_selectedPath, path))
            return;
        _selectedPath.Clear();
        _selectedPath.AddRange(path);
        Invalidate();
        if (raiseEvent)
            SelectionChanged?.Invoke(SelectedNode);
    }

    private static bool PathEquals(List<CascadeNode> a, List<CascadeNode> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
            if (!ReferenceEquals(a[i], b[i]))
                return false;
        return true;
    }

    private static List<CascadeNode>? FindPath(List<CascadeNode> nodes, CascadeNode target)
    {
        foreach (var n in nodes)
        {
            if (ReferenceEquals(n, target))
                return [n];
            var sub = FindPath(n.Children, target);
            if (sub is not null)
            {
                sub.Insert(0, n);
                return sub;
            }
        }
        return null;
    }

    /// <summary>D5 commit: called by <see cref="CascadeOverlay"/> on a leaf click/Enter, or a branch
    /// click/Enter under <see cref="AllowBranchSelection"/>. Closes and returns focus to the trigger
    /// (the 4.3 stack) — the trigger never loses keyboard focus while the popover is open, so no
    /// explicit focus call is needed, mirroring <see cref="ComboBox"/>.</summary>
    internal void CommitFromOverlay(List<CascadeNode> path)
    {
        _committing = true;
        SetSelectionPath(path, raiseEvent: true);
        _popover!.IsOpen = false;
    }

    // ── Popover wiring (D3, D5, D6, D7) ──

    protected internal override void OnClick()
    {
        EnsurePopover();
        if (!IsOpen)
            BeginOpenSequence();
        base.OnClick();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        if (!IsOpen)
        {
            // D6: closed opens like ComboBox — Down/Enter/Space.
            if (keyCode is VirtualKeys.Down or VirtualKeys.Return or VirtualKeys.Space)
            {
                EnsurePopover();
                BeginOpenSequence();
                _popover!.IsOpen = true;
                return true;
            }
            return false;
        }

        switch (keyCode)
        {
            case VirtualKeys.Down:
                _overlay!.MoveHighlight(1);
                return true;
            case VirtualKeys.Up:
                _overlay!.MoveHighlight(-1);
                return true;
            case VirtualKeys.Home:
                _overlay!.MoveToFirst();
                return true;
            case VirtualKeys.End:
                _overlay!.MoveToLast();
                return true;
            case VirtualKeys.Right:
                _overlay!.DrillHighlighted();
                return true;
            case VirtualKeys.Left:
            case VirtualKeys.Back:
                _overlay!.GoBack();
                return true;
            case VirtualKeys.Return:
                return HandleEnter();
            // VK_ESCAPE: no local branch — Popover.DismissForEscape closes the dropdown before this
            // ever runs (InputRouter.HandleEscape), same as ComboBox. The pre-open snapshot restore
            // lives in OnPopoverClosed, which that close path also reaches.
        }
        return false;
    }

    private bool HandleEnter()
    {
        var node = _overlay!.HighlightedNode;
        if (node is null)
            return true;
        if (node.HasChildren && !AllowBranchSelection)
        {
            _overlay.DrillInto(node);
            return true;
        }
        var path = new List<CascadeNode>(_overlay.StackPath.Count + 1);
        path.AddRange(_overlay.StackPath);
        path.Add(node);
        CommitFromOverlay(path);
        return true;
    }

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        var w = HasExplicitWidth ? AuthoredWidth : System.Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        InvalidateBoxStyle();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        InvalidateBoxStyle();
    }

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

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _overlay?.Invalidate();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _overlay = new CascadeOverlay(this);

        _popover = new Popover
        {
            Target = this,
            Content = _overlay,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = Popover.NoContentPadding,
            // D3/D1: matches ComboBox — the trigger toggles open/closed itself via OnClick, so the
            // popover must not also treat a click back on the trigger as an outside dismiss.
            DismissOnTriggerClick = false,
        };
        _overlay.RequestResize = _popover.SyncContentSize;
        _popover.Opened += () =>
        {
            RotateChevron(180f);
            InvalidateBoxStyle();
            Invalidate();
        };
        _popover.Closed += OnPopoverClosed;
    }

    private void BeginOpenSequence()
    {
        _preOpenSnapshot = [.. _selectedPath];
        _committing = false;
        _overlay!.SyncToSelection();
    }

    /// <summary>
    /// D6: "Esc cancels everything, restoring the pre-open value" — and, per selection.md, so does
    /// any other non-commit close (click-away, a trigger re-click). Reached for EVERY close
    /// (commit included), so it only restores when <see cref="_committing"/> was never armed by
    /// <see cref="CommitFromOverlay"/>; restoring the already-current value is a harmless no-op
    /// (<see cref="SetSelectionPath"/> short-circuits on an unchanged path), which is what makes this
    /// safe to run unconditionally rather than needing to distinguish Esc from click-away.
    /// </summary>
    private void OnPopoverClosed()
    {
        _overlay?.ForceSettle();
        if (!_committing && _preOpenSnapshot is not null)
            SetSelectionPath(_preOpenSnapshot, raiseEvent: true);
        _committing = false;
        _preOpenSnapshot = null;
        RotateChevron(0f);
        InvalidateBoxStyle();
        Invalidate();
    }

    private void RotateChevron(float targetDeg)
    {
        _chevron.To(targetDeg);
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (!_chevron.Tick(deltaMs))
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    // ── Test seams (HWND-free — never create a real popup; mirrors ComboBox.MarkOpenForTest) ──

    internal void MarkOpenForTest()
    {
        EnsurePopover();
        BeginOpenSequence();
        _popover!.MarkOpenForTest();
    }

    internal Popover? PopoverForTest => _popover;

    internal CascadeOverlay? OverlayForTest => _overlay;

    internal float ChevronAngleForTest => _chevron.Current;
}
