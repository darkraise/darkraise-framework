namespace Darkraise.Win32UI.Controls.Tabs;

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs.Animation;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Text;
using Darkraise.Win32UI.Theming;

public partial class TabControl : ContainerControl, IScrollable, IFrameTickable
{
    // Strip sits along the top or left edge; content fills the remainder.
    private const int LeftStripWidth = 160;

    private readonly TabCollection _tabs = new();
    private int _activeTabIndex = -1;
    private Control? _activeContent;
    private Control? _outgoingContent;
    private readonly Dictionary<TabItem, Control> _headerControls = new();
    private readonly Dictionary<TabItem, Control> _factoryContentCache = new();

    private readonly TabContentTransition _transition = new();
    private long _transitionStartTimestamp;
    private TimeSpan _lastTickElapsed;

    private readonly Dictionary<TabVariant, ITabStripRenderer> _renderers = new()
    {
        [TabVariant.Elevated] = new ElevatedTabStripRenderer(),
        [TabVariant.Underline] = new UnderlineTabStripRenderer(),
        [TabVariant.Segmented] = new SegmentedTabStripRenderer(),
        [TabVariant.Flat] = new FlatTabStripRenderer(),
    };

    private int _hoverIndex = -1;
    private int _pressedCloseIndex = -1;
    private Tooltip? _tooltip;

    // Double-click pairing for TabDoubleClicked. Same window TreeView uses, for the same reason:
    // neither control is its own HWND, so neither receives WM_LBUTTONDBLCLK.
    private const long DoubleClickMs = 500;
    private int _lastClickTabIndex = -1;
    private long _lastClickTicks;
    private int _closeHoverIndex = -1;
    private TabStripLayoutResult _lastLayout = new();
    private int _currentStripHeight = ThemeManager.Current.Cell;
    private bool _layoutDirty = true;
    private bool _layoutHasDragShift;

    private readonly TabKeyboardController _keyboard;
    private readonly TabOverflowController _overflow = new();
    private readonly TabDragController _drag;

    // Hoisted paint-time state for MeasureTabExtent so the delegate can be cached
    // once in the constructor instead of allocating a closure each frame.
    private IDrawingContext? _measureCtx;
    private ITabStripRenderer? _measureRenderer;
    private TabMeasureContext _measureMc;
    private bool _measureIsVertical;
    private readonly Func<int, int> _measureTabExtent;
    private readonly Func<int, int> _measureTabFloor;
    private bool[] _trimmed = [];

    /// <summary>A closable tab's label never shows fewer characters than this, so its close button cannot crowd
    /// it down to an ellipsis.</summary>
    internal const int ClosableHeaderKeep = 8;

    public TabControl()
    {
        Focusable = true;
        UsesBoxModel = true;

        _tabs.ItemAdded += OnItemAdded;
        _tabs.ItemRemoved += OnItemRemoved;
        _tabs.ItemMoved += OnItemMoved;

        _keyboard = new TabKeyboardController(this);
        _drag = new TabDragController(enabled: true);
        _measureTabExtent = MeasureTabExtent;
        _measureTabFloor = MeasureTabFloor;
    }

    // The tab's width with its label cut to the closable floor: the full width less the label, plus the floor text.
    // A label no longer than the floor is never cut, so its whole width is the floor.
    private int MeasureTabFloor(int index)
    {
        var tab = _tabs[index];
        if (!tab.IsClosable || tab.HeaderTemplate is not null)
            return 0;
        if (tab.Header.Length <= ClosableHeaderKeep)
            return MeasureTabExtent(index);
        float Width(string text) =>
            ThemeRenderer.MeasureText(_measureCtx!, text, Tokens.FontSizeMd, Tokens.FontWeightBold, italic: tab.IsPreview).Width;
        int label = (int)MathF.Ceiling(Width(tab.Header));
        int floor = (int)MathF.Ceiling(Width(tab.Header[..ClosableHeaderKeep] + "…"));
        return MeasureTabExtent(index) - label + floor;
    }

    /// <summary>
    /// The label a tab shows in <paramref name="room"/>: whole when it fits, else cut at its end with "…", never
    /// below <see cref="ClosableHeaderKeep"/> characters for a closable tab. Widths come from <paramref name="measure"/>.
    /// </summary>
    internal static (string Text, bool Trimmed) FitHeader(TabItem tab, float room, Func<string, float> measure)
    {
        var text = TextFit.CutEnd(tab.Header, room, measure, keep: tab.IsClosable ? ClosableHeaderKeep : 0);
        return (text, text != tab.Header);
    }

    /// <summary>
    /// Whether the tab at <paramref name="index"/> shows its label cut at the strip's current size: the layout the next
    /// paint draws, computed now when the tabs, the size or the active tab changed since it was last computed. False for
    /// every tab while the strip has no size.
    /// </summary>
    public bool IsHeaderTrimmed(int index)
    {
        if (index < 0 || index >= _tabs.Count)
            return false;
        if (_trimmedForTest is { } forced)
            return index < forced.Length && forced[index];
        var (width, height) = CurrentClientSize();
        if (width <= 0 || height <= 0)
            return false;
        if (_layoutDirty || _trimmed.Length != _tabs.Count || _trimmedStamp != TrimmedStamp(width, height))
            ComputeTrimmed(width, height);
        return _trimmed[index];
    }

    private (int Width, int Height, int Active, int Count, int Offset) _trimmedStamp;

    private (int, int, int, int, int) TrimmedStamp(int width, int height) =>
        (width, height, _activeTabIndex, _tabs.Count, _overflow.ScrollOffset);

    // Runs the paint's layout and the renderer's own fitting against a context that draws nothing, so the answer is
    // the one the next paint gives.
    private void ComputeTrimmed(int width, int height)
    {
        using var measuring = new MeasuringDrawingContext();
        var renderer = GetActiveRenderer();
        var stripBounds = LayOutStrip(measuring, renderer, new Rectangle(0, 0, width, height));
        LayoutHeaderControls();
        var trimmed = new bool[_tabs.Count];
        renderer.PaintStrip(measuring, BuildRenderContext(stripBounds, trimmed));
        _trimmed = trimmed;
        _trimmedStamp = TrimmedStamp(width, height);
    }

    private (int Width, int Height) CurrentClientSize()
    {
        if (!IsVisualNode && Handle != IntPtr.Zero)
        {
            NativeMethods.GetClientRect(Handle, out var rc);
            return (rc.Width, rc.Height);
        }
        return (Width, Height);
    }

    internal Control? HeaderControlForTest(int index) =>
        index >= 0 && index < _tabs.Count && _headerControls.TryGetValue(_tabs[index], out var control) ? control : null;

    // Pins the flag a test chose, which IsHeaderTrimmed then answers instead of computing the layout.
    private bool[]? _trimmedForTest;

    internal void SetTrimmedForTest(int index, bool trimmed)
    {
        _trimmedForTest ??= new bool[_tabs.Count];
        if (_trimmedForTest.Length < _tabs.Count)
            Array.Resize(ref _trimmedForTest, _tabs.Count);
        _trimmedForTest[index] = trimmed;
    }

    private int MeasureTabExtent(int index)
    {
        var size = _measureRenderer!.MeasureHeader(_tabs[index], _measureCtx!, in _measureMc);
        if (_measureIsVertical)
            return TabHeight > 0 ? Math.Max(TabHeight, size.Height) : size.Height;
        return size.Width;
    }

    public IReadOnlyList<TabItem> Tabs => _tabs;

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (value == _activeTabIndex)
                return;

            if (value == -1)
            {
                if (_tabs.Count != 0)
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        "ActiveTabIndex = -1 is only valid when there are no tabs."
                    );
            }
            else if (value < 0 || value >= _tabs.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            int previousIndex = _activeTabIndex;
            var handOff = CaptureFocusHandOff();
            _activeTabIndex = value;
            _keyboard.SyncFocusToActive();
            SwapActiveContent(previousIndex);

            // Both overflow modes lay tabs out relative to _overflow.ScrollOffset (TabStripLayout.ComputeBounds
            // call sites pass it unconditionally), so Menu mode's coordinate space is already scroll-aware —
            // ScrollIntoView is safe here regardless of OverflowMode. The bounds guard stays because
            // _lastLayout.TabBounds can be shorter than _tabs.Count right after a tab mutation that hasn't
            // gone through a fresh layout pass yet. Passing OverflowMode lets the controller reserve the
            // trailing chevron gutter in Menu mode so a just-revealed tab's close button isn't left under it.
            if (_activeTabIndex >= 0 && _activeTabIndex < _lastLayout.TabBounds.Count)
                ScrollActiveIntoView(GetCurrentStripBounds());
            // A tab added and activated before any layout pass has no bounds yet; the next pass brings it in.
            _scrollActiveIntoView = true;

            _layoutDirty = true;
            ActiveTabChanged?.Invoke(_activeTabIndex);
            HandFocusToActivePage(handOff);
            Invalidate();
        }
    }

    private bool _scrollActiveIntoView;

    // Moves the scroll offset forward to the first tab start at or past it, so no tab is cut at the leading edge.
    // _lastLayout was laid out at layoutOffset; the active tab starts at or past the offset, so the search ends there.
    private void SnapToTabStart(Rectangle stripBounds, int layoutOffset)
    {
        bool vertical = Position == TabPosition.Left;
        int stripStart = vertical ? stripBounds.Y : stripBounds.X;
        for (int i = 0; i <= _activeTabIndex; i++)
        {
            var b = _lastLayout.TabBounds[i];
            int start = (vertical ? b.Y : b.X) - stripStart + layoutOffset;
            if (start >= _overflow.ScrollOffset)
            {
                _overflow.ScrollTo(start, OverflowMode);
                return;
            }
        }
    }

    private void ScrollActiveIntoView(Rectangle stripBounds)
    {
        var tabBounds = _lastLayout.TabBounds[_activeTabIndex];
        bool vertical = Position == TabPosition.Left;
        _overflow.ScrollIntoView(
            tabAlongPos: vertical ? tabBounds.Y : tabBounds.X,
            tabAlongSize: vertical ? tabBounds.Height : tabBounds.Width,
            stripAlongStart: vertical ? stripBounds.Y : stripBounds.X,
            stripAlongSize: vertical ? stripBounds.Height : stripBounds.Width,
            overflow: OverflowMode
        );
    }

    internal int GetInternalFocusIndex() => _keyboard.FocusIndex;

    public TabItem? ActiveTab => _activeTabIndex >= 0 && _activeTabIndex < _tabs.Count ? _tabs[_activeTabIndex] : null;

    private TabPosition _position = TabPosition.Top;
    private TabVariant _variant = TabVariant.Elevated;
    private TabSizing _sizing = TabSizing.AutoWithMinMax;
    private int _minTabWidth = 80;
    private int _maxTabWidth = 240;
    private int _fixedTabWidth = 160;

    public TabPosition Position
    {
        get => _position;
        set
        {
            if (_position == value)
                return;
            _position = value;
            InvalidateStripLayout();
        }
    }

    public TabVariant Variant
    {
        get => _variant;
        set
        {
            if (_variant == value)
                return;
            _variant = value;
            InvalidateStripLayout();
        }
    }

    public TabSizing Sizing
    {
        get => _sizing;
        set
        {
            if (_sizing == value)
                return;
            _sizing = value;
            InvalidateStripLayout();
        }
    }

    public int MinTabWidth
    {
        get => _minTabWidth;
        set
        {
            if (_minTabWidth == value)
                return;
            _minTabWidth = value;
            InvalidateStripLayout();
        }
    }

    public int MaxTabWidth
    {
        get => _maxTabWidth;
        set
        {
            if (_maxTabWidth == value)
                return;
            _maxTabWidth = value;
            InvalidateStripLayout();
        }
    }

    public int FixedTabWidth
    {
        get => _fixedTabWidth;
        set
        {
            if (_fixedTabWidth == value)
                return;
            _fixedTabWidth = value;
            InvalidateStripLayout();
        }
    }

    private void InvalidateStripLayout()
    {
        _layoutDirty = true;
        Invalidate();
        RequestHostLayout();
    }

    private int _tabHeight;

    /// <summary>
    /// Explicit tab item height in pixels — the strip height for a Top strip, the per-row height for a
    /// Left strip. Zero (the default) uses the automatic height. Any value is clamped up to the minimum
    /// the tab header needs, so a small height never clips the label text.
    /// </summary>
    public int TabHeight
    {
        get => _tabHeight;
        set
        {
            int v = Math.Max(0, value);
            if (_tabHeight == v)
                return;
            _tabHeight = v;
            _layoutDirty = true;
            Invalidate();
        }
    }

    private Padding? _contentPadding;

    /// <summary>
    /// Inner padding of the content area so content is not rendered flush against the edges (or the
    /// Elevated border). Defaults to the theme's medium spacing with a tighter top edge (it sits right
    /// under the tab strip); set <see cref="Padding.Zero"/> to remove it.
    /// </summary>
    public Padding ContentPadding
    {
        get =>
            _contentPadding
            ?? new Padding(Tokens.SpacingMd, Math.Max(0, Tokens.SpacingMd - 5), Tokens.SpacingMd, Tokens.SpacingMd);
        set
        {
            _contentPadding = value;
            LayoutActiveContent();
            Invalidate();
        }
    }

    private TabOverflowMode _overflowMode = TabOverflowMode.Scroll;

    public TabOverflowMode OverflowMode
    {
        get => _overflowMode;
        set
        {
            if (_overflowMode == value)
                return;
            _overflowMode = value;
            InvalidateStripLayout();
        }
    }

    private CloseGlyphVisibility _closeGlyph;

    /// <summary>Which closable tabs show their close glyph; <see cref="CloseGlyphVisibility.Always"/> by default.</summary>
    public CloseGlyphVisibility CloseGlyph
    {
        get => _closeGlyph;
        set
        {
            if (_closeGlyph == value)
                return;
            _closeGlyph = value;
            Invalidate();
        }
    }

    private bool _compactHeader;

    /// <summary>
    /// When true, the strip floors its height at the label line plus 2 px above and below instead of the
    /// renderer's padded header, so a <see cref="TabHeight"/> below that header (a cell-high row) wins.
    /// </summary>
    public bool CompactHeader
    {
        get => _compactHeader;
        set
        {
            if (_compactHeader == value)
                return;
            _compactHeader = value;
            InvalidateStripLayout();
        }
    }

    private bool _fillStopsAtMinimum;

    /// <summary>
    /// When true, a <see cref="TabSizing.Fill"/> strip with <see cref="TabOverflowMode.Menu"/> stops shrinking at
    /// <see cref="MinTabWidth"/> and sends the tabs that no longer fit to the overflow menu. Off by default, where
    /// Fill tabs share the row however narrow they get.
    /// </summary>
    public bool FillStopsAtMinimum
    {
        get => _fillStopsAtMinimum;
        set
        {
            if (_fillStopsAtMinimum == value)
                return;
            _fillStopsAtMinimum = value;
            InvalidateStripLayout();
        }
    }

    public bool CanAddTabs { get; set; } = true;
    public bool CanRemoveTabs { get; set; } = true;
    public bool CanReorderTabs { get; set; } = true;
    public bool CloseOnMiddleClick { get; set; } = true;
    public bool EnableKeyboardShortcuts { get; set; } = true;
    public TabActivationMode ActivationMode { get; set; } = TabActivationMode.Automatic;
    public TabContentAnimation ContentAnimation { get; set; } = TabContentAnimation.Fade;

    private float? _contentAnimationDurationMsOverride;

    /// <summary>
    /// Duration of the content swap. Defaults live to the §7 micro tempo
    /// (<see cref="Theming.ThemeTokens.MotionMicroMs"/>, 90ms crossfade per navigation.md) until a
    /// consumer sets it explicitly, which then wins.
    /// </summary>
    public TimeSpan ContentAnimationDuration
    {
        get => TimeSpan.FromMilliseconds(_contentAnimationDurationMsOverride ?? ThemeTokens.MotionMicroMs);
        set => _contentAnimationDurationMsOverride = (float)value.TotalMilliseconds;
    }

    public event Action<int>? ActiveTabChanged;
    public event Action<TabItem>? TabAdded;
    public event Action<TabItem>? TabRemoved;
    public event Action<TabItem, int, int>? TabReordered;
    public event Action<TabClosingEventArgs>? TabClosing;
    public event Action<TabItem>? TabClosed;

    /// <summary>Two clicks on one tab header inside the double-click window, carrying its index.
    /// Closing a tab and dragging one to reorder each return before this is reached, so neither can
    /// be half of a pair.</summary>
    public event Action<int>? TabDoubleClicked;

    public void AddTab(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (!CanAddTabs)
            return;
        _tabs.Add(tab);
    }

    public bool RemoveTab(TabItem tab)
    {
        if (!CanRemoveTabs)
            return false;
        return _tabs.Remove(tab);
    }

    public bool RemoveTabAt(int index)
    {
        if (!CanRemoveTabs)
            return false;
        if (index < 0 || index >= _tabs.Count)
            return false;
        _tabs.RemoveAt(index);
        return true;
    }

    public void MoveTab(int fromIndex, int toIndex)
    {
        if (!CanReorderTabs)
            throw new InvalidOperationException("Tab reordering is disabled (CanReorderTabs = false).");
        _tabs.Move(fromIndex, toIndex);
    }

    public bool RequestCloseTab(int index)
    {
        if (!CanRemoveTabs)
            return false;
        if (index < 0 || index >= _tabs.Count)
            return false;

        var tab = _tabs[index];
        var args = new TabClosingEventArgs { Tab = tab, Index = index };

        try
        {
            TabClosing?.Invoke(args);
        }
        catch (Exception)
        {
            // Spec-defined behavior: a throwing TabClosing handler is treated as a veto
            // so programming bugs in consumer code cannot silently lose user work.
            return false;
        }

        if (args.Cancel)
            return false;

        _tabs.RemoveAt(index);
        TabClosed?.Invoke(tab);
        return true;
    }

    /// <summary>
    /// Disposes the <see cref="TabItem.Content"/> of a tab this control no longer holds. A
    /// <see cref="TabItem.ContentFactory"/> page is disposed on removal already; a page assigned directly is
    /// the caller's, so it goes only when the caller says so, after its own close-time cleanup, which may
    /// still need the page alive. A page still fading out is cut from the transition first. A page the
    /// caller already disposed flat is still walked, so its descendants go too. A tab still in this control,
    /// a page another tab still holds, and a page another parent has taken over are left alone.
    /// </summary>
    public void ReleaseRemovedContent(TabItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.Content is not { } page)
            return;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (ReferenceEquals(_tabs[i], tab) || ReferenceEquals(_tabs[i].Content, page))
                return;
        }

        if (page.Parent is { } owner && !ReferenceEquals(owner, this))
        {
            // Taken over by another parent, so no longer this control's. Detach does not check ownership and
            // would clear the new parent, so the stale fade reference is dropped without touching the page.
            if (ReferenceEquals(_outgoingContent, page))
            {
                page.Opacity = 1f;
                _outgoingContent = null;
            }
            return;
        }

        if (ReferenceEquals(_outgoingContent, page))
        {
            page.Opacity = 1f;
            Detach(page);
            _outgoingContent = null;
            Invalidate();
        }

        if (page.Parent is null)
            DisposeTree(page);
    }

    private void OnItemAdded(TabItem tab)
    {
        InvalidateBoxStyle(animate: false);
        _hoverIndex = -1;
        _pressedCloseIndex = -1;
        _closeHoverIndex = -1;
        _layoutDirty = true;
        SyncTurning();
        TabAdded?.Invoke(tab);
        if (_tabs.Count == 1)
            ActiveTabIndex = 0;
        RefreshHeaderControls();
        Invalidate();
    }

    private void OnItemRemoved(TabItem tab, int index)
    {
        InvalidateBoxStyle(animate: false);
        // Before the factory page below is detached, which already drops the focus inside it.
        var handOff = CaptureFocusHandOff();

        // The tab is going, so its factory page goes with it whether or not it is the one on
        // screen. DisposeTree, not Dispose: Dispose is flat, so disposing a composite page directly
        // strands every descendant's native handle and scheduler registration.
        if (_factoryContentCache.Remove(tab, out var cachedContent))
        {
            if (cachedContent.Parent is not null)
                Detach(cachedContent);
            if (ReferenceEquals(_activeContent, cachedContent))
                _activeContent = null;
            if (!cachedContent.IsDisposed)
                DisposeTree(cachedContent);
        }
        _hoverIndex = -1;
        _pressedCloseIndex = -1;
        _closeHoverIndex = -1;
        // Tab geometry is only recomputed during paint, so between this removal and the next
        // repaint the cached bounds still describe the OLD tab count. Hit-testing walks those
        // bounds and then indexes the collection, so a stale entry is an out-of-range read.
        _lastLayout = new TabStripLayoutResult();
        _layoutDirty = true;

        int previousActive = _activeTabIndex; // for the content slide direction
        bool activeChanged = false;

        if (_tabs.Count == 0)
        {
            _activeTabIndex = -1;
            activeChanged = true;
        }
        else if (index < _activeTabIndex)
        {
            // Same underlying TabItem — index shift only, no selection change.
            _activeTabIndex--;
        }
        else if (index == _activeTabIndex)
        {
            // Prefer the left neighbour so closing the middle of [A,B,C] lands on A, not C; skip
            // disabled tabs (every other selection path does), and clamp to the new last index.
            int candidate = Math.Min(Math.Max(0, index - 1), _tabs.Count - 1);
            _activeTabIndex = NearestEnabledIndex(candidate);
            activeChanged = true;
        }

        // Re-anchor keyboard focus after any index shift, not only when the active tab changed,
        // so _focusIndex never points one slot off after a non-active tab is removed.
        _keyboard.SyncFocusToActive();

        if (activeChanged)
        {
            SwapActiveContent(previousActive); // real previous index → correct slide direction
            ActiveTabChanged?.Invoke(_activeTabIndex);
            HandFocusToActivePage(handOff);
        }

        SyncTurning();
        TabRemoved?.Invoke(tab);
        RefreshHeaderControls();
        Invalidate();
    }

    private void OnItemMoved(TabItem tab, int from, int to)
    {
        _hoverIndex = -1;
        _pressedCloseIndex = -1;
        _closeHoverIndex = -1;
        _layoutDirty = true;
        if (_activeTabIndex == from)
            _activeTabIndex = to;
        else if (from < _activeTabIndex && to >= _activeTabIndex)
            _activeTabIndex--;
        else if (from > _activeTabIndex && to <= _activeTabIndex)
            _activeTabIndex++;

        _keyboard.SyncFocusToActive(); // keep keyboard focus aligned after the reorder
        TabReordered?.Invoke(tab, from, to);
        RefreshHeaderControls();
        Invalidate();
    }

    // Nearest enabled tab to a candidate index, preferring the left neighbour, then the right. Falls
    // back to the clamped candidate when no tab is enabled, mirroring the keyboard controller's intent.
    private int NearestEnabledIndex(int start)
    {
        if (_tabs.Count == 0)
            return -1;
        start = Math.Clamp(start, 0, _tabs.Count - 1);
        if (_tabs[start].IsEnabled)
            return start;
        for (int d = 1; d < _tabs.Count; d++)
        {
            int left = start - d;
            if (left >= 0 && _tabs[left].IsEnabled)
                return left;
            int right = start + d;
            if (right < _tabs.Count && _tabs[right].IsEnabled)
                return right;
        }
        return start;
    }

    private void RefreshHeaderControls()
    {
        var keep = new HashSet<TabItem>(_tabs);
        foreach (var kvp in _headerControls.ToList())
        {
            if (!keep.Contains(kvp.Key))
            {
                Remove(kvp.Value);
                _headerControls.Remove(kvp.Key);
            }
        }

        foreach (var tab in _tabs)
        {
            if (tab.HeaderTemplate is null)
                continue;
            if (_headerControls.ContainsKey(tab))
                continue;

            Control? control;
            try
            {
                control = tab.HeaderTemplate.Invoke(tab);
            }
            catch
            {
                // Header template crash containment — leave the entry out. The renderer
                // will fall back to drawing nothing for this tab.
                continue;
            }

            if (control is null)
                continue;
            _headerControls[tab] = control;
            Add(control);
        }
    }

    private void LayoutHeaderControls()
    {
        if (_headerControls.Count == 0)
            return;

        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            if (!_headerControls.TryGetValue(tab, out var control))
                continue;
            if (i >= _lastLayout.TabBounds.Count)
                continue;
            // A tab scrolled out of the strip is not drawn, so its header control must not stay hit-testable there.
            bool shown = IsTabDrawn(i);
            control.SetVisibleWithoutLayout(shown);
            if (shown)
                control.ArrangeOverride(_lastLayout.TabBounds[i]);
        }
    }

    private void SwapActiveContent(int previousIndex = -1)
    {
        var previousContent = _activeContent;

        // Resolve the new active content (may return null if no tab is active or
        // the ContentFactory throws / returns null).
        Control? newContent = ResolveActiveContent();

        bool shouldAnimate =
            MotionSettings.AnimationsEnabled
            && ContentAnimation != TabContentAnimation.None
            && ContentAnimationDuration > TimeSpan.Zero
            && previousContent is not null
            && newContent is not null
            && !ReferenceEquals(previousContent, newContent);

        if (shouldAnimate)
        {
            // Interruption: an earlier transition may have left an outgoing layer parented.
            // That layer is now stale — tear it down before reassigning the new outgoing content.
            // Restore its opacity first so a future reuse of the same Control instance is clean.
            // Detach (not Remove) because these content panels are cached for re-activation.
            if (_outgoingContent is not null && !ReferenceEquals(_outgoingContent, previousContent))
            {
                _outgoingContent.Opacity = 1f;
                Detach(_outgoingContent);
                _outgoingContent = null;
            }

            _outgoingContent = previousContent;
            _activeContent = newContent!;

            if (ContentAnimation == TabContentAnimation.Fade)
            {
                if (_outgoingContent is not null)
                    _outgoingContent.Opacity = 1f;
                _activeContent.Opacity = 0f;
            }
            else
            {
                if (_outgoingContent is not null)
                    _outgoingContent.Opacity = 1f;
                _activeContent.Opacity = 1f;
            }

            Add(_activeContent);

            int slideDir = _activeTabIndex > previousIndex ? 1 : -1;
            _transition.Begin(ContentAnimation, ContentAnimationDuration, slideDir);
            _transitionStartTimestamp = Stopwatch.GetTimestamp();
            _lastTickElapsed = TimeSpan.Zero;

            LayoutActiveContent();
            LayoutOutgoingContent();
        }
        else
        {
            // Instant swap — either animation is disabled, nothing is changing,
            // or one side is null (initial activation / full unassignment).
            // Restore opacity on anything we're tearing down so reuse is clean.
            // Detach (not Remove) because these content panels are cached for re-activation.
            if (previousContent is not null)
            {
                previousContent.Opacity = 1f;
                Detach(previousContent);
            }

            if (_outgoingContent is not null)
            {
                _outgoingContent.Opacity = 1f;
                Detach(_outgoingContent);
                _outgoingContent = null;
            }

            _activeContent = newContent;
            if (_activeContent is not null)
            {
                _activeContent.Opacity = 1f;
                Add(_activeContent);
                LayoutActiveContent();
            }

            _transition.Cancel();
            _lastTickElapsed = TimeSpan.Zero;
        }
    }

    private Control? ResolveActiveContent()
    {
        if (_activeTabIndex < 0 || _activeTabIndex >= _tabs.Count)
            return null;

        var tab = _tabs[_activeTabIndex];
        var content = tab.Content;

        if (content is null && tab.ContentFactory is not null)
        {
            if (!_factoryContentCache.TryGetValue(tab, out content))
            {
                try
                {
                    content = tab.ContentFactory.Invoke();
                }
                catch
                {
                    return null;
                }
                if (content is null)
                    return null;
                _factoryContentCache[tab] = content;
            }
        }

        return content;
    }

    public override void PerformLayout()
    {
        _layoutDirty = true;
        // Deliberately NOT calling base.PerformLayout(): this control has no Layout manager, so the
        // base's fallback fill-arranged every child — the active content included — to the FULL
        // control bounds, only for LayoutActiveContent to immediately re-arrange it at the real
        // content rect. Content whose subtree cost depends on its arranged width (a virtualized
        // grid that rebuilds its materialized tiles on a width change) paid that whole rebuild
        // twice per layout pass, at two different widths — measured as the amplifier behind
        // multi-second gallery stalls. Header controls don't need the base call either: they are
        // arranged from the strip layout (LayoutHeaderControls) whenever the strip is computed.
        LayoutActiveContent();
        LayoutOutgoingContent();
    }

    // The page is arranged below (or beside) the strip and inside ContentPadding, so a TabControl
    // sized by its content must ask for both; measuring the page alone clipped its last rows by
    // that amount inside a ScrollViewer or stack.
    public override Size MeasureOverride(Size available)
    {
        var size = base.MeasureOverride(available);
        var p = ContentPadding;
        int stripWidth = Position == TabPosition.Left ? LeftStripWidth : 0;
        int stripHeight =
            Position == TabPosition.Top ? Math.Max(_currentStripHeight, TabHeight > 0 ? TabHeight : Tokens.Cell) : 0;
        return new Size(
            HasExplicitWidth ? size.Width : size.Width + stripWidth + p.Horizontal,
            HasExplicitHeight ? size.Height : size.Height + stripHeight + p.Vertical
        );
    }

    private Rectangle ComputeContentBounds()
    {
        Rectangle bounds;
        if (IsVisualNode)
        {
            if (Width <= 0 || Height <= 0)
                return default;
            bounds = new Rectangle(0, 0, Width, Height);
        }
        else
        {
            if (Handle == IntPtr.Zero)
                return default;
            NativeMethods.GetClientRect(Handle, out var rect);
            bounds = new Rectangle(0, 0, rect.Width, rect.Height);
        }

        var outer = GetContentBounds(bounds, _currentStripHeight);
        var p = ContentPadding;
        return new Rectangle(
            outer.X + p.Left,
            outer.Y + p.Top,
            Math.Max(0, outer.Width - p.Horizontal),
            Math.Max(0, outer.Height - p.Vertical)
        );
    }

    private void LayoutActiveContent()
    {
        if (_activeContent is null)
            return;
        var contentBounds = ComputeContentBounds();
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
            return;
        int w = _activeContent.HasExplicitWidth ? _activeContent.Width : contentBounds.Width;
        int h = _activeContent.HasExplicitHeight ? _activeContent.Height : contentBounds.Height;
        _activeContent.ArrangeOverride(new Rectangle(contentBounds.X, contentBounds.Y, w, h));
    }

    private void LayoutOutgoingContent()
    {
        if (_outgoingContent is null)
            return;
        var contentBounds = ComputeContentBounds();
        if (contentBounds.Width <= 0 || contentBounds.Height <= 0)
            return;
        int w = _outgoingContent.HasExplicitWidth ? _outgoingContent.Width : contentBounds.Width;
        int h = _outgoingContent.HasExplicitHeight ? _outgoingContent.Height : contentBounds.Height;
        _outgoingContent.ArrangeOverride(new Rectangle(contentBounds.X, contentBounds.Y, w, h));
    }

    protected override string GetWindowClassName() => "DarkraiseTabControl";

    // Rounded, not square. Every strip renderer already rounds its own top corners with the theme
    // radius, but they paint onto THIS box — a square SurfaceBase rectangle showed through at the two
    // top corners, so the strip read as square however the theme was set.
    // With tabs, the focused header carries the ring (TabStripRenderContext.HasKeyboardFocus); with none there is no
    // header, so the control itself does.
    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceBase,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible && _tabs.Count == 0 ? FocusRing.Default(Tokens) : null,
        };

    public override Color GetPaintedBackground() => Tokens.SurfaceBase;

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        _lastLayout = new TabStripLayoutResult();
        _layoutDirty = true;
        Invalidate();
    }

    private Rectangle GetStripBounds(Rectangle contentArea, int stripHeight) =>
        Position switch
        {
            TabPosition.Top => new Rectangle(contentArea.X, contentArea.Y, contentArea.Width, stripHeight),
            TabPosition.Left => new Rectangle(contentArea.X, contentArea.Y, LeftStripWidth, contentArea.Height),
            _ => contentArea,
        };

    private Rectangle GetContentBounds(Rectangle contentArea, int stripHeight) =>
        Position switch
        {
            TabPosition.Top => new Rectangle(
                contentArea.X,
                contentArea.Y + stripHeight,
                contentArea.Width,
                contentArea.Height - stripHeight
            ),
            TabPosition.Left => new Rectangle(
                contentArea.X + LeftStripWidth,
                contentArea.Y,
                contentArea.Width - LeftStripWidth,
                contentArea.Height
            ),
            _ => contentArea,
        };

    private ITabStripRenderer GetActiveRenderer()
    {
        var r = _renderers[Variant];
        return r.SupportsPosition(Position) ? r : _renderers[TabVariant.Elevated];
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        if (_drag.Phase == TabDragPhase.Dragging || _drag.Phase == TabDragPhase.Pressed)
        {
            _drag.HandleMouseMove(x, y, _lastLayout.TabBounds);
            Invalidate();
            return;
        }

        var stripBounds = GetCurrentStripBounds();
        var chevronZone = _overflow.HitTestChevron(x, y, stripBounds, Position, OverflowMode);
        if (chevronZone != _overflow.HoverZone)
        {
            _overflow.HoverZone = chevronZone;
            Invalidate();
        }

        int hit = chevronZone != ChevronZone.None ? -1 : HitTestTab(x, y);
        if (hit >= 0 && !_tabs[hit].IsEnabled)
            hit = -1; // a disabled tab shows no hover state
        if (hit != _hoverIndex)
        {
            _hoverIndex = hit;
            SyncTooltip();
            Invalidate();
        }

        int closeHit = HitTestCloseButton(x, y);
        if (closeHit != _closeHoverIndex)
        {
            _closeHoverIndex = closeHit;
            Invalidate();
        }

        bool overTab = hit >= 0 && _tabs[hit].IsEnabled;
        Cursor = overTab || closeHit >= 0 || chevronZone != ChevronZone.None ? CursorType.Hand : CursorType.Arrow;
    }

    /// <summary>
    /// Points the one shared tooltip at the hovered tab's <see cref="TabItem.Tooltip"/>. Only the
    /// text changes between tabs: re-assigning <see cref="Popover.Target"/> detaches and re-attaches,
    /// which cancels the hover and closes the tip (the rule <c>SegmentedControl</c> follows).
    /// </summary>
    private void SyncTooltip()
    {
        var tab = _hoverIndex >= 0 && _hoverIndex < _tabs.Count ? _tabs[_hoverIndex] : null;
        string? text = tab?.Tooltip;
        if (string.IsNullOrEmpty(text) && tab is not null && IsHeaderTrimmed(_hoverIndex))
            text = tab.Header;
        if (string.IsNullOrEmpty(text))
        {
            if (_tooltip is not null)
                _tooltip.Target = null;
            return;
        }

        _tooltip ??= new Tooltip();
        _tooltip.Text = text;
        if (!ReferenceEquals(_tooltip.Target, this))
            _tooltip.Target = this;
        // The strip's MouseEntered has already passed, and a click may have cancelled the last tab's dwell,
        // so each newly hovered tab starts its own (an open tip stays open with the new text).
        _tooltip.BeginHover();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_drag.Phase != TabDragPhase.Idle)
        {
            _drag.HandleMouseExit();
            Invalidate();
        }
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Invalidate();
        }
        SyncTooltip();
        if (_pressedCloseIndex != -1)
        {
            _pressedCloseIndex = -1;
            Invalidate();
        }
        if (_closeHoverIndex != -1)
        {
            _closeHoverIndex = -1;
            Invalidate();
        }
        if (_overflow.HoverZone != ChevronZone.None)
        {
            _overflow.HoverZone = ChevronZone.None;
            Invalidate();
        }
        if (_overflow.PressedZone != ChevronZone.None)
        {
            _overflow.PressedZone = ChevronZone.None;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        _stripFocusIsFallback = false;

        if (button == MouseButton.Right)
        {
            ShowTabContextMenu(x, y);
            return;
        }

        if (button == MouseButton.Left)
        {
            var stripBounds = GetCurrentStripBounds();
            var chevronZone = _overflow.HitTestChevron(x, y, stripBounds, Position, OverflowMode);

            if (chevronZone == ChevronZone.Menu)
            {
                _overflow.PressedZone = ChevronZone.Menu;
                var hidden = GetHiddenTabIndices(stripBounds);
                if (hidden.Count > 0)
                    ShowOverflowMenu(stripBounds, hidden);
                _overflow.PressedZone = ChevronZone.None;
                return;
            }

            if (chevronZone == ChevronZone.Back || chevronZone == ChevronZone.Forward)
            {
                _overflow.PressedZone = chevronZone;
                _overflow.StepByTab(chevronZone == ChevronZone.Forward, _lastLayout.TabBounds, Position == TabPosition.Left);
                _layoutDirty = true;
                Invalidate();
                return;
            }
        }

        int hit = HitTestTab(x, y);

        if (button == MouseButton.Middle && CloseOnMiddleClick && hit >= 0 && _tabs[hit].IsClosable)
        {
            RequestCloseTab(hit);
            return;
        }

        if (button == MouseButton.Left)
        {
            int closeHit = HitTestCloseButton(x, y);
            if (closeHit >= 0)
            {
                _pressedCloseIndex = closeHit;
                Invalidate();
                return;
            }
        }

        if (button == MouseButton.Left && hit >= 0 && CanReorderTabs)
        {
            _drag.HandleMouseDown(hit, x, y, _lastLayout.TabBounds, Position == TabPosition.Left);
            // Capture so the reorder drag keeps receiving moves once the pointer leaves the strip
            // (or moves over the content child); otherwise OnMouseLeave aborts the drag.
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        }
    }

    private Rectangle GetCurrentStripBounds()
    {
        var (w, h) = CurrentClientSize();
        return GetStripBounds(new Rectangle(0, 0, w, h), _currentStripHeight);
    }

    // The menu's tabs along the strip's flow axis — Y/Height for a Left strip, X/Width otherwise: every tab not shown
    // whole left of the chevron, since the strip draws only whole tabs and one cut at its edge is reachable only here.
    private List<int> GetHiddenTabIndices(Rectangle stripBounds)
    {
        bool isVertical = Position == TabPosition.Left;
        int start = isVertical ? stripBounds.Y : stripBounds.X;
        int end = start + (isVertical ? stripBounds.Height : stripBounds.Width);
        if (_lastLayout.OverflowAmount > 0)
            end -= TabOverflowController.ChevronSize;
        var hidden = new List<int>();
        for (int i = 0; i < _lastLayout.TabBounds.Count; i++)
        {
            var b = _lastLayout.TabBounds[i];
            int tabStart = isVertical ? b.Y : b.X;
            int tabEnd = tabStart + (isVertical ? b.Height : b.Width);
            if (tabStart < start || tabEnd > end)
                hidden.Add(i);
        }
        return hidden;
    }

    // Hook for unit tests to observe the menu-open path without spinning up a real popup.
    internal Action<IReadOnlyList<int>>? OverflowMenuInvokedForTests { get; set; }

    internal void SimulateMenuChevronClickForTests(Rectangle stripBounds)
    {
        var hidden = GetHiddenTabIndices(stripBounds);
        if (hidden.Count == 0)
            return;
        ShowOverflowMenu(stripBounds, hidden);
    }

    private void ShowOverflowMenu(Rectangle stripBounds, List<int> hidden)
    {
        OverflowMenuInvokedForTests?.Invoke(hidden);
        if (OverflowMenuInvokedForTests is not null)
            return;

        var chevronRect = TabOverflowController.GetMenuChevronRect(stripBounds, Position);

        // Chevron top-left in window-client coords (walk up to the owning Window).
        int ax = chevronRect.X;
        int ay = chevronRect.Y;
        Control? c = this;
        while (c is not null && c is not Window)
        {
            ax += c.X;
            ay += c.Y;
            c = c.Parent;
        }

        var ownerWindow = OwnerWindow ?? FindOwnerWindow();
        if (ownerWindow?.Handle is not { } wh || wh == IntPtr.Zero)
            return;

        // Chevron screen rect: a mouse-up here is the tail of the opening click and must NOT dismiss the
        // menu, otherwise a plain click closes it the instant the button is released.
        var triggerTopLeft = new POINT { X = ownerWindow.ToPhysical(ax), Y = ownerWindow.ToPhysical(ay) };
        NativeMethods.ClientToScreen(wh, ref triggerTopLeft);
        var triggerRect = new RECT
        {
            Left = triggerTopLeft.X,
            Top = triggerTopLeft.Y,
            Right = triggerTopLeft.X + ownerWindow.ToPhysical(chevronRect.Width),
            Bottom = triggerTopLeft.Y + ownerWindow.ToPhysical(chevronRect.Height),
        };

        // Drop the popup just below the chevron.
        var pt = new POINT { X = ownerWindow.ToPhysical(ax), Y = ownerWindow.ToPhysical(ay + chevronRect.Height) };
        NativeMethods.ClientToScreen(wh, ref pt);

        var items = new List<MenuItem>(hidden.Count);
        foreach (var idx in hidden)
        {
            int capturedIndex = idx;
            var tab = _tabs[idx];
            items.Add(
                new MenuItem
                {
                    Text = tab.Header,
                    IsEnabled = tab.IsEnabled,
                    Command = new Darkraise.Mvvm.RelayCommand(() =>
                    {
                        if (capturedIndex >= 0 && capturedIndex < _tabs.Count && _tabs[capturedIndex].IsEnabled)
                            ActiveTabIndex = capturedIndex;
                    }),
                }
            );
        }

        MenuPopup? popup = null;
        popup = new MenuPopup(items, onDismiss: () => popup?.CloseAll())
        {
            TriggerScreenRect = triggerRect,
            OwnerHandle = wh,
            OwnerWindow = ownerWindow,
            Trigger = this,
        };
        popup.Show(pt.X, pt.Y);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);

        if (button != MouseButton.Left)
            return;

        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();

        if (_overflow.PressedZone != ChevronZone.None)
        {
            // The press began on a scroll chevron — release here must not fall through to selecting the
            // tab that sits behind the button.
            _overflow.PressedZone = ChevronZone.None;
            Invalidate();
            return;
        }

        if (_pressedCloseIndex >= 0)
        {
            int releasedOn = HitTestCloseButton(x, y);
            int pressed = _pressedCloseIndex;
            _pressedCloseIndex = -1;
            Invalidate();
            if (releasedOn == pressed)
                RequestCloseTab(pressed);
            return;
        }

        if (_drag.Phase == TabDragPhase.Dragging)
        {
            var result = _drag.HandleMouseUp(_lastLayout.TabBounds);
            if (result.HasValue)
                MoveTab(result.Value.FromIndex, result.Value.ToIndex);
            Invalidate();
            return;
        }

        _drag.HandleMouseUp(_lastLayout.TabBounds);

        int hit = HitTestTab(x, y);
        if (hit >= 0 && _tabs[hit].IsEnabled)
        {
            ActiveTabIndex = hit;
            // Paired on the RELEASE, where activation already happens, and after the close-button and
            // reorder branches above have each returned — so neither a close nor a drag can be half of
            // a double-click. Timed the way TreeView does it rather than through WM_LBUTTONDBLCLK: the
            // strip is custom-drawn inside its owner's window and never sees that message.
            long now = Environment.TickCount64;
            bool second = hit == _lastClickTabIndex && now - _lastClickTicks <= DoubleClickMs;
            _lastClickTabIndex = second ? -1 : hit; // a third click starts a new pair, not another double
            _lastClickTicks = now;
            if (second)
                TabDoubleClicked?.Invoke(hit);
        }
        else
        {
            _lastClickTabIndex = -1;
        }
    }

    private bool IsTabDrawn(int index) => index >= _lastLayout.FirstVisibleIndex && index <= _lastLayout.LastVisibleIndex;

    private int HitTestTab(int x, int y)
    {
        int n = Math.Min(_lastLayout.TabBounds.Count, _tabs.Count);
        for (int i = 0; i < n; i++)
        {
            if (!IsTabDrawn(i))
                continue;
            var b = _lastLayout.TabBounds[i];
            if (x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height)
                return i;
        }
        return -1;
    }

    private int HitTestCloseButton(int x, int y)
    {
        for (int i = 0; i < _lastLayout.TabBounds.Count; i++)
        {
            if (i >= _tabs.Count)
                break;
            var tab = _tabs[i];
            if (!tab.IsClosable || !IsTabDrawn(i))
                continue;

            var padding = GetActiveRenderer().GetHeaderPadding(Position);
            var parts = TabGlyphLayout.Compute(
                _lastLayout.TabBounds[i],
                tab,
                horizontalPadding: padding.Left,
                measuredBadgeTextWidth: 0
            );

            if (
                parts.HasClose
                && x >= parts.CloseRect.X
                && x < parts.CloseRect.X + parts.CloseRect.Width
                && y >= parts.CloseRect.Y
                && y < parts.CloseRect.Y + parts.CloseRect.Height
            )
            {
                return i;
            }
        }
        return -1;
    }

    internal void SimulateLayoutForTests(Rectangle stripBounds, params Rectangle[] tabBounds)
    {
        _lastLayout = new TabStripLayoutResult
        {
            TabBounds = tabBounds,
            TotalContentWidth = stripBounds.Width,
            OverflowAmount = 0,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabBounds.Length - 1,
            StripHeight = stripBounds.Height,
        };
        _layoutDirty = false;
    }

    internal void SimulateLayoutForTests(Rectangle stripBounds, Rectangle[] tabBounds, int overflowAmount)
    {
        _lastLayout = new TabStripLayoutResult
        {
            TabBounds = tabBounds,
            TotalContentWidth = stripBounds.Width + overflowAmount,
            OverflowAmount = overflowAmount,
            FirstVisibleIndex = 0,
            LastVisibleIndex = tabBounds.Length - 1,
            StripHeight = stripBounds.Height,
        };
        _overflow.Configure(overflowAmount: overflowAmount, stripWidth: stripBounds.Width);
        _layoutDirty = false;
    }

    internal int GetScrollOffsetForTests() => _overflow.ScrollOffset;

    internal void SimulateMouseWheelForTests(int delta) => ((IScrollable)this).HandleScroll(delta, horizontal: false);

    internal void SimulateMouseDownForTests(MouseButton button, int x, int y) => OnMouseDown(button, x, y);

    internal void SimulateMouseUpForTests(MouseButton button, int x, int y) => OnMouseUp(button, x, y);

    internal bool SimulateKeyDownForTests(int vkCode, bool ctrl, bool shift) => _keyboard.HandleKeyDown(vkCode, ctrl, shift);

    bool IScrollable.HandleScroll(int delta, bool horizontal)
    {
        // Menu overflow mode never consumes the wheel — it uses a popup list, not strip scrolling.
        if (_tabs.Count == 0)
            return false;
        if (OverflowMode == TabOverflowMode.Menu)
            return false;

        // Only consume the wheel when the strip actually has somewhere to scroll. Otherwise
        // the event must propagate up so an outer ScrollViewer can scroll the page.
        if (_overflow.OverflowAmount <= 0)
            return false;

        bool scrollingForward = delta < 0;
        if (scrollingForward && !_overflow.CanScrollForward)
            return false;
        if (!scrollingForward && !_overflow.CanScrollBack)
            return false;

        int previousOffset = _overflow.ScrollOffset;
        _overflow.StepByTab(scrollingForward, _lastLayout.TabBounds, Position == TabPosition.Left);
        if (_overflow.ScrollOffset != previousOffset)
        {
            _layoutDirty = true;
            Invalidate();
            return true;
        }
        return false;
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        bool ctrl = InputState.IsKeyDown(0x11); // VK_CONTROL
        bool shift = InputState.IsKeyDown(0x10); // VK_SHIFT

        if (keyCode == 0x1B) // VK_ESCAPE — only cancelling an in-flight drag counts as consumed
        {
            if (_drag.Phase == TabDragPhase.Idle)
                return false;
            _drag.HandleEscape();
            if (IsVisualNode)
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
            Invalidate();
            return true;
        }

        // Keys a focused page control leaves unhandled bubble here too, and a ring lit for one of those is never
        // cleared: this control never had the focus to lose.
        if (IsFocused && !IsFocusVisible)
        {
            IsFocusVisible = true;
            Invalidate();
        }

        // The strip's own keys answer to its focus (navigation.md), or Left/Right on a page's checkbox would switch
        // tabs and a manual strip would swallow the Enter a form waits for; the Ctrl chords work from the whole page.
        if (TabKeyboardController.IsHeaderKey(keyCode))
        {
            if (!IsFocused)
                return false;
            _stripFocusIsFallback = false;
        }

        return _keyboard.HandleKeyDown(keyCode, ctrl, shift);
    }

    /// <summary>
    /// Focus sits on the strip only because the page it followed into had nothing to focus: it stands in for the page,
    /// so the next page change takes it on into the new page. Cleared once the strip loses focus or the user acts on
    /// the strip itself (its own keys, a click), which makes the strip their choice.
    /// </summary>
    private bool _stripFocusIsFallback;

    /// <summary><paramref name="Holder"/> is the page focus was in, or this strip when focus fell back to it.</summary>
    private readonly record struct FocusHandOff(InputRouter Router, Control Holder, bool Visible);

    /// <summary>The focus a change of the active tab is about to take away: focus inside the active page.</summary>
    private FocusHandOff? CaptureFocusHandOff()
    {
        if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is not { FocusedControl: { } focused } router)
            return null;
        if (_stripFocusIsFallback && ReferenceEquals(focused, this))
            return new FocusHandOff(router, this, focused.IsFocusVisible);
        return _activeContent is { } page && IsWithin(focused, page)
            ? new FocusHandOff(router, page, focused.IsFocusVisible)
            : null;
    }

    /// <summary>
    /// The active tab changed and took the page holding focus away. Detaching it releases focus to nothing (a fade
    /// first leaves focus on the hidden page), so no ring shows, the next chord has no control to bubble from and Tab
    /// restarts at the window's first stop. Focus follows into the new page, or onto the strip when that page has
    /// nothing to focus (§10: focus is never lost). Focus a handler already placed elsewhere is left alone.
    /// </summary>
    private void HandFocusToActivePage(FocusHandOff? handOff)
    {
        if (handOff is not { } h || ReferenceEquals(_activeContent, h.Holder))
            return;
        bool fromStrip = ReferenceEquals(h.Holder, this);
        if (h.Router.FocusedControl is { } now && (fromStrip ? !ReferenceEquals(now, this) : !IsWithin(now, h.Holder)))
            return;

        var target = _activeContent is { } content ? FocusManager.GetNextFocusable(content, null) : null;
        h.Router.RestoreFocus(target ?? this, focusVisible: h.Visible || h.Router.LastInputWasKeyboard);
        _stripFocusIsFallback = target is null;
    }

    protected internal override void OnLostFocus()
    {
        _stripFocusIsFallback = false;
        base.OnLostFocus();
    }

    private static bool IsWithin(Control? control, Control ancestor)
    {
        for (var c = control; c is not null; c = c.Parent)
            if (ReferenceEquals(c, ancestor))
                return true;
        return false;
    }

    // The paint's layout step: lays the strip out when anything changed since the last pass, against the text
    // measure of ctx, and returns the strip's bounds at the cached height. IsHeaderTrimmed runs it outside a paint.
    private Rectangle LayOutStrip(IDrawingContext ctx, ITabStripRenderer renderer, Rectangle contentArea)
    {
        var stripBounds = GetStripBounds(contentArea, Tokens.Cell);
        // A drag that ends in its own slot, or is cancelled, changes no tab, so nothing else dirties the
        // layout: the cached bounds would keep the last drag frame and leave the tab where it was dropped.
        bool needsLayout = _layoutDirty || _drag.Phase == TabDragPhase.Dragging || _layoutHasDragShift;

        if (needsLayout)
        {
            _measureCtx = ctx;
            _measureRenderer = renderer;
            _measureMc = new TabMeasureContext { Position = Position, Tokens = Tokens };
            _measureIsVertical = Position == TabPosition.Left;

            // Tab item height: the requested TabHeight (or the default), floored at what the tallest
            // header needs so a small height can never clip the label text.
            int floorHeight = 0;
            for (int i = 0; i < _tabs.Count; i++)
                floorHeight = Math.Max(
                    floorHeight,
                    CompactHeader
                        ? CompactHeaderFloor(_tabs[i], ctx)
                        : renderer.MeasureHeader(_tabs[i], ctx, in _measureMc).Height
                );
            int topHeight = Math.Max(TabHeight > 0 ? TabHeight : Tokens.Cell, floorHeight);
            stripBounds = GetStripBounds(contentArea, topHeight);

            _lastLayout = TabStripLayout.ComputeBounds(
                tabs: _tabs,
                sizing: Sizing,
                overflow: OverflowMode,
                stripBounds: stripBounds,
                scrollOffset: _overflow.ScrollOffset,
                position: Position,
                measureWidth: _measureTabExtent,
                variant: Variant,
                fixedWidth: FixedTabWidth,
                minTabWidth: MinTabWidth,
                maxTabWidth: MaxTabWidth,
                dragState: _drag.BuildDragState(_lastLayout.TabBounds),
                activeIndex: _activeTabIndex,
                fillStopsAtMinimum: FillStopsAtMinimum,
                minExtent: _measureTabFloor
            );

            // Some layouts (Segmented multi-row wrap) need more vertical space than the default strip
            // provides. Detect that, grow the strip to the layout's reported height, and recompute
            // while preserving the original single-row height so rows don't compound.
            if (Position == TabPosition.Top && _lastLayout.StripHeight > stripBounds.Height)
            {
                int originalRowHeight = stripBounds.Height;
                stripBounds = GetStripBounds(contentArea, _lastLayout.StripHeight);
                _lastLayout = TabStripLayout.ComputeBounds(
                    tabs: _tabs,
                    sizing: Sizing,
                    overflow: OverflowMode,
                    stripBounds: stripBounds,
                    scrollOffset: _overflow.ScrollOffset,
                    position: Position,
                    measureWidth: _measureTabExtent,
                    variant: Variant,
                    fixedWidth: FixedTabWidth,
                    minTabWidth: MinTabWidth,
                    maxTabWidth: MaxTabWidth,
                    dragState: _drag.BuildDragState(_lastLayout.TabBounds),
                    singleRowHeight: originalRowHeight,
                    activeIndex: _activeTabIndex,
                    fillStopsAtMinimum: FillStopsAtMinimum,
                    minExtent: _measureTabFloor
                );
            }

            int previousStripHeight = _currentStripHeight;
            _currentStripHeight = Position == TabPosition.Top ? Math.Max(topHeight, _lastLayout.StripHeight) : Tokens.Cell;

            if (previousStripHeight != _currentStripHeight)
                LayoutActiveContent();

            _overflow.Configure(
                overflowAmount: _lastLayout.OverflowAmount,
                stripWidth: stripBounds.Width,
                overflow: OverflowMode
            );
            // A menu strip cannot be scrolled by hand, so it keeps its active tab in view through every layout,
            // a resize included, with a whole tab at its leading edge. Fill lays out its own row and never scrolls.
            bool keepActive = OverflowMode == TabOverflowMode.Menu && Sizing != TabSizing.Fill;
            if ((keepActive || _scrollActiveIntoView) && _activeTabIndex >= 0 && _activeTabIndex < _lastLayout.TabBounds.Count)
            {
                int offset = _overflow.ScrollOffset;
                ScrollActiveIntoView(stripBounds);
                if (keepActive)
                    SnapToTabStart(stripBounds, offset);
                if (_overflow.ScrollOffset != offset)
                    _lastLayout = TabStripLayout.ComputeBounds(
                        tabs: _tabs,
                        sizing: Sizing,
                        overflow: OverflowMode,
                        stripBounds: stripBounds,
                        scrollOffset: _overflow.ScrollOffset,
                        position: Position,
                        measureWidth: _measureTabExtent,
                        variant: Variant,
                        fixedWidth: FixedTabWidth,
                        minTabWidth: MinTabWidth,
                        maxTabWidth: MaxTabWidth,
                        dragState: _drag.BuildDragState(_lastLayout.TabBounds),
                        activeIndex: _activeTabIndex,
                        fillStopsAtMinimum: FillStopsAtMinimum,
                        minExtent: _measureTabFloor
                    );
            }
            _scrollActiveIntoView = false;
            _layoutDirty = false;
            _layoutHasDragShift = _drag.Phase == TabDragPhase.Dragging;
            _measureCtx = null;
        }

        // Use the cached strip height so rendering matches the last layout pass.
        return GetStripBounds(contentArea, _currentStripHeight);
    }

    private TabStripRenderContext BuildRenderContext(Rectangle stripBounds, bool[] trimmed) =>
        new TabStripRenderContext
        {
            Position = Position,
            StripBounds = stripBounds,
            Tabs = _tabs,
            TabBounds = _lastLayout.TabBounds,
            ActiveIndex = _activeTabIndex,
            HoverIndex = _hoverIndex,
            FocusIndex = _keyboard.FocusIndex,
            PressedCloseIndex = _pressedCloseIndex,
            CloseHoverIndex = _closeHoverIndex,
            HasKeyboardFocus = IsFocusVisible,
            Tokens = Tokens,
            HostSurface = HostSurface,
            CloseGlyph = CloseGlyph,
            VisibleRange = (_lastLayout.FirstVisibleIndex, _lastLayout.LastVisibleIndex),
            TrimmedHeaders = trimmed,
        };

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        TickTransitionFromPaint();

        if (_tabs.Count == 0)
            return;

        var renderer = GetActiveRenderer();
        var stripBounds = LayOutStrip(ctx, renderer, contentArea);

        LayoutHeaderControls();

        if (_trimmed.Length != _tabs.Count)
            _trimmed = new bool[_tabs.Count];
        else
            Array.Clear(_trimmed);
        _trimmedStamp = TrimmedStamp(contentArea.Width, contentArea.Height);

        var renderCtx = BuildRenderContext(stripBounds, _trimmed);

        var clipState = ctx.SaveState();
        ctx.SetClip(stripBounds.X, stripBounds.Y, stripBounds.Width, stripBounds.Height);
        try
        {
            renderer.PaintStrip(ctx, in renderCtx);
        }
        finally
        {
            ctx.RestoreState(clipState);
        }

        if (OverflowMode == TabOverflowMode.Scroll)
        {
            _overflow.PaintChevrons(ctx, stripBounds, Position, Tokens);
        }
        else if (OverflowMode == TabOverflowMode.Menu)
        {
            var hidden = GetHiddenTabIndices(stripBounds);
            if (hidden.Count > 0)
                _overflow.PaintMenuChevron(ctx, stripBounds, Position, Tokens);
        }
    }

    /// <summary>"No active tab" sentinel for the Elevated frame's strip-edge gap coordinates.</summary>
    private const int NoActiveTab = -1;

    protected internal override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
    {
        base.OnPaintForeground(ctx, contentArea);

        // Elevated frames the content area with the same accent as the active tab — a single continuous
        // outline. The strip-side edge runs along the bottom (Top) / inner (Left) edge of the non-selected
        // tabs and is gapped under the active tab so the selected tab opens into the content. Drawn here,
        // on top of the content child and outside the strip clip, so the whole frame stays crisp.
        if (Variant != TabVariant.Elevated || _tabs.Count == 0)
            return;

        var accent = Tokens.Primary.Base;
        var cb = GetContentBounds(contentArea, _currentStripHeight);
        // Half-pixel offsets so a 1px line lands on a single pixel row instead of straddling two and
        // anti-aliasing to a blurry ~2px edge.
        float left = cb.X + 0.5f,
            top = cb.Y + 0.5f;
        float right = cb.X + cb.Width - 0.5f,
            bottom = cb.Y + cb.Height - 0.5f;

        // The active tab's span along the strip axis (the gap in the strip-side edge).
        // NoActiveTab is a coordinate sentinel, not a spacing value.
        int gapStart = NoActiveTab,
            gapEnd = NoActiveTab;
        if (_activeTabIndex >= 0 && _activeTabIndex < _lastLayout.TabBounds.Count)
        {
            var ab = _lastLayout.TabBounds[_activeTabIndex];
            (gapStart, gapEnd) = Position == TabPosition.Left ? (ab.Y, ab.Y + ab.Height) : (ab.X, ab.X + ab.Width);
        }

        // Round the OUTER corners (away from the strip) to the theme radius — bottom-left/bottom-right for a
        // Top strip, top-right/bottom-right for a Left strip; the strip-side edge stays straight and gapped.
        float r = MathF.Max(0, MathF.Min(Tokens.RadiusMd, MathF.Min(cb.Width, cb.Height) / 2f));

        if (Position == TabPosition.Left)
        {
            // top + right + bottom edges with rounded right corners; the left (strip) edge is gapped.
            using (var path = ctx.CreatePath())
            {
                path.MoveTo(left, top); // top-left (square, strip side)
                path.LineTo(right - r, top); // top edge
                if (r > 0)
                    path.ArcTo(right - 2 * r, top, 2 * r, 2 * r, 270, 90); // top-right
                path.LineTo(right, bottom - r); // right edge down
                if (r > 0)
                    path.ArcTo(right - 2 * r, bottom - 2 * r, 2 * r, 2 * r, 0, 90); // bottom-right
                path.LineTo(left, bottom); // bottom edge to bottom-left (square)
                ctx.StrokePath(path, accent);
            }

            if (gapStart >= 0) // left (strip) edge, full height, gapped under the active tab
            {
                if (gapStart > top)
                    ctx.DrawLine(left, top, left, gapStart, accent);
                if (gapEnd < bottom)
                    ctx.DrawLine(left, gapEnd, left, bottom, accent);
            }
            else
                ctx.DrawLine(left, top, left, bottom, accent);
        }
        else
        {
            // left + bottom + right edges with rounded bottom corners; the top (strip) edge is gapped.
            using (var path = ctx.CreatePath())
            {
                path.MoveTo(right, top);
                path.LineTo(right, bottom - r); // right edge down
                if (r > 0)
                    path.ArcTo(right - 2 * r, bottom - 2 * r, 2 * r, 2 * r, 0, 90); // bottom-right
                path.LineTo(left + r, bottom); // bottom edge
                if (r > 0)
                    path.ArcTo(left, bottom - 2 * r, 2 * r, 2 * r, 90, 90); // bottom-left
                path.LineTo(left, top); // left edge up
                ctx.StrokePath(path, accent);
            }

            if (gapStart >= 0)
            {
                if (gapStart > left)
                    ctx.DrawLine(left, top, gapStart, top, accent);
                if (gapEnd < right)
                    ctx.DrawLine(gapEnd, top, right, top, accent);
            }
            else
                ctx.DrawLine(left, top, right, top, accent);
        }
    }

    // Paint-driven animation tick: the transition state machine advances based on wall-clock
    // delta each paint. While running, the control re-invalidates itself to schedule another
    // frame, and both content layers are composited at their current fade opacity so the
    // visible result is a genuine cross-dissolve.
    private void TickTransitionFromPaint()
    {
        if (_transition.IsComplete)
            return;

        var elapsed = Stopwatch.GetElapsedTime(_transitionStartTimestamp);
        var delta = elapsed - _lastTickElapsed;
        if (delta < TimeSpan.Zero)
            delta = TimeSpan.Zero;

        _transition.Tick(delta);
        _lastTickElapsed = elapsed;

        ApplyTransitionFrame();

        if (_transition.IsComplete)
        {
            if (_activeContent is not null)
                _activeContent.Opacity = 1f;
            if (_outgoingContent is not null)
            {
                _outgoingContent.Opacity = 1f; // restore so a reused cached content panel isn't left invisible
                Detach(_outgoingContent);
                _outgoingContent = null;
            }
            LayoutActiveContent();
            _lastTickElapsed = TimeSpan.Zero;
        }
        else
        {
            Invalidate();
        }
    }

    private void ApplyTransitionFrame()
    {
        if (_transition.Animation == TabContentAnimation.Fade)
        {
            if (_activeContent is not null)
                _activeContent.Opacity = _transition.Progress;
            if (_outgoingContent is not null)
                _outgoingContent.Opacity = 1f - _transition.Progress;
        }
        else if (_transition.Animation == TabContentAnimation.SlideHorizontal)
        {
            var bounds = ComputeContentBounds();
            int width = bounds.Width;
            int dir = _transition.SlideDirection;
            float remaining = 1f - _transition.Progress;

            if (_activeContent is not null)
            {
                int offsetX = (int)(width * remaining * dir);
                _activeContent.ArrangeOverride(new Rectangle(bounds.X + offsetX, bounds.Y, bounds.Width, bounds.Height));
            }

            if (_outgoingContent is not null)
            {
                int offsetX = (int)(width * _transition.Progress * -dir);
                _outgoingContent.ArrangeOverride(new Rectangle(bounds.X + offsetX, bounds.Y, bounds.Width, bounds.Height));
            }
        }
    }

    // Test hook: deterministically step the transition without driving a real paint.
    // Mirrors TickTransitionFromPaint's opacity logic but uses an explicit delta so
    // tests don't depend on wall-clock timing.
    internal void AdvanceTransitionForTests(TimeSpan dt)
    {
        _transition.Tick(dt);
        ApplyTransitionFrame();

        if (_transition.IsComplete)
        {
            if (_activeContent is not null)
                _activeContent.Opacity = 1f;
            if (_outgoingContent is not null)
            {
                _outgoingContent.Opacity = 1f; // restore so a reused cached content panel isn't left invisible
                Detach(_outgoingContent);
                _outgoingContent = null;
            }
            LayoutActiveContent();
            _lastTickElapsed = TimeSpan.Zero;
        }
    }

    internal float GetActiveContentOpacityForTests() => _activeContent?.Opacity ?? 1f;

    internal float GetOutgoingContentOpacityForTests() => _outgoingContent?.Opacity ?? 1f;

    internal Control? GetOutgoingContentForTests() => _outgoingContent;

    internal Control? GetActiveContentForTests() => _activeContent;

    internal bool GetTransitionIsCompleteForTests() => _transition.IsComplete;

    internal float GetTransitionProgressForTests() => _transition.Progress;

    // Measured bold (and italic for a preview tab), as the renderers measure it, so the selected label fits too.
    private static int CompactHeaderFloor(TabItem tab, IDrawingContext ctx)
    {
        var (_, textHeight) = ThemeRenderer.MeasureText(
            ctx,
            tab.Header,
            Tokens.FontSizeMd,
            Tokens.FontWeightBold,
            italic: tab.IsPreview
        );
        return (int)MathF.Ceiling(textHeight) + 4;
    }

    internal int GetStripHeightForTests() => _currentStripHeight;

    internal int GetTabBoundsHeightForTests(int index) => _lastLayout.TabBounds[index].Height;

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);

    internal void PaintForegroundForTest(IDrawingContext ctx, Rectangle area) => OnPaintForeground(ctx, area);

    // The real strip layout is computed inline in OnPaintContent and needs a live IDrawingContext
    // to measure headers, which unit tests don't have. This seeds equal-width bounds for the
    // current tabs instead — enough for hit-testing tests that only need N bounds to walk.
    internal void ForceStripLayoutForTest()
    {
        const int tabWidth = 100;
        const int tabHeight = 32;
        var bounds = new Rectangle[_tabs.Count];
        for (int i = 0; i < bounds.Length; i++)
            bounds[i] = new Rectangle(i * tabWidth, 0, tabWidth, tabHeight);
        SimulateLayoutForTests(new Rectangle(0, 0, bounds.Length * tabWidth, tabHeight), bounds);
    }

    /// <summary>
    /// Release the pages this control detached rather than removed. A tab's content is cached for
    /// re-activation, so every page but the active one sits with <c>Parent == null</c> — and a page
    /// that was never activated has been there for its whole life. <c>DisposeTree</c> recurses
    /// <c>Children</c>, so it never reaches any of them: their <c>OnDisposing</c> never runs, and a
    /// page that once held a native child keeps that handle registered on the window for good.
    /// <para/>
    /// Only pages nothing else has taken over. A consumer that re-parents a page owns it from then
    /// on, and the active page is a child, so the base pass has already disposed it.
    /// </summary>
    protected override void OnDisposing()
    {
        StopTurning();
        foreach (var tab in _tabs)
            ReleaseDetached(tab.Content);
        foreach (var cached in _factoryContentCache.Values)
            ReleaseDetached(cached);

        _factoryContentCache.Clear();
        _activeContent = null;
        _outgoingContent = null;
        base.OnDisposing();
    }

    private static void ReleaseDetached(Control? page)
    {
        if (page is { Parent: null, IsDisposed: false })
            DisposeTree(page);
    }

    internal IReadOnlyList<Rectangle> TabBoundsForTest => _lastLayout.TabBounds;

    internal void OnMouseMoveForTest(int x, int y) => OnMouseMove(x, y);

    internal Tooltip? TooltipForTest => _tooltip;

    internal void OnMouseUpForTest(MouseButton button, int x, int y) => OnMouseUp(button, x, y);
}
