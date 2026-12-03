namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Automation.Providers;
using Darkraise.Win32UI.Controls.Scrolling;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class ComboBox : Control, IFrameTickable
{
    public ComboBox()
    {
        Cursor = CursorType.Hand;
        Focusable = true;
        UsesBoxModel = true;
    }

    private readonly List<string> _items = [];
    private int _selectedIndex = -1;
    private Popover? _popover;
    private ComboBoxList? _list;

    // Dropdown chevron rotation: 0° points down (closed), 180° points up (open).
    private readonly AngleTween _chevron = new();

    public List<string> Items => _items;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            var clamped = value < 0 || value >= _items.Count ? -1 : value;
            if (_selectedIndex == clamped)
                return;
            _selectedIndex = clamped;
            Invalidate();
            SelectionChanged?.Invoke(_selectedIndex);
        }
    }

    public string? SelectedItem => _selectedIndex >= 0 && _selectedIndex < _items.Count ? _items[_selectedIndex] : null;

    public string Placeholder { get; set; } = "";
    public bool IsOpen => _popover?.IsOpen ?? false;

    private int _maxVisibleItems = 8;

    /// <summary>
    /// Rows shown before the dropdown caps its height and scrolls (mouse wheel, scrollbar drag).
    /// Defaults to 8; naming mirrors <see cref="DropdownMenu.MaxVisibleItems"/>. Changing it while the
    /// dropdown is open re-measures the live popup so the new cap takes effect immediately.
    /// </summary>
    public int MaxVisibleItems
    {
        get => _maxVisibleItems;
        set
        {
            if (_maxVisibleItems == value)
                return;
            _maxVisibleItems = value;
            _popover?.SyncContentSize();
        }
    }

    private int _dropdownMinWidth;

    /// <summary>
    /// A floor on the dropdown's width, independent of the trigger's. A picker deliberately narrowed
    /// to sit beside its own text box still lists full labels, and without this its rows trim to the
    /// trigger. Zero — the default — keeps the historical behaviour of matching the owner exactly.
    /// Changing it while the dropdown is open re-measures the live popup, like <see cref="MaxVisibleItems"/>.
    /// </summary>
    public int DropdownMinWidth
    {
        get => _dropdownMinWidth;
        set
        {
            if (_dropdownMinWidth == value)
                return;
            _dropdownMinWidth = value;
            _popover?.SyncContentSize();
        }
    }

    public event Action<int>? SelectionChanged;

    /// <summary>
    /// Custom painter for each dropdown row, the same delegate shape <see cref="ListBox.ItemTemplate"/>
    /// takes. When set it replaces the row's text draw; the highlight, selection fill, check glyph and
    /// scrollbar still paint underneath it. <see cref="ListBoxItemContext.Index"/> is the index into
    /// <see cref="Items"/>, not the on-screen row, so a caller's parallel list stays aligned while a
    /// <see cref="Searchable"/> filter is active.
    /// </summary>
    public Action<IDrawingContext, ListBoxItemContext>? ItemTemplate { get; set; }

    /// <summary>
    /// Custom painter for the closed trigger, called with the text slot and <see cref="SelectedIndex"/>.
    /// It replaces the selected item's text only: the placeholder still paints when nothing is
    /// selected, and a live search filter still shows what is being typed.
    /// </summary>
    public Action<IDrawingContext, Layout.Rectangle, int>? SelectedTemplate { get; set; }

    private bool _searchable;
    private string _filter = "";

    // View row -> index into _items, built only while a search filter is active. A null map means
    // identity, which keeps the non-searchable path allocation-free and byte-for-byte what it was.
    private List<int>? _view;

    // Items is a raw List the caller mutates directly, with no notification of any kind, so the map
    // can go stale under an open dropdown. Its item count at build time is the only staleness signal
    // available; see View.
    private int _viewSourceCount;

    /// <summary>
    /// Opt-in type-to-filter: while the dropdown is open, printable characters narrow the visible
    /// rows to a case-insensitive substring match, Backspace shortens the filter and Esc clears it
    /// before it closes the popup. Off by default so existing dropdowns are untouched.
    /// <see cref="Items"/> is never mutated and <see cref="SelectedIndex"/> keeps indexing it, so a
    /// caller's parallel list stays aligned no matter what is on screen.
    /// </summary>
    public bool Searchable
    {
        get => _searchable;
        set
        {
            if (_searchable == value)
                return;
            _searchable = value;
            ApplyFilter("");
        }
    }

    private bool IsFiltering => _searchable && _filter.Length > 0;

    /// <summary>
    /// The live row map, re-derived when <see cref="Items"/> has changed size since it was built —
    /// callers refill the list from background work while the dropdown is open, and a map still
    /// pointing at removed items would index past the end on the next paint.
    /// </summary>
    private List<int>? View
    {
        get
        {
            if (!IsFiltering)
                return null;
            if (_view is null || _viewSourceCount != _items.Count)
                RebuildView();
            return _view;
        }
    }

    /// <summary>Maps a dropdown row to its index in <see cref="Items"/>; -1 when the row does not exist.</summary>
    private int SourceIndex(int viewIndex)
    {
        if (View is not { } v)
            return viewIndex;
        if (viewIndex < 0 || viewIndex >= v.Count)
            return -1;
        // A same-size mutation slips past View's staleness check, so the map is still bounds-checked
        // against the list it indexes.
        var source = v[viewIndex];
        return source >= 0 && source < _items.Count ? source : -1;
    }

    /// <summary>The inverse of <see cref="SourceIndex"/>; -1 when the item is filtered out.</summary>
    private int ViewIndexOf(int sourceIndex) => View is { } v ? v.IndexOf(sourceIndex) : sourceIndex;

    private int VisibleCount => View?.Count ?? _items.Count;

    private string VisibleItem(int viewIndex) => SourceIndex(viewIndex) is var i && i >= 0 ? _items[i] : "";

    private void RebuildView()
    {
        _view ??= [];
        _view.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Contains(_filter, StringComparison.OrdinalIgnoreCase))
                _view.Add(i);
        }
        _viewSourceCount = _items.Count;
    }

    private void ApplyFilter(string? text)
    {
        var next = text ?? "";
        if (_filter == next)
            return;

        // Captured before the map changes so the highlight can follow the same ITEM across filters.
        var highlightedSource = _list?.HighlightedSourceIndex ?? -1;

        _filter = next;
        if (!_searchable || _filter.Length == 0)
            _view = null;
        else
            RebuildView();

        _list?.OnFilterChanged(highlightedSource);
        _popover?.SyncContentSize();
        Invalidate();
    }

    private bool _hasError;

    /// <summary>
    /// selection.md ComboBox Invalid row: <c>Destructive</c> 1px border (outranking focus/hover)
    /// plus a destructive keyboard halo. The 12px message below renders in the wrapping
    /// <see cref="Field"/>, never inside the trigger.
    /// </summary>
    public bool HasError
    {
        get => _hasError;
        set
        {
            if (_hasError == value)
                return;
            _hasError = value;
            InvalidateBoxStyle(animate: false); // error border/halo snaps, §6 Invalid row
        }
    }

    private bool _isBusy;
    private readonly BusySpinner _busySpinner = new();

    /// <summary>
    /// selection.md ComboBox Busy row: the chevron swaps to a 16px spinner, an open dropdown shows
    /// 3 static skeleton rows, the trigger keeps focus and ignores input. <see cref="Control.Enabled"/>
    /// is untouched — busy is a distinct state from disabled.
    /// </summary>
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value)
                return;
            _isBusy = value;
            if (value)
            {
                BusySpinner.Start(this);
            }
            else
            {
                BusySpinner.Stop(this);
                // Stop() drops this control's ONE continuous registration — re-arm it when the
                // chevron tween still has frames left, or it would freeze mid-rotation.
                if (_chevron.IsAnimating)
                    OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
            }
            Invalidate();
            _list?.Invalidate();
        }
    }

    private bool _isReadOnly;

    /// <summary>
    /// selection.md ComboBox ReadOnly row: the trigger never opens (click, Enter, Space, and the arrow keys
    /// all suppressed, mirroring <see cref="IsBusy"/>'s shape) but the value stays visible and the control
    /// stays focusable and tab-reachable — following <see cref="TextBox.IsReadOnly"/>'s precedent, never
    /// <see cref="RatingGroup"/>'s (which drops interactivity entirely). <see cref="Control.Enabled"/> is
    /// untouched. Visually it dims through the shared <see cref="Control.IsReadOnlyVisual"/> opacity layer
    /// (D8, <see cref="ThemeTokens.ReadOnlyOpacity"/>) — calmer than the full-opacity enabled ink but
    /// distinctly lighter than a disabled combo's <see cref="ThemeTokens.DisabledOpacity"/>; no
    /// per-token recolor branch is needed since the border and chevron already paint through that layer.
    /// Orthogonal to <see cref="IsBusy"/>: either flag alone suppresses opening, and setting both keeps the
    /// busy spinner's own transient look layered on top of the read-only dim. Setting it true closes an open dropdown.
    /// </summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        set
        {
            if (_isReadOnly == value)
                return;
            _isReadOnly = value;
            InvalidateBoxStyle(animate: false); // before the close, whose own style change would fade the border
            if (value && _popover is not null)
                _popover.IsOpen = false;
            Invalidate(); // the dim is no part of the box style
        }
    }

    protected internal override bool IsReadOnlyVisual => _isReadOnly;

    protected override string GetWindowClassName() => "DarkraiseComboBox";

    protected internal override void OnClick()
    {
        if (_isBusy)
            return; // input ignored (§6 Busy row) — skipping base also keeps the Popover's trigger-click closed
        if (_isReadOnly)
            return; // read-only never opens — mirrors TextBox.IsReadOnly, control stays focusable
        EnsurePopover();
        if (!IsOpen)
            SyncListState();
        base.OnClick();
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var borderColor =
            _hasError ? Tokens.Destructive.Base
            // Read-only keeps its calm border under focus; the focus ring alone shows where the focus is.
            : _isReadOnly
                ? IsHovered ? Tokens.BorderHover
                    : Tokens.Border
            : IsOpen ? Tokens.BorderFocus
            : IsFocused ? Tokens.BorderFocus
            : IsHovered ? Tokens.ControlBorderHover
            : Tokens.ControlBorder;
        return new BoxStyle
        {
            Background = Tokens.Surface1,
            BorderColor = borderColor,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusMd),
            FocusRing = IsFocusVisible
                ? _hasError
                    ? FocusRing.ForColorSet(Tokens, Tokens.Destructive)
                    : FocusRing.Default(Tokens)
                : null,
        };
    }

    private const float ChevronSize = 16f;

    // The 2 px the text and the chevron each keep from the content box's edge.
    private const int EdgeInset = 2;

    private const int BorderSides = 2;

    // What the closed box's content area spends on anything but its text: the padding before the text, between the text
    // and the chevron and after the chevron, the two edge insets and the chevron itself.
    private static float TextChrome(ThemeTokens tokens) => 3 * tokens.SpacingSm + 2 * EdgeInset + ChevronSize;

    /// <summary>
    /// The box width at which the closed box paints the widest of <paramref name="items"/> whole, with the current theme's
    /// tokens. A box sized by its content still measures at most 200 DIPs; this is for a host that sizes the box itself.
    /// </summary>
    public static int FitWidth(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var tokens = ThemeManager.Current;
        float widest = 0;
        foreach (var item in items)
            widest = MathF.Max(widest, ThemeRenderer.MeasureText(item, tokens.FontSizeMd).Width);
        return (int)MathF.Ceiling(widest) + (int)MathF.Ceiling(TextChrome(tokens)) + BorderSides;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var w = contentArea.Width;
        var h = contentArea.Height;
        var padding = Tokens.SpacingSm;

        // Dropdown chevron — rotates from down (closed) to up (open); while busy the same slot
        // holds the 16px spinner instead (selection.md Busy row), in the chevron's own muted ink.
        float iconSize = ChevronSize;
        float iconX = contentArea.X + w - padding - EdgeInset - iconSize;
        float iconY = contentArea.Y + (h - iconSize) / 2f;
        if (_isBusy)
        {
            var slot = new Layout.Rectangle((int)iconX, (int)iconY, (int)iconSize, (int)iconSize);
            _busySpinner.Paint(ctx, slot, Tokens.ForegroundMuted);
        }
        else
        {
            IconPainter.Stroke(
                ctx,
                IconKind.ChevronDown,
                iconX,
                iconY,
                iconSize,
                Tokens.ForegroundMuted,
                rotationDeg: _chevron.Current
            );
        }

        // Text
        var textX = contentArea.X + padding + EdgeInset;
        var textW = w - TextChrome(Tokens);

        if (IsFiltering)
        {
            // While typing, the trigger shows what is being searched for, not the stale value.
            ThemeRenderer.DrawText(
                ctx,
                _filter,
                Tokens.Foreground,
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
        else if (SelectedTemplate is { } selected && _selectedIndex >= 0)
        {
            selected(ctx, new Layout.Rectangle(textX, contentArea.Y, (int)textW, h), _selectedIndex);
        }
        else if (SelectedItem is { } text)
        {
            ThemeRenderer.DrawText(
                ctx,
                text,
                Tokens.Foreground,
                textX,
                contentArea.Y,
                textW,
                h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1,
                trim: true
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

    protected internal override bool OnKeyDown(int keyCode)
    {
        base.OnKeyDown(keyCode);

        if (_isBusy)
            return false; // §6 Busy row: input ignored (no open, no cycling, no commit) — focus stays

        if (_isReadOnly)
            return false; // read-only: no open, no cycling, no commit — value stays fixed, focus stays

        switch (keyCode)
        {
            case 0x08: // VK_BACK — shortens an active search filter, never the committed value
                if (IsOpen && IsFiltering)
                {
                    ApplyFilter(_filter[..^1]);
                    return true;
                }
                return false;
            case 0x28: // VK_DOWN
                if (IsOpen)
                {
                    _list?.MoveHighlight(1);
                    return true;
                }
                if (_selectedIndex < _items.Count - 1)
                {
                    SelectedIndex = _selectedIndex + 1;
                    return true;
                }
                return false;
            case 0x26: // VK_UP
                if (IsOpen)
                {
                    _list?.MoveHighlight(-1);
                    return true;
                }
                if (_selectedIndex > 0)
                {
                    SelectedIndex = _selectedIndex - 1;
                    return true;
                }
                return false;
            case 0x24 or 0x23 when IsOpen: // VK_HOME, VK_END
                _list?.MoveHighlight(keyCode == 0x24 ? -_items.Count : _items.Count);
                return true;
            case 0x21 or 0x22 when IsOpen: // VK_PRIOR, VK_NEXT
                _list?.MoveHighlight(keyCode == 0x21 ? -8 : 8);
                return true;
            case 0x0D: // VK_RETURN — always opens or commits
                if (IsOpen)
                    _list?.CommitHighlight();
                else
                {
                    EnsurePopover();
                    SyncListState();
                    _popover!.IsOpen = true;
                }
                return true;
            // VK_ESCAPE: no local branch — InputRouter's owner-scoped overlay stack closes the
            // dropdown Popover before this ever runs (see InputRouter.HandleEscape).
            case 0x20: // VK_SPACE — no-op while already open
                if (!IsOpen)
                {
                    EnsurePopover();
                    SyncListState();
                    _popover!.IsOpen = true;
                    return true;
                }
                return false;
        }
        return false;
    }

    // Typing here is how an entry is found and chosen; a read-only box ignores it.
    protected internal override bool TakesTextInput => !_isReadOnly;

    protected internal override void OnChar(char c)
    {
        if (_isBusy || _isReadOnly || c < ' ')
            return;
        if (!_searchable)
        {
            TypeAhead(c);
            return;
        }

        if (IsOpen)
            ApplyFilter(_filter + c);
    }

    private readonly MenuTypeAhead _typeAhead = new();

    /// <summary>The first letters of an entry lead to it. A closed dropdown opens for them, so that nothing is chosen
    /// before Enter; a space is Space's own key.</summary>
    private void TypeAhead(char c)
    {
        if (c == ' ' || _items.Count == 0)
            return;
        if (!IsOpen)
        {
            EnsurePopover();
            SyncListState();
            _popover!.IsOpen = true;
        }

        if (_list is not { } list)
            return;
        int found = _typeAhead.Append(c, _items.Count, list.HighlightedIndex, i => _items[i], static _ => true);
        if (found >= 0)
            list.MoveHighlight(found - list.HighlightedIndex);
    }

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        var w = HasExplicitWidth ? AuthoredWidth : Math.Min(200, available.Width);
        return new Size(w, h);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        _list?.Invalidate();
    }

    private void EnsurePopover()
    {
        if (_popover is not null)
            return;

        _list = new ComboBoxList(this);

        _popover = new Popover
        {
            Target = this,
            Content = _list,
            Placement = PopoverPlacement.BottomStart,
            ContentPadding = Popover.NoContentPadding,
            DismissOnTriggerClick = false,
        };
        // overlays.md gives Esc to the overlay, so a filtered list has to claim the first press here
        // or the popup would vanish before the user could back out of a typo.
        _popover.EscapeHandler = () =>
        {
            if (!IsFiltering)
                return false;
            ApplyFilter("");
            return true;
        };
        _popover.Opened += () =>
        {
            _list.ArmScrollToSelection(); // the list outlives each open, so re-arm it every time
            RotateChevron(180f);
            InvalidateBoxStyle();
            Invalidate();
            AutomationEvents.PropertyChanged(this, UiaProviderIds.ExpandCollapseStateProperty, 1);
        };
        _popover.Closed += () =>
        {
            ApplyFilter(""); // each open starts from the full list
            RotateChevron(0f);
            InvalidateBoxStyle();
            Invalidate();
            AutomationEvents.PropertyChanged(this, UiaProviderIds.ExpandCollapseStateProperty, 0);
        };
    }

    private void RotateChevron(float targetDeg)
    {
        _chevron.To(targetDeg);
        OwnerWindow?.FrameScheduler?.RegisterContinuous(this);
    }

    void IFrameTickable.OnFrameTick(float deltaMs)
    {
        bool chevronActive = _chevron.Tick(deltaMs);
        if (_isBusy)
        {
            // The spinner owns the registration while busy (it never settles); the chevron tween
            // still ticks above so an open/close mid-busy doesn't freeze it.
            _busySpinner.OnFrameTick(deltaMs);
            return;
        }
        if (!chevronActive)
            OwnerWindow?.FrameScheduler?.UnregisterContinuous(this);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        base.ArrangeOverride(bounds);
        // Visual-node controls have no HWND to trigger registration earlier — lazily register the
        // first time OwnerWindow/FrameScheduler become available (Button's busy hook).
        if (_isBusy)
            BusySpinner.Start(this);
    }

    protected override void OnDisposing()
    {
        BusySpinner.Stop(this);
        base.OnDisposing();
    }

    internal override ControlElementProvider CreateAutomationProvider() => new ComboBoxElementProvider(this);

    /// <summary>The live dropdown list once it exists.</summary>
    internal ComboBoxList? DropdownList => _list;

    /// <summary>Opens or closes the dropdown as the keyboard does.</summary>
    internal void SetOpenFromAutomation(bool open)
    {
        if (open)
        {
            EnsurePopover();
            SyncListState();
            _popover!.IsOpen = true;
        }
        else if (_popover is not null)
            _popover.IsOpen = false;
    }

    private void SyncListState()
    {
        if (_list is null)
            return;
        _list.HighlightedIndex = ViewIndexOf(_selectedIndex);
    }

    private void OnItemSelected(int sourceIndex)
    {
        if (sourceIndex < 0)
            return;
        if (_popover is not null)
            _popover.IsOpen = false;
        SelectedIndex = sourceIndex;
    }

    internal ComboBoxList CreateDropdownListForTest() => new(this);

    // ── Search test seams ──
    // A popup cannot be driven headlessly, so these stand in for typing into an open dropdown.

    internal void ApplyFilterForTest(string? text) => ApplyFilter(text);

    internal int VisibleCountForTest => VisibleCount;

    internal string? VisibleItemForTest(int visibleIndex) =>
        visibleIndex >= 0 && visibleIndex < VisibleCount ? VisibleItem(visibleIndex) : null;

    internal int SourceIndexForTest(int visibleIndex) => SourceIndex(visibleIndex);

    internal void CommitVisibleForTest(int visibleIndex)
    {
        if (visibleIndex < 0 || visibleIndex >= VisibleCount)
            return;
        OnItemSelected(SourceIndex(visibleIndex));
    }

    /// <summary>The live dropdown list once the popover exists — the instance reused across opens.</summary>
    internal ComboBoxList? DropdownListForTest => _list;

    /// <summary>
    /// Route the dropdown's opens through <see cref="Popover.HwndFreeOpenForTest"/>, so a test can drive the
    /// real click→open pipeline (which fires <c>Opened</c>) without a thread-affine popup HWND.
    /// </summary>
    internal Popover EnableHwndFreeDropdownForTest()
    {
        EnsurePopover();
        _popover!.HwndFreeOpenForTest = true;
        return _popover;
    }

    /// <summary>Opens the dropdown without creating a real popup HWND — see <see cref="Popover.MarkOpenForTest"/>.</summary>
    internal void MarkOpenForTest()
    {
        EnsurePopover();
        _popover!.MarkOpenForTest();
    }

    // ── Dropdown list content ──

    internal class ComboBoxList : Control, IScrollable, IFrameTickable, IAutomationFragmentSource
    {
        private const int SkeletonRowCount = 3;
        private const string NoMatchesText = "No matches";

        // 16px per design-system.md §8 (icon size inside controls); inset SpacingSm from the
        // row's right edge per selection.md's ComboBox option-row anatomy.
        private const float CheckGlyphSize = 16f;
        private readonly ComboBox _owner;
        private int _highlightedIndex;
        private readonly SmoothScroller _scroller = new();
        private bool _scrolledToSelection;
        private bool _suppressClick;
        private readonly ScrollbarPainter _scrollbar = new();
        private Layout.Rectangle _scrollbarTrack;

        public ComboBoxList(ComboBox owner)
        {
            _owner = owner;
            _highlightedIndex = owner.ViewIndexOf(owner._selectedIndex);
            Cursor = CursorType.Hand;
        }

        private static int ItemHeight => Math.Max(1, ThemeManager.Current.ControlHeight);

        /// <summary>Rows on screen — the filtered view while searching, otherwise every item.</summary>
        private int RowCount => _owner.VisibleCount;

        // A filter that matches nothing still needs one row of height for the empty-state text.
        private int MinRowCount => _owner.IsFiltering ? 1 : 0;

        private int VisibleHeight => Math.Min(Math.Max(RowCount, MinRowCount), _owner.MaxVisibleItems) * ItemHeight;
        private int MaxScroll => Math.Max(0, RowCount * ItemHeight - VisibleHeight);

        internal int ScrollOffsetForTest => _scroller.Offset;
        internal bool IsScrollAnimatingForTest => _scroller.IsAnimating;

        /// <summary>Re-arm the scroll-to-selection the next paint performs.</summary>
        internal void ArmScrollToSelection() => _scrolledToSelection = false;

        /// <summary>The highlighted ROW. Equals the item's index in <c>Items</c> unless a filter is active.</summary>
        public int HighlightedIndex
        {
            get => _highlightedIndex;
            set
            {
                _highlightedIndex = value;
                Invalidate();
            }
        }

        internal int HighlightedSourceIndex => _owner.SourceIndex(_highlightedIndex);

        /// <summary>Keep the highlight on the same ITEM across a filter change, or fall back to the first row.</summary>
        internal void OnFilterChanged(int previousSourceIndex)
        {
            _highlightedIndex = RowCount == 0 ? -1 : Math.Max(0, _owner.ViewIndexOf(previousSourceIndex));
            _scroller.SnapTo(0);
            if (_highlightedIndex > 0)
                EnsureVisible(_highlightedIndex);
            Invalidate();
        }

        public void MoveHighlight(int delta)
        {
            var count = RowCount;
            if (count == 0)
                return;

            _highlightedIndex = Math.Clamp(_highlightedIndex + delta, 0, count - 1);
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

        // Mouse-wheel scrolling for lists taller than MaxVisibleItems (routed by the Popover).
        bool IScrollable.HandleScroll(int delta, bool horizontal)
        {
            if (horizontal || MaxScroll <= 0 || _scrollbar.IsDragging)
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

        internal override ControlElementProvider CreateAutomationProvider() =>
            new FragmentListElementProvider(this, selectionRequired: false);

        /// <summary>One ListItem per row the filter shows, keyed by the item's index in the combo box.</summary>
        IReadOnlyList<AutomationFragment> IAutomationFragmentSource.GetAutomationFragments()
        {
            if (_owner._isBusy)
                return [];
            var box = LocalContentBox();
            int itemHeight = ItemHeight;
            var fragments = new AutomationFragment[RowCount];
            for (int row = 0; row < RowCount; row++)
            {
                int source = _owner.SourceIndex(row);
                fragments[row] = new AutomationFragment(
                    source,
                    UiaProviderIds.ListItemControlType,
                    _owner.VisibleItem(row),
                    new Layout.Rectangle(box.X, box.Y + row * itemHeight - _scroller.Offset, box.Width, itemHeight),
                    AutomationPatterns.SelectionItem,
                    Invoke: null,
                    IsSelected: () => _owner._selectedIndex == source,
                    Select: () => _owner.OnItemSelected(source)
                );
            }
            return fragments;
        }

        public void CommitHighlight()
        {
            if (_owner._isBusy)
                return; // skeleton rows are not options — nothing to commit
            if (_highlightedIndex >= 0 && _highlightedIndex < RowCount)
                _owner.OnItemSelected(HighlightedSourceIndex);
        }

        protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
        {
            var tokens = ThemeManager.Current;
            var w = contentArea.Width;
            var itemHeight = ItemHeight;
            var padding = tokens.SpacingSm + 2;
            var rowCount = RowCount;

            if (_owner._isBusy)
            {
                // selection.md Busy row: 3 STATIC skeleton rows (no pulse, no FrameScheduler
                // registration) — the CascadeLevelRows lazy-branch recipe.
                for (int i = 0; i < SkeletonRowCount; i++)
                {
                    float barH = tokens.FontSizeSm; // a bar stands in for one line of option text
                    float barY = contentArea.Y + i * itemHeight + (itemHeight - barH) / 2f;
                    float barW = Math.Max(tokens.SpacingLg, w - padding * 2 - tokens.Cell);
                    ctx.FillRoundedRect(contentArea.X + padding, barY, barW, barH, tokens.RadiusSm, tokens.Surface3);
                }
                return;
            }

            if (rowCount == 0)
            {
                if (_owner.IsFiltering)
                    ThemeRenderer.DrawText(
                        ctx,
                        NoMatchesText,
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

            // On the first paint of each open, scroll so the current selection is in view.
            if (!_scrolledToSelection)
            {
                EnsureVisible(_highlightedIndex >= 0 ? _highlightedIndex : 0);
                _scrolledToSelection = true;
            }

            int reserve = MaxScroll > 0 ? ScrollbarPainter.StripWidth : 0;

            // Render only the visible window (the list scrolls when it exceeds MaxVisibleItems). RowWindow
            // returns an INCLUSIVE last; +1 converts to this loop's exclusive bound (Math.Min re-clamps to
            // count, since RowWindow itself never clamps against it — see RowWindow.Compute's doc comment).
            (int first, int lastVisible) = RowWindow.Compute(_scroller.Offset, VisibleHeight, itemHeight, rowCount);
            int last = Math.Min(rowCount, lastVisible + 1);
            for (int i = first; i < last; i++)
            {
                var itemY = contentArea.Y + i * itemHeight - _scroller.Offset;
                var isSelected = _owner.SourceIndex(i) == _owner._selectedIndex;
                var isHighlighted = i == _highlightedIndex;

                if (isHighlighted)
                    // Surface3, not Surface2: the dropdown sits on SurfaceOverlay (== Surface2 in dark
                    // mode), so a Surface2 hover fill would be invisible against it. Painted first so a
                    // selected+highlighted row shows the hover step BENEATH the translucent selection fill.
                    ctx.FillRectangle(contentArea.X, itemY, w - reserve, itemHeight, tokens.Surface3);
                if (isSelected)
                    ctx.FillRectangle(contentArea.X, itemY, w - reserve, itemHeight, tokens.SelectionFill);

                // Reserve room for the trailing check glyph so a long selected label never runs under it.
                float checkReserve = isSelected ? CheckGlyphSize + tokens.SpacingSm : 0f;

                var textSlot = new Layout.Rectangle(
                    contentArea.X + padding,
                    itemY,
                    (int)(w - padding * 2 - reserve - checkReserve),
                    itemHeight
                );

                if (_owner.ItemTemplate is { } template)
                {
                    template(
                        ctx,
                        new ListBoxItemContext
                        {
                            Index = _owner.SourceIndex(i),
                            Text = _owner.VisibleItem(i),
                            Bounds = textSlot,
                            IsSelected = isSelected,
                            IsHovered = isHighlighted,
                            Tokens = tokens,
                        }
                    );
                }
                else
                {
                    ThemeRenderer.DrawText(
                        ctx,
                        _owner.VisibleItem(i),
                        tokens.Foreground,
                        textSlot.X,
                        textSlot.Y,
                        textSlot.Width,
                        textSlot.Height,
                        tokens.FontSizeMd,
                        tokens.FontWeightNormal,
                        hAlign: 0,
                        vAlign: 1
                    );
                }

                if (isSelected)
                {
                    // Selection is never encoded by fill alone (selection.md §3.4): a right-aligned
                    // check glyph is the redundant non-color cue.
                    float checkX = contentArea.X + w - reserve - tokens.SpacingSm - CheckGlyphSize;
                    float checkY = itemY + (itemHeight - CheckGlyphSize) / 2f;
                    IconPainter.Stroke(ctx, IconKind.Check, checkX, checkY, CheckGlyphSize, tokens.Primary.Base);
                }
            }

            if (MaxScroll > 0)
            {
                _scrollbarTrack = new Layout.Rectangle(
                    contentArea.X + w - ScrollbarPainter.StripWidth,
                    contentArea.Y,
                    ScrollbarPainter.StripWidth,
                    contentArea.Height
                );
                _scrollbar.Paint(ctx, _scrollbarTrack, _scroller.Offset, rowCount * itemHeight, VisibleHeight, tokens);
                if (_scrollbar.IsAnimating || _scroller.IsAnimating)
                    Invalidate();
            }
        }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            _suppressClick = false;
            base.OnMouseDown(button, x, y);
            if (button != MouseButton.Left)
                return;

            if (_scrollbar.BeginDrag(_scrollbarTrack, x, y, _scroller.Offset, RowCount * ItemHeight, VisibleHeight) is int offset)
            {
                _scroller.SnapTo(Math.Clamp(offset, 0, MaxScroll));
                _suppressClick = true;
                if (_scrollbar.IsDragging) // stepper clicks don't drag — capturing would leak
                    (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
                Invalidate();
            }
        }

        protected internal override void OnMouseMove(int x, int y)
        {
            base.OnMouseMove(x, y);

            if (_scrollbar.IsDragging)
            {
                _scroller.SnapTo(
                    Math.Clamp(_scrollbar.DragTo(_scrollbarTrack, x, y, RowCount * ItemHeight, VisibleHeight), 0, MaxScroll)
                );
                Invalidate();
                return;
            }

            bool hoverChanged = MaxScroll > 0 ? _scrollbar.UpdateHover(_scrollbarTrack, x, y) : _scrollbar.ClearHover();
            if (hoverChanged)
                Invalidate();
            if (_scrollbar.IsHovered)
                return;

            var rowCount = RowCount;
            if (rowCount == 0)
                return; // Math.Clamp throws when min > max — an empty (or fully filtered out) list has no row to hover

            var itemHeight = ItemHeight;
            var index = Math.Clamp((y + _scroller.Offset) / itemHeight, 0, rowCount - 1);

            if (index != _highlightedIndex)
            {
                _highlightedIndex = index;
                Invalidate();
            }
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button != MouseButton.Left)
                return;

            if (_scrollbar.IsDragging)
            {
                _scrollbar.EndDrag();
                (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
                Invalidate();
            }
        }

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            if (_scrollbar.ClearHover())
                Invalidate();
        }

        protected internal override void OnClick()
        {
            if (_suppressClick)
            {
                _suppressClick = false;
                return;
            }

            base.OnClick();
            if (_highlightedIndex >= 0 && _highlightedIndex < RowCount)
                _owner.OnItemSelected(HighlightedSourceIndex);
        }

        public override Size MeasureOverride(Size available)
        {
            // _owner.Width is 0 until the ComboBox is arranged; the dropdown is measured
            // during Popover.Open (before arrange), so fall back to the offered width.
            // The window is capped at MaxVisibleItems; longer lists scroll. A busy dropdown must
            // fit its skeleton rows even when the items have not arrived yet.
            int height = _owner._isBusy ? Math.Max(VisibleHeight, SkeletonRowCount * ItemHeight) : VisibleHeight;
            int width = _owner.Width > 0 ? _owner.Width : available.Width;
            return new Size(Math.Max(width, _owner.DropdownMinWidth), height);
        }
    }
}
