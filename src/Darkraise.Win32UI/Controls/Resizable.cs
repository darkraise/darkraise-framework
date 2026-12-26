namespace Darkraise.Win32UI.Controls;

using System.Collections.Generic;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A resizable split of two or more panels separated by draggable handles — mirrors the web
/// template's <c>&lt;ResizablePanelGroup&gt;</c>. Panel sizes are percentages of the available space
/// that sum to 100 across the panels not collapsed; dragging a handle redistributes size between
/// its two adjacent panels only, honouring each panel's <see cref="AddPanel"/> min/max. Use
/// <see cref="Left"/>/<see cref="Right"/> (and <see cref="LeftFraction"/>) for the common two-pane
/// case, or <see cref="AddPanel"/> for more. <see cref="SetPanelCollapsed"/> hides a pane without
/// removing it.
/// </summary>
public class Resizable : ContainerControl, Graphics.IFrameTickable
{
    private sealed class PanelInfo
    {
        public Control? Content;
        public float Size; // percent (computed each Normalize); what PerformLayout uses
        public float Requested; // user/drag-requested percent for a fixed panel (the ratio source)
        public bool Auto = true; // size is auto-distributed rather than user-fixed
        public float Min;
        public float Max = 100f;
        public int MinPixels; // 0 = unset
        public int MaxPixels; // 0 = unset
        public (float Requested, bool Auto)? Initial; // as declared, taken before the first resize; a reset brings it back
        public bool Collapsed; // hidden with a zero share; Requested keeps the share to restore
    }

    private readonly List<PanelInfo> _panels = [];
    private readonly List<ResizableHandle> _handles = [];

    // Reused by the pixel passes, which run at every new extent — every frame of a window drag — so
    // they allocate nothing.
    private readonly List<PanelInfo> _floorOrder = [];
    private readonly List<PanelInfo> _freePanels = [];

    private Orientation _orientation = Orientation.Horizontal;
    private float _leftFraction = 0.5f;
    private bool _leftFractionSet;
    private bool _suspendLayout;

    // The extent the pixel bounds were last resolved for, 0 when they have to be again. The live split stays as a
    // drag leaves it until the extent changes.
    private int _resolvedExtent;

    // The handle moved since the panels last showed their declared split, -1 once a second one was.
    private int? _movedHandle;

    public Resizable()
    {
        UsesBoxModel = true;
    }

    public Orientation Orientation
    {
        get => _orientation;
        set
        {
            if (_orientation == value)
                return;
            _orientation = value;
            foreach (var h in _handles)
                h.UpdateCursor(value);
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Thickness of each divider band, in pixels (the grab area).</summary>
    public int HandleSize { get; set; } = 8;

    /// <summary>Whether each divider shows its centre grip dots.</summary>
    public bool ShowGrip
    {
        get => _showGrip;
        set
        {
            _showGrip = value;
            foreach (var h in _handles)
                h.ShowGrip = value;
            Invalidate();
        }
    }
    private bool _showGrip = true;

    /// <summary>How each divider band is drawn. Both styles paint the grip dots while <see cref="ShowGrip"/> is true.</summary>
    public ResizeHandleStyle HandleStyle
    {
        get => _handleStyle;
        set
        {
            _handleStyle = value;
            foreach (var h in _handles)
                h.HandleStyle = value;
            Invalidate();
        }
    }
    private ResizeHandleStyle _handleStyle = ResizeHandleStyle.Line;

    public Control? Left
    {
        get => _panels.Count > 0 ? _panels[0].Content : null;
        set => SetPanelContent(0, value);
    }

    public Control? Right
    {
        get => _panels.Count > 1 ? _panels[1].Content : null;
        set => SetPanelContent(1, value);
    }

    /// <summary>Two-pane convenience: the first panel's share of the split, 0..1.</summary>
    public float LeftFraction
    {
        get => _panels.Count > 0 ? _panels[0].Size / 100f : _leftFraction;
        set
        {
            _leftFraction = System.Math.Clamp(value, 0f, 1f);
            _leftFractionSet = true;
            Normalize();
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>The first panel's share of the split as declared, set or moved by the user, 0..1. Unlike
    /// <see cref="LeftFraction"/>, which reads the live split, it leaves out the panels' bounds and a
    /// collapse, so it is the one to store: a narrow window's pixel floor raises the live share, and
    /// restoring that would widen the panel. A resize that a bound keeps from moving the panel leaves it,
    /// and a reset brings back the declared share. In a split of more than two panels a move of another
    /// handle can change it as well, since they all then ask for what they show. While
    /// <see cref="LeftPreferredWidth"/> applies, it is the share that width gives, bounds included; store
    /// the width then.</summary>
    public float LeftRequestedFraction => _panels.Count == 0 ? _leftFraction : Share(_panels[0], withCollapsed: true);

    /// <summary>Raised once a handle drag ends, carrying the current <see cref="LeftFraction"/> (0..1).
    /// Every handle re-raises this, not just the one adjacent to the left panel: with three or more
    /// panels a middle/right handle's drag leaves <see cref="LeftFraction"/> unchanged (only the
    /// dragged pair moves — see <see cref="ApplyResize"/>), so the value carried is simply whatever
    /// <see cref="LeftFraction"/> is at that moment. Never raised by assigning <see cref="LeftFraction"/>
    /// directly — only a completed pointer drag commits, so loading a persisted width doesn't echo
    /// straight back into a save.</summary>
    public event System.Action<float>? LeftFractionCommitted;

    /// <summary>Two-pane convenience: holds the first panel at this width, in DIP (layout units), at
    /// every layout, capped by <see cref="LeftPreferredMaxFraction"/> of the extent after the handle
    /// and clamped by the panel's own bounds (its min/max and pixel limits). While it applies, the
    /// share it gives is also the panel's requested and initial split, so a rebuild or a reset lands
    /// on it. A resize that really moves the share (a drag step, a nudge, a snap or a reset) clears
    /// it, and from then on the share holds as usual. Applies only while the split has two panels
    /// and neither is collapsed; setting it never raises <see cref="LeftFractionCommitted"/>.</summary>
    public int? LeftPreferredWidth
    {
        get => _leftPreferredWidth;
        set
        {
            _leftPreferredWidth = value;
            RequestHostLayout();
            Invalidate();
        }
    }
    private int? _leftPreferredWidth;

    /// <summary>Sets <see cref="LeftPreferredWidth"/> without asking the host for a layout, for a subclass whose
    /// preferred width follows from its own extent and is resolved inside <see cref="PerformLayout"/>, before the base
    /// pass that applies it. A null <see cref="LeftPreferredWidth"/> there says a resize ended the preference.</summary>
    protected void SeedLeftPreferredWidth(int width) => _leftPreferredWidth = width;

    /// <summary>The largest share of the extent after the handle, 0..1, that
    /// <see cref="LeftPreferredWidth"/> may take (default 1).</summary>
    public float LeftPreferredMaxFraction
    {
        get => _leftPreferredMaxFraction;
        set
        {
            _leftPreferredMaxFraction = System.Math.Clamp(value, 0f, 1f);
            RequestHostLayout();
            Invalidate();
        }
    }
    private float _leftPreferredMaxFraction = 1f;

    /// <summary>Sets the two-pane split as <see cref="LeftFraction"/> does, but without asking the host
    /// for a layout — for a subclass that re-seeds the split from inside its own
    /// <see cref="PerformLayout"/>, where the host is already mid-pass and asking again would nest a
    /// second one. Never raises <see cref="LeftFractionCommitted"/>.</summary>
    protected void SeedLeftFraction(float fraction)
    {
        _leftFraction = System.Math.Clamp(fraction, 0f, 1f);
        _leftFractionSet = true;
        Normalize();
    }

    /// <summary>Append a panel. <paramref name="size"/> is a percentage (0 = auto/even); min/max clamp it.
    /// <paramref name="minPixels"/> (0 = unset) is a floor in pixels for a panel whose content has a
    /// hard extent its percentage share cannot express — a minimum editor width, say. It holds at every
    /// layout as well as on drags, and it outranks <paramref name="maxSize"/> where the two disagree.
    /// <paramref name="maxPixels"/> (0 = unset) is the matching ceiling: it holds at every layout as
    /// well as on drags, outranks <paramref name="minSize"/>, and the share above it goes to the panels
    /// it does not cap, so a side pane declared as a percentage stops growing with the window. Where
    /// every panel is at its ceiling, the rest of the extent stays empty.</summary>
    public void AddPanel(
        Control content,
        float size = 0f,
        float minSize = 0f,
        float maxSize = 100f,
        int minPixels = 0,
        int maxPixels = 0
    )
    {
        System.ArgumentNullException.ThrowIfNull(content);
        Restructure(() =>
        {
            _panels.Add(
                new PanelInfo
                {
                    Content = content,
                    Size = size,
                    Requested = size,
                    Auto = size <= 0f,
                    Min = System.Math.Clamp(minSize, 0f, 100f),
                    Max = System.Math.Clamp(maxSize, 0f, 100f),
                    MinPixels = System.Math.Max(minPixels, 0),
                    MaxPixels = System.Math.Max(maxPixels, 0),
                }
            );
            Add(content);
        });
    }

    /// <summary>Collapse or restore one pane. A collapsed pane stays in the tree — never removed, never
    /// disposed — but is hidden, takes no share of the extent, and the handle(s) beside it are hidden,
    /// so the remaining panes fill the group. Restoring brings back the share it had before.</summary>
    /// <remarks>A collapsed pane's min/max and pixel bounds claim nothing, and when a collapse leaves a
    /// single pane showing, that pane fills the group whatever its own bounds say. With the middle pane
    /// of three collapsed, its neighbours meet with no handle between them. Collapsing never raises
    /// <see cref="LeftFractionCommitted"/>; <see cref="LeftFraction"/> reads the live split, so it
    /// reports 1 or 0 while one pane of a two-pane split is collapsed.</remarks>
    public void SetPanelCollapsed(int index, bool collapsed)
    {
        System.ArgumentOutOfRangeException.ThrowIfNegative(index);
        System.ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _panels.Count);
        var panel = _panels[index];
        if (panel.Collapsed == collapsed)
            return;
        CancelReset();
        Restructure(() =>
        {
            panel.Collapsed = collapsed;
            panel.Content?.SetVisibleWithoutLayout(!collapsed);
        });
    }

    /// <summary>Changes the pixel floor of the pane at <paramref name="index"/> (0 = unset; see
    /// <see cref="AddPanel"/>). The declared or dragged split is kept, so a lower floor gives back the share the
    /// higher one took.</summary>
    public void SetMinPixels(int index, int minPixels)
    {
        System.ArgumentOutOfRangeException.ThrowIfNegative(index);
        System.ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _panels.Count);
        var panel = _panels[index];
        minPixels = System.Math.Max(minPixels, 0);
        if (panel.MinPixels == minPixels)
            return;
        panel.MinPixels = minPixels;
        Normalize();
        RequestHostLayout();
        Invalidate();
    }

    /// <summary>Whether the pane at <paramref name="index"/> is collapsed by
    /// <see cref="SetPanelCollapsed"/>.</summary>
    public bool IsPanelCollapsed(int index)
    {
        System.ArgumentOutOfRangeException.ThrowIfNegative(index);
        System.ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _panels.Count);
        return _panels[index].Collapsed;
    }

    private bool HandleShown(int handleIndex) => !_panels[handleIndex].Collapsed && !_panels[handleIndex + 1].Collapsed;

    private int ShownHandleCount()
    {
        int count = 0;
        for (int i = 0; i + 1 < _panels.Count; i++)
            if (HandleShown(i))
                count++;
        return count;
    }

    private void SyncHandleVisibility()
    {
        for (int i = 0; i < _handles.Count && i + 1 < _panels.Count; i++)
            _handles[i].SetVisibleWithoutLayout(HandleShown(i));
    }

    // The one pane left showing when a collapse hides all the others. A group declared with a single
    // pane is not this case: its bounds still apply as they always have.
    private PanelInfo? LonePaneAfterCollapse()
    {
        PanelInfo? lone = null;
        int shown = 0;
        foreach (var p in _panels)
        {
            if (p.Collapsed)
                continue;
            lone = p;
            shown++;
        }
        return shown == 1 && _panels.Count > 1 ? lone : null;
    }

    private void SetPanelContent(int index, Control? value)
    {
        while (_panels.Count <= index)
            _panels.Add(new PanelInfo());

        var slot = _panels[index];
        if (ReferenceEquals(slot.Content, value))
            return;
        Restructure(() =>
        {
            if (slot.Content is not null)
                Remove(slot.Content); // disposes the replaced content (matches replace semantics)
            slot.Content = value;
            if (value is not null)
            {
                if (slot.Collapsed)
                    value.SetVisibleWithoutLayout(false);
                Add(value);
            }
        });
    }

    // Apply a structural change with layout suspended so the children's Add()/Remove() (each of which
    // relayouts) don't arrange against an incomplete handle set, then run one complete layout.
    private void Restructure(System.Action mutate)
    {
        _suspendLayout = true;
        mutate();
        EnsureHandles();
        SyncHandleVisibility();
        Normalize();
        _suspendLayout = false;
        PerformLayout();
        RequestHostLayout();
        Invalidate();
    }

    private void EnsureHandles()
    {
        int needed = System.Math.Max(0, _panels.Count - 1);
        while (_handles.Count < needed)
        {
            var h = new ResizableHandle(this)
            {
                Index = _handles.Count,
                ShowGrip = _showGrip,
                HandleStyle = _handleStyle,
            };
            // A pane collapsed mid-gesture leaves the split at 1 or 0; committing that would persist it.
            h.DragCompleted += () =>
            {
                if (HandleShown(h.Index))
                    OnHandleDragCompleted();
            };
            _handles.Add(h);
            Add(h);
        }
        while (_handles.Count > needed)
        {
            var h = _handles[^1];
            _handles.RemoveAt(_handles.Count - 1);
            Remove(h);
        }
    }

    // Distribute "auto" panels and the two-pane LeftFraction seed, then renormalize to sum 100.
    private void Normalize()
    {
        if (_panels.Count == 0)
            return;
        _resolvedExtent = 0;
        _resetSizes.Clear();

        if (_leftFractionSet && _panels.Count == 2)
        {
            _panels[0].Requested = _leftFraction * 100f;
            _panels[0].Auto = false;
            _panels[1].Requested = (1f - _leftFraction) * 100f;
            _panels[1].Auto = false;
            _leftFractionSet = false; // one-shot: a later drag/normalize keeps the live split
        }

        // Fixed panels restart from their requested ratio so a prior single-panel renormalize
        // (which inflates a lone panel to 100%) does not compound on later structural changes.
        var (auto, sum) = DeclaredShares(withCollapsed: false);
        float factor = sum > 0.01f && System.Math.Abs(sum - 100f) > 0.01f ? 100f / sum : 1f;
        foreach (var p in _panels)
            p.Size = p.Collapsed ? 0f : (p.Auto ? auto : p.Requested) * factor;

        if (LonePaneAfterCollapse() is { } lone)
        {
            lone.Size = 100f;
            return;
        }
        ClampToConstraints();
    }

    // The declared split before any bound: the share of each auto panel, and the sum of all the shares,
    // which is 100 unless the fixed ones ask for more or, without an auto panel, for less. With initial, as it
    // was before the first resize.
    private (float Auto, float Sum) DeclaredShares(bool withCollapsed, bool initial = false)
    {
        float fixedSum = 0f;
        int autos = 0;
        int counted = 0;
        foreach (var p in _panels)
        {
            if (p.Collapsed && !withCollapsed)
                continue;
            counted++;
            var (requested, isAuto) = Declared(p, initial);
            if (isAuto)
                autos++;
            else
                fixedSum += requested;
        }
        if (autos == 0)
            return (0f, fixedSum);

        // When the fixed panels already fill (or over-fill) the group, give each auto an even
        // share rather than 0 so a late-added pane is visible; the caller scales the sum back to 100.
        // Shares a resize left add up to 100 only up to rounding.
        float remaining = 100f - fixedSum;
        float each = remaining > 0.01f ? remaining / autos : 100f / counted;
        return (each, fixedSum + autos * each);
    }

    private static (float Requested, bool Auto) Declared(PanelInfo panel, bool initial) =>
        initial && panel.Initial is { } first ? first : (panel.Requested, panel.Auto);

    // One panel's part of the declared split, 0..1.
    private float Share(PanelInfo panel, bool withCollapsed, bool initial = false)
    {
        var (auto, sum) = DeclaredShares(withCollapsed, initial);
        var (requested, isAuto) = Declared(panel, initial);
        return sum > 0.01f ? (isAuto ? auto : requested) / sum : 0f;
    }

    // Pull every panel into its [Min, Max] then redistribute the residual across panels that still
    // have headroom, so per-panel min/max hold at rest — not only after a drag.
    private void ClampToConstraints()
    {
        for (int iteration = 0; iteration < 4; iteration++)
        {
            float sum = 0f;
            foreach (var p in _panels)
            {
                if (p.Collapsed)
                    continue;
                p.Size = System.Math.Clamp(p.Size, p.Min, p.Max);
                sum += p.Size;
            }
            float residual = 100f - sum;
            if (System.Math.Abs(residual) < 0.01f)
                return;

            float headroom = 0f;
            foreach (var p in _panels)
                if (!p.Collapsed)
                    headroom += residual > 0f ? p.Max - p.Size : p.Size - p.Min;
            if (headroom < 0.01f)
                return; // constraints cannot sum to 100; leave the closest feasible layout

            foreach (var p in _panels)
            {
                if (p.Collapsed)
                    continue;
                float room = residual > 0f ? p.Max - p.Size : p.Size - p.Min;
                p.Size += residual * (room / headroom);
            }
        }
    }

    // Pixel bounds cannot be resolved once and stored: they are a percentage of an extent that
    // changes on every resize, and Width is zero while the panels are being declared. So they are
    // converted fresh against the extent actually available at the moment they are needed.
    private static (float Min, float Max) EffectiveBounds(PanelInfo panel, int usableExtent)
    {
        float min = panel.Min;
        float max = panel.Max;
        if (usableExtent <= 0)
            return (min, max);

        // Bounds the caller declared can contradict each other. As in a layout, a pixel floor outranks the percentages and a
        // pixel ceiling all of them, so the range never inverts, which would make the arrange arithmetic go negative. The
        // pair is in percent but is not confined to 0..100 — a floor wider than the whole extent converts to more than 100
        // (560px of 400 is 140%) — so a caller must treat it as a comparison range, not as a share.
        if (panel.MinPixels > 0)
        {
            min = System.Math.Max(min, panel.MinPixels * 100f / usableExtent);
            max = System.Math.Max(min, max);
        }
        if (panel.MaxPixels > 0)
        {
            max = System.Math.Min(max, panel.MaxPixels * 100f / usableExtent);
            min = System.Math.Min(min, max);
        }
        return (min, max);
    }

    private int UsableExtent()
    {
        int total = Orientation == Orientation.Horizontal ? Width : Height;
        return total - ShownHandleCount() * HandleSize;
    }

    // Builds the live split from what the panels ask for, within their pixel bounds, once per extent.
    private void ResolvePixelBounds()
    {
        int usableExtent = UsableExtent();
        if (_resolvedExtent == usableExtent)
            return;
        ApplyPixelFloors(usableExtent);
        ApplyPixelCeilings(usableExtent);
        _resolvedExtent = usableExtent;
    }

    /// <summary>
    /// Resolves the panels' pixel floors against the extent actually available, then keeps the
    /// percentages summing to 100. When every floor fits, each panel short of its floor is raised to it
    /// and the panels the floor did not move give the difference back. When the floors together outgrow
    /// the extent, they are granted largest first until one no longer fits; that panel and every
    /// smaller one then split what is left in proportion to their floors. With a 560px panel beside a
    /// 180px one: 900px of extent gives 560/340, 700px gives 560/140, and 400px gives 303/97.
    /// </summary>
    /// <remarks>
    /// Granting largest-first is a step, not a continuous function, so there is a band in which a panel
    /// reaches zero: with those same two floors the 180px panel gets 136px at an extent of 559 and 0px
    /// at 560, where the larger floor turns out to fit and takes the lot. No single policy holds all
    /// three numbers above and stays continuous, so a consumer is expected to keep that band out of
    /// reach by giving its window a minimum size above the sum of its floors.
    /// </remarks>
    private void ApplyPixelFloors(int usableExtent)
    {
        if (usableExtent <= 0 || LonePaneAfterCollapse() is not null)
            return;

        int demanded = 0;
        foreach (var p in _panels)
            if (!p.Collapsed)
                demanded += p.MinPixels;
        if (demanded == 0)
            return;

        // Rebuild the declared split before resolving the floors. Otherwise each layout starts from the
        // previous one's floored percentages, so narrowing the window and widening it again strands the
        // panels wherever the narrow extent pushed them — and LeftFraction, which reads Size and is what
        // a host persists, would carry that away. Requested is untouched by the pixel passes, so it is
        // the state to rebuild from, and this restores the auto panels' even share along with it.
        Normalize();

        if (demanded <= usableExtent)
        {
            // A panel that made room for a floor can come short of its own.
            while (RaiseToFloors(usableExtent)) { }
            return;
        }

        _floorOrder.Clear();
        foreach (var p in _panels)
        {
            if (p.MinPixels == 0 || p.Collapsed)
                continue;
            int at = _floorOrder.Count;
            while (at > 0 && _floorOrder[at - 1].MinPixels < p.MinPixels)
                at--;
            _floorOrder.Insert(at, p); // descending by floor, ties keeping order of addition
        }

        int remaining = usableExtent;
        int firstStarved = _floorOrder.Count;
        for (int i = 0; i < _floorOrder.Count; i++)
        {
            var p = _floorOrder[i];
            if (p.MinPixels > remaining)
            {
                firstStarved = i;
                break;
            }
            p.Size = p.MinPixels * 100f / usableExtent;
            remaining -= p.MinPixels;
        }

        int share = 0;
        for (int i = firstStarved; i < _floorOrder.Count; i++)
            share += _floorOrder[i].MinPixels;
        for (int i = firstStarved; i < _floorOrder.Count; i++)
        {
            var p = _floorOrder[i];
            p.Size = share > 0 ? remaining * (p.MinPixels / (float)share) * 100f / usableExtent : 0f;
        }

        // The floors have claimed the whole extent, so a panel without one has no room left.
        foreach (var p in _panels)
            if (p.MinPixels == 0)
                p.Size = 0f;
    }

    /// <summary>
    /// Caps every panel above its pixel ceiling and hands the surplus share to the panels below theirs, in
    /// proportion to their shares, or evenly where those have none. Runs after the floors, from the same
    /// rebuilt split, so widening a window past a cap and narrowing it again restores the declared split.
    /// </summary>
    private void ApplyPixelCeilings(int usableExtent)
    {
        if (usableExtent <= 0 || LonePaneAfterCollapse() is not null)
            return;

        bool anyCap = false;
        int demanded = 0;
        foreach (var p in _panels)
        {
            if (p.Collapsed)
                continue;
            anyCap |= p.MaxPixels > 0;
            demanded += p.MinPixels;
        }
        if (!anyCap)
            return;

        // The floors pass rebuilt the split only when it had floors to resolve.
        if (demanded == 0)
            Normalize();

        // A panel can reach its own ceiling with the surplus it takes.
        float surplus;
        do
        {
            surplus = 0f;
            float freeSum = 0f;
            _freePanels.Clear();
            foreach (var p in _panels)
            {
                if (p.Collapsed)
                    continue;
                float cap = p.MaxPixels * 100f / usableExtent;
                if (p.MaxPixels > 0 && p.Size >= cap)
                {
                    surplus += p.Size - cap;
                    p.Size = cap;
                }
                else
                {
                    _freePanels.Add(p);
                    freeSum += p.Size;
                }
            }
            foreach (var p in _freePanels)
                p.Size += surplus * (freeSum > 0f ? p.Size / freeSum : 1f / _freePanels.Count);
        } while (surplus > 0f);
    }

    // Raises every panel short of its pixel floor, then takes the difference back out of the panels
    // above theirs. It comes out of each of those panels' headroom above its declared Min first,
    // so a percentage minimum survives a neighbour's pixel floor wherever both can hold at once; only
    // when every one of them already sits on its Min does the remainder come out of the Mins.
    // False once there is nothing to raise.
    private bool RaiseToFloors(int usableExtent)
    {
        _freePanels.Clear();
        bool anyShort = false;
        float raised = 0f;
        float freeSum = 0f;
        foreach (var p in _panels)
        {
            if (p.Collapsed)
                continue;
            float floor = p.MinPixels * 100f / usableExtent;
            if (floor >= p.Size)
            {
                anyShort |= floor > p.Size;
                p.Size = floor;
                raised += floor;
            }
            else
            {
                _freePanels.Add(p);
                freeSum += p.Size;
            }
        }
        float leftover = System.Math.Max(0f, 100f - raised);
        float reduction = freeSum - leftover;
        if (!anyShort || reduction <= 0f)
            return false;

        float headroom = 0f;
        foreach (var p in _freePanels)
            headroom += System.Math.Max(0f, p.Size - p.Min);

        if (reduction <= headroom)
        {
            foreach (var p in _freePanels)
                p.Size -= reduction * (System.Math.Max(0f, p.Size - p.Min) / headroom);
            return true;
        }

        // The declared minimums cannot all hold beside the floors; scale what is left of them so the
        // panels still fill the extent exactly rather than overflowing it.
        float basis = 0f;
        foreach (var p in _freePanels)
            basis += System.Math.Min(p.Size, p.Min);
        foreach (var p in _freePanels)
            p.Size = basis > 0f ? System.Math.Min(p.Size, p.Min) * (leftover / basis) : 0f;
        return true;
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        // A split container fills its slot; honour an explicit size, otherwise take what's offered.
        // Panels are percent-based — there is no natural pixel total under an unbounded constraint, so
        // fall back to each panel's own hug measure: summed (+ handle bands) on the main axis, maxed on
        // the cross axis.
        bool horizontal = Orientation == Orientation.Horizontal;
        int w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : horizontal ? NaturalMainExtent()
            : NaturalCrossExtent();
        int h =
            HasExplicitHeight ? AuthoredHeight
            : available.Height < int.MaxValue / 2 ? available.Height
            : horizontal ? NaturalCrossExtent()
            : NaturalMainExtent();
        return new Layout.Size(w, h);
    }

    private int NaturalMainExtent()
    {
        int sum = 0;
        foreach (var p in _panels)
            if (p.Content is { } c && !p.Collapsed)
            {
                var natural = c.Measure(new Layout.Size(int.MaxValue, int.MaxValue));
                sum += Orientation == Orientation.Horizontal ? natural.Width : natural.Height;
            }
        return sum + ShownHandleCount() * HandleSize;
    }

    private int NaturalCrossExtent()
    {
        int max = 0;
        foreach (var p in _panels)
            if (p.Content is { } c && !p.Collapsed)
            {
                var natural = c.Measure(new Layout.Size(int.MaxValue, int.MaxValue));
                max = System.Math.Max(max, Orientation == Orientation.Horizontal ? natural.Height : natural.Width);
            }
        return max;
    }

    /// <summary>Panel contents and handles are placed by <see cref="PerformLayout"/> from the panel
    /// model, so the base pass must leave them alone.</summary>
    protected override bool ArrangesChildrenItself => true;

    public override void PerformLayout()
    {
        if (_suspendLayout)
            return;
        base.PerformLayout();
        if (_panels.Count == 0)
            return;

        bool horizontal = Orientation == Orientation.Horizontal;
        int total = horizontal ? Width : Height;
        int cross = horizontal ? Height : Width;
        if (total <= 0 || cross <= 0)
            return;

        int handleCount = _panels.Count - 1;
        float available = total - ShownHandleCount() * HandleSize;
        if (available <= 0f)
            return;

        ResolvePixelBounds();
        ApplyPreferredWidth(available);

        float accPercent = 0f;
        int handlesBefore = 0;
        for (int i = 0; i < _panels.Count; i++)
        {
            int start = (int)System.MathF.Round(accPercent / 100f * available) + handlesBefore * HandleSize;
            accPercent += _panels[i].Size;
            int end = (int)System.MathF.Round(accPercent / 100f * available) + handlesBefore * HandleSize;

            ArrangeAt(_panels[i].Content, start, end - start, cross, horizontal);
            // A panel's Add() relayouts before its handle is created; tolerate the transient gap
            // (EnsureHandles triggers a complete relayout right after).
            if (i < handleCount && i < _handles.Count)
            {
                bool shown = HandleShown(i);
                ArrangeAt(_handles[i], end, shown ? HandleSize : 0, cross, horizontal);
                if (shown)
                    handlesBefore++;
            }
        }
    }

    // Runs after the pixel floors and ceilings. The share is written to Requested and Initial as well
    // as Size, so a later rebuild from Requested or a reset to Initial lands on the preferred width.
    private void ApplyPreferredWidth(float available)
    {
        if (_leftPreferredWidth is not { } width || _panels.Count != 2 || _panels[0].Collapsed || _panels[1].Collapsed)
            return;
        var (min, max) = EffectiveBounds(_panels[0], (int)available);
        // The right pane's bounds narrow the range as a drag's do (ApplyResize); when the two panes'
        // bounds cannot both hold, the left pane keeps its own.
        var (bMin, bMax) = EffectiveBounds(_panels[1], (int)available);
        float lo = System.Math.Max(min, 100f - bMax);
        float hi = System.Math.Min(max, 100f - bMin);
        if (lo <= hi)
            (min, max) = (lo, hi);
        float preferred = System.Math.Min(width, _leftPreferredMaxFraction * available) * 100f / available;
        float share = System.Math.Clamp(System.Math.Clamp(preferred, min, max), 0f, 100f);
        SetPreferredShare(_panels[0], share);
        SetPreferredShare(_panels[1], 100f - share);
    }

    private static void SetPreferredShare(PanelInfo panel, float share)
    {
        panel.Size = share;
        panel.Requested = share;
        panel.Auto = false;
        panel.Initial = (share, false);
    }

    private static void ArrangeAt(Control? c, int start, int size, int cross, bool horizontal)
    {
        if (c is null)
            return;
        if (size < 0)
            size = 0;
        c.IsVisualNode = true;
        c.ArrangeOverride(horizontal ? new Rectangle(start, 0, size, cross) : new Rectangle(0, start, cross, size));
    }

    // Drive a handle drag: pointer is in the owner's content space along the main axis.
    internal void ResizeFromHandle(int handleIndex, float pointer)
    {
        if (handleIndex < 0 || handleIndex >= _panels.Count - 1 || !HandleShown(handleIndex))
            return;
        CancelReset();
        bool horizontal = Orientation == Orientation.Horizontal;
        int total = horizontal ? Width : Height;
        float available = total - ShownHandleCount() * HandleSize;
        if (available <= 0f)
            return;

        float beforePercent = 0f;
        int handlesBefore = 0;
        for (int k = 0; k < handleIndex; k++)
        {
            beforePercent += _panels[k].Size;
            if (HandleShown(k))
                handlesBefore++;
        }
        float beforePx = beforePercent / 100f * available;

        // pointer = (left panels) + (handles before) + half the dragged handle + (this panel's px).
        float desiredLeftPx = pointer - handlesBefore * HandleSize - HandleSize / 2f - beforePx;
        float desiredLeftPercent = desiredLeftPx / available * 100f;
        ApplyResize(handleIndex, desiredLeftPercent);
        PerformLayout();
        Invalidate();
    }

    internal void NudgeHandle(int handleIndex, float deltaPercent)
    {
        if (handleIndex < 0 || handleIndex >= _panels.Count - 1 || !HandleShown(handleIndex))
            return;
        CancelReset();
        ApplyResize(handleIndex, _panels[handleIndex].Size + deltaPercent);
        PerformLayout();
        Invalidate();
    }

    /// <summary>Home/End (containers.md keyboard): snap the pair to its min/max. ApplyResize clamps
    /// the extreme request to the pair's actual [lo, hi], so 0/100 land exactly on the limits.</summary>
    internal void SnapHandle(int handleIndex, bool toMin)
    {
        if (handleIndex < 0 || handleIndex >= _panels.Count - 1 || !HandleShown(handleIndex))
            return;
        CancelReset();
        ApplyResize(handleIndex, toMin ? 0f : 100f);
        PerformLayout();
        Invalidate();
    }

    // Enter/double-click reset (containers.md): the live split eases back over the 150ms state tempo,
    // ease-in-out; reduced motion (MotionStateMs == 0) and headless (no FrameScheduler) snap instantly.
    private int _resetHandle = -1;
    private float _resetElapsed;
    private bool _resetReportsCommit; // see ResetHandle(reportCommit:)

    // Each panel's size where the ease starts and ends; empty once the live split was built anew meanwhile.
    private readonly List<(float From, float To)> _resetSizes = [];

    /// <param name="handleIndex">The index of the handle to reset.</param>
    /// <param name="reportCommit">True to fire <see cref="LeftFractionCommitted"/> with the settled
    /// fraction once the reset finishes. Both callers — the double-click and the Enter-key paths —
    /// pass true: a reset settles the split at a specific value exactly like a drag ending does, so
    /// both persist it the same way. (Arrow-key nudge/snap change the fraction too without
    /// reporting it — a separate, still-open gap in the "drag ends" contract, deliberately left
    /// alone here.)</param>
    internal void ResetHandle(int handleIndex, bool reportCommit = false)
    {
        if (handleIndex < 0 || handleIndex >= _panels.Count - 1 || !HandleShown(handleIndex))
            return;
        if (_panels[handleIndex].Initial is null)
            return;

        CancelReset();
        var from = _panels.ConvertAll(p => p.Size);
        ResetPair(handleIndex);
        var scheduler = (OwnerWindow ?? FindOwnerWindow())?.FrameScheduler;
        if (ThemeTokens.MotionStateMs <= 0f || scheduler is null)
        {
            PerformLayout();
            Invalidate();
            SettleReset(handleIndex, reportCommit);
            return;
        }

        for (int i = 0; i < _panels.Count; i++)
        {
            _resetSizes.Add((from[i], _panels[i].Size));
            _panels[i].Size = from[i];
        }
        _resetHandle = handleIndex;
        _resetElapsed = 0f;
        _resetReportsCommit = reportCommit;
        TickScheduler = scheduler;
        scheduler.RegisterContinuous(this);
    }

    private void SettleReset(int handleIndex, bool reportCommit)
    {
        if (_movedHandle == handleIndex)
            _movedHandle = null;
        if (reportCommit)
            OnHandleDragCompleted();
    }

    private void CancelReset()
    {
        if (_resetHandle < 0)
            return;
        _resetHandle = -1;
        _resetSizes.Clear();
        _resetReportsCommit = false; // an interrupted reset never settled, so it never commits
        TickScheduler?.UnregisterContinuous(this);
        TickScheduler = null;
    }

    void Graphics.IFrameTickable.OnFrameTick(float deltaMs)
    {
        if (_resetHandle < 0)
        {
            CancelReset();
            return;
        }
        _resetElapsed += deltaMs;
        float duration = ThemeTokens.MotionStateMs;
        float progress = duration <= 0f ? 1f : System.Math.Clamp(_resetElapsed / duration, 0f, 1f);
        float eased = progress < 1f ? Graphics.Easing.Movement(progress) : 1f;
        for (int i = 0; i < _resetSizes.Count; i++)
            _panels[i].Size = _resetSizes[i].From + (_resetSizes[i].To - _resetSizes[i].From) * eased;
        PerformLayout();
        Invalidate();
        if (progress >= 1f && _resetHandle >= 0)
        {
            var (handle, reportCommit) = (_resetHandle, _resetReportsCommit); // read before CancelReset clears them
            CancelReset();
            SettleReset(handle, reportCommit);
        }
    }

    // Set panel[i] toward desiredLeft while keeping the pair (i, i+1) summing constant and both within
    // their min/max — the more-constrained side wins, so the total never drifts (web applyDelta).
    private void ApplyResize(int i, float desiredLeft)
    {
        var a = _panels[i];
        var b = _panels[i + 1];
        var (lo, hi) = PairRange(i);
        if (lo > hi)
            return;
        float newLeft = System.Math.Clamp(desiredLeft, lo, hi);
        // Nothing moved, as at a pixel floor: the requested shares must not take the floor's over.
        if (System.Math.Abs(newLeft - a.Size) < 0.01f)
            return;
        int usableExtent = UsableExtent();
        // A resize that moves the pane by a pixel ends the preferred width; one that lands where the
        // pane already was (a reset to the same split, a snap at the limit) leaves it.
        if (System.MathF.Round(newLeft * usableExtent / 100f) != System.MathF.Round(a.Size * usableExtent / 100f))
            _leftPreferredWidth = null;
        float pairTotal = a.Size + b.Size;
        a.Size = newLeft;
        b.Size = pairTotal - newLeft;
        _movedHandle = _movedHandle is null || _movedHandle == i ? i : -1;
        RequestShares(i, a.Size, b.Size);
    }

    // Puts a pair back. If no other handle was moved, that is the declared split itself. Otherwise the pair takes its declared
    // proportion of the room it has now, and asks for it also where a bound holds a panel off it, so that a wider window
    // shows it: the panel no bound holds asks for what it shows, the other for its part beside that.
    private void ResetPair(int i)
    {
        if (_movedHandle is null || _movedHandle == i)
        {
            foreach (var p in _panels)
                (p.Requested, p.Auto) = Declared(p, initial: true);
            Normalize();
            ResolvePixelBounds();
            return;
        }

        var a = _panels[i];
        var b = _panels[i + 1];
        float left = Share(a, withCollapsed: false, initial: true);
        float right = Share(b, withCollapsed: false, initial: true);
        float scale = (a.Size + b.Size) / (left + right);
        left *= scale;
        right *= scale;
        ApplyResize(i, left);
        if (left > 0f && !IsHeld(a))
            RequestShares(i, a.Size, right * a.Size / left);
        else if (right > 0f && !IsHeld(b))
            RequestShares(i, left * b.Size / right, b.Size);
        else
            RequestShares(i, left, right, othersKeep: true);
    }

    // The range the first panel of a pair can take while the pair keeps its total; inverted when the
    // two panels' bounds cannot both hold.
    private (float Lo, float Hi) PairRange(int i)
    {
        var a = _panels[i];
        var b = _panels[i + 1];
        float pairTotal = a.Size + b.Size;
        int usableExtent = UsableExtent();
        var (aMin, aMax) = EffectiveBounds(a, usableExtent);
        var (bMin, bMax) = EffectiveBounds(b, usableExtent);
        return (System.Math.Max(aMin, pairTotal - bMax), System.Math.Min(aMax, pairTotal - bMin));
    }

    // Whether a bound, and not what the panel asks for, gives it its size.
    private bool IsHeld(PanelInfo panel)
    {
        var (min, max) = EffectiveBounds(panel, UsableExtent());
        return panel.Size <= min + 0.01f || panel.Size >= max - 0.01f;
    }

    // From a resize on the panels ask for what it left, so that the next extent goes on from there: the two of the pair for
    // these sizes, the others for their live ones. A panel that a bound holds beside the pair keeps its share, and with
    // othersKeep they all do.
    private void RequestShares(int i, float left, float right, bool othersKeep = false)
    {
        if (left + right <= 0f)
            return;
        foreach (var p in _panels)
            p.Initial ??= (p.Requested, p.Auto);

        var a = _panels[i];
        var b = _panels[i + 1];
        var shown = _panels.FindAll(p => !p.Collapsed);
        float auto = DeclaredShares(withCollapsed: true).Auto;
        float together = shown.Sum(p => p.Auto ? auto : p.Requested);

        // In percent of the panels shown.
        var held = shown.FindAll(p => p != a && p != b && (othersKeep || IsHeld(p)));
        var kept = held.ConvertAll(p => 100f * Share(p, withCollapsed: false));
        for (int k = 0; k < held.Count; k++)
            held[k].Requested = kept[k];
        var free = shown.FindAll(p => !held.Contains(p));
        float Shows(PanelInfo p) =>
            p == a ? left
            : p == b ? right
            : p.Size;
        float scale = (100f - kept.Sum()) / free.Sum(Shows);
        foreach (var p in free)
            p.Requested = Shows(p) * scale;

        // Auto panels beside a pair of fixed ones stay auto while they ask for the same, so they still take what a collapse
        // frees. Otherwise every panel shown gets a share of its own; together they ask for what they did, so that a
        // collapsed panel gets its part back.
        var autos = shown.FindAll(p => p.Auto);
        if (autos.Count > 0 && !a.Auto && !b.Auto && autos.Max(p => p.Requested) - autos.Min(p => p.Requested) < 0.01f)
            return;
        foreach (var p in shown)
        {
            p.Requested *= together / 100f;
            p.Auto = false;
        }
    }

    private void OnHandleDragCompleted() => LeftFractionCommitted?.Invoke(LeftFraction);

    /// <summary>
    /// Test hook for hosts in other assemblies: stands in for a pointer drag of a handle, which needs a window. Sets
    /// <see cref="LeftFraction"/> and raises <see cref="LeftFractionCommitted"/> once, as
    /// <c>SimulateHandleDragForTest</c> does.
    /// </summary>
    public void CommitLeftFractionForHostTest(float fraction) => SimulateHandleDragForTest(fraction);

    internal int PanelCountForTest => _panels.Count;
    internal int HandleCountForTest => _handles.Count;

    internal float SizeForTest(int i) => _panels[i].Size;

    internal Rectangle PanelRectForTest(int i)
    {
        var c = _panels[i].Content;
        return c is null ? default : new Rectangle(c.X, c.Y, c.Width, c.Height);
    }

    internal ResizableHandle HandleForTest(int i) => _handles[i];

    internal void ResizeFromHandleForTest(int handleIndex, float pointer) => ResizeFromHandle(handleIndex, pointer);

    internal void NudgeHandleForTest(int handleIndex, float deltaPercent) => NudgeHandle(handleIndex, deltaPercent);

    // Sets the state a real drag would leave behind, then commits through the same path a handle's
    // mouse-up uses — not a shortcut that raises the event without touching the real state.
    internal void SimulateHandleDragForTest(float fraction)
    {
        LeftFraction = fraction;
        OnHandleDragCompleted();
    }
}
