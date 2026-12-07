namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Menu : Control
{
    public Menu()
    {
        Focusable = true;
        UsesBoxModel = true;
    }

    private int _hoverIndex = -1;
    private int _keyboardIndex = -1;
    private MenuPopup? _openPopup;
    private int _openIndex = -1;

    // navigation.md:130 MenuBar anatomy: top-level item has "SpacingMd horizontal padding" by default.
    // Single authority for the horizontal padding component of the width formula — every consumer of
    // item width (paint's own itemWidth, GetItemWidth, and therefore IndexFromX/GetItemX/ItemScreenRect)
    // reads this one property, so an ItemPadding override can never drift between them.
    private int ItemPaddingH => ItemPadding ?? Tokens.SpacingMd;

    // Single authority for the WIDTH FORMULA itself (not just the padding term): both the paint path
    // (OnPaintContent) and the layout/hit-test path (GetItemWidth) feed their own text-width measurement
    // — real DWrite for hit-testing, the drawing context's own MeasureText for paint — through this one
    // expression, so a future term (icon gutter, chevron, a height floor) added here reaches both instead
    // of drifting between two hand-typed copies. Border-box-local coordinate space (no content inset):
    // see GetItemWidth.
    private int ItemWidthFor(float textWidth) => (int)textWidth + ItemPaddingH * 2;

    public List<MenuItem> Items { get; } = [];

    /// <summary>
    /// Raised with the top-level item whose dropdown is about to open, before its popup is built from
    /// <see cref="MenuItem.Children"/>. The place to refresh state that moves without the host being
    /// told — whether Undo has anything to undo, whether the clipboard holds text — so a row is resolved
    /// when it is seen rather than when the bar was last rebuilt. Not raised for a childless item, which
    /// runs its command instead of opening.
    /// </summary>
    public event Action<MenuItem>? DropdownOpening;

    protected override string GetWindowClassName() => "DarkraiseMenu";

    // ── Box model ──

    private bool _showChrome = true;

    /// <summary>
    /// Whether the bar paints its own strip chrome — the <c>SurfaceHeader</c> fill and the
    /// 1px bottom <c>BorderSubtle</c> separator. Turn off when the bar sits inside a host
    /// that already paints the strip (the <c>WindowTitleBar</c> content slot — window-shell.md
    /// §WindowTitleBar "Menu title bar" variant), where the fill reads as a foreign slab over
    /// the caption and the separator strands mid-titlebar. Default true: standalone menu bars
    /// keep their chrome.
    /// </summary>
    public bool ShowChrome
    {
        get => _showChrome;
        set
        {
            if (_showChrome == value)
                return;
            _showChrome = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    private Color? _backgroundColorOverride;

    /// <summary>
    /// Bar fill override. When set, replaces <see cref="ThemeTokens.SurfaceHeader"/> in the standalone
    /// chrome fill. Null = keep the theme's header surface. Has no effect while <see cref="ShowChrome"/>
    /// is false — the chromeless path paints no fill at all (WindowTitleBar hosting), and this override
    /// must not resurrect one.
    /// </summary>
    public Color? BackgroundColor
    {
        get => _backgroundColorOverride;
        set
        {
            if (_backgroundColorOverride == value)
                return;
            _backgroundColorOverride = value;
            InvalidateBoxStyle();
        }
    }

    private int? _itemPaddingOverride;

    /// <summary>
    /// Horizontal padding override for top-level bar items (see <see cref="ItemPaddingH"/>). Null keeps
    /// the theme's <see cref="ThemeTokens.SpacingMd"/>. Changing this shifts every consumer of the shared
    /// width math together — paint, hit-test (<c>IndexFromX</c>/<c>GetItemX</c>), and dropdown
    /// positioning (<c>ItemScreenRect</c>) — since they all read <see cref="ItemPaddingH"/>.
    /// </summary>
    public int? ItemPadding
    {
        get => _itemPaddingOverride;
        set
        {
            if (_itemPaddingOverride == value)
                return;
            _itemPaddingOverride = value;
            Invalidate();
            RequestHostLayout(); // padding feeds the unbounded-measure item-width sum
        }
    }

    private int? _itemCornerRadiusOverride;

    /// <summary>
    /// Corner radius for the per-item highlight. In <see cref="MenuItemStyle.Pill"/> it replaces
    /// <see cref="ThemeTokens.RadiusSm"/>; in <see cref="MenuItemStyle.Strip"/> a value switches the full-slot
    /// fill from <c>FillRectangle</c> to <c>FillRoundedRect</c> at exactly this radius; in Pill it is clamped to half
    /// the fill height. Unrelated to the bar's own <see cref="BoxStyle.Radius"/>.
    /// </summary>
    public int? ItemCornerRadius
    {
        get => _itemCornerRadiusOverride;
        set
        {
            if (_itemCornerRadiusOverride == value)
                return;
            _itemCornerRadiusOverride = value;
            Invalidate();
        }
    }

    private Color? _itemHoverFillOverride;

    /// <summary>Highlight fill for a hovered/keyboard-focused (not open) top-level item. Null keeps
    /// <see cref="ThemeTokens.Surface3"/>.</summary>
    public Color? ItemHoverFill
    {
        get => _itemHoverFillOverride;
        set
        {
            if (_itemHoverFillOverride == value)
                return;
            _itemHoverFillOverride = value;
            Invalidate();
        }
    }

    private Color? _itemOpenFillOverride;

    /// <summary>Highlight fill for the top-level item whose dropdown is open. Null keeps
    /// <see cref="ThemeTokens.SelectionFill"/>.</summary>
    public Color? ItemOpenFill
    {
        get => _itemOpenFillOverride;
        set
        {
            if (_itemOpenFillOverride == value)
                return;
            _itemOpenFillOverride = value;
            Invalidate();
        }
    }

    private MenuItemStyle _itemStyle = MenuItemStyle.Pill;

    /// <summary>
    /// How a hovered, keyboard-focused or open top-level item is marked. <see cref="ItemHoverFill"/> and
    /// <see cref="ItemOpenFill"/> apply to <see cref="MenuItemStyle.Pill"/> and <see cref="MenuItemStyle.Strip"/>
    /// only.
    /// </summary>
    public MenuItemStyle ItemStyle
    {
        get => _itemStyle;
        set
        {
            if (_itemStyle == value)
                return;
            _itemStyle = value;
            Invalidate();
        }
    }

    private const int PillInsetX = 2;
    private const int PillInsetYMax = 4;
    private const float GhostUnderlineHeight = 2f;

    // With items, the keyboard title carries the ring; with none there is no title, so the bar itself does.
    protected override BoxStyle ComputeBoxStyle()
    {
        _styledEmpty = Items.Count == 0;
        return _showChrome
            ? new()
            {
                Background = BackgroundColor ?? Tokens.SurfaceHeader,
                // Bottom separator as a real box-model border (per-edge bottom thickness) rather than a
                // hand-painted DrawLine — the renderer draws it under the menu bar.
                BorderColor = Tokens.BorderSubtle,
                BorderThickness = new BorderThickness(0, 0, 0, 1),
                FocusRing = EmptyBarRing,
            }
            : new() { FocusRing = EmptyBarRing };
    }

    // Items is a plain list that raises nothing when it fills or empties, so the bar's ring is re-checked here.
    private bool? _styledEmpty;

    internal override void SyncBoxStyleToState()
    {
        if (_styledEmpty is { } empty && empty != (Items.Count == 0))
            InvalidateBoxStyle(animate: false);
    }

    private FocusRing? EmptyBarRing => IsFocusVisible && Items.Count == 0 ? FocusRing.Default(Tokens) : null;

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var h = (float)contentArea.Height;

        int x = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var (textW, _) = ThemeRenderer.MeasureText(ctx, item.Text);
            int itemWidth = ItemWidthFor(textW);

            bool isOpen = i == _openIndex;
            bool isKeyboard = i == _keyboardIndex;
            bool isHighlighted = isOpen || isKeyboard || i == _hoverIndex;
            if (isHighlighted)
                PaintHighlight(ctx, x, itemWidth, h, isOpen);
            // While a dropdown is open the popup's roving highlight shows the keyboard position instead.
            if (isKeyboard && IsFocusVisible && _openIndex < 0)
                PaintFocusRing(ctx, x, itemWidth, h);

            // An open item keeps a Foreground label on its translucent SelectionFill (design-system.md §2),
            // never an on-accent colour. Ghost dims labels at rest because it has no fill to carry state.
            var labelColor =
                !item.IsEnabled ? Tokens.ForegroundSubtle
                : ItemStyle == MenuItemStyle.Ghost && !isHighlighted ? Tokens.ForegroundMuted
                : Tokens.Foreground;
            ThemeRenderer.DrawText(
                ctx,
                item.Text,
                labelColor,
                x + ItemPaddingH,
                0,
                itemWidth - ItemPaddingH * 2,
                (int)h,
                Tokens.FontSizeMd,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );

            x += itemWidth;
        }
    }

    /// <summary>Paint only: hit-testing and dropdown anchoring keep the full slot, so the inset can never
    /// move where an item opens.</summary>
    private (float X, float Y, float W, float H) HighlightRect(int x, int itemWidth, float h)
    {
        if (ItemStyle == MenuItemStyle.Strip)
            return (x, 0f, itemWidth, h);
        int insetY = Math.Min(PillInsetYMax, (int)h / 4);
        return (x + PillInsetX, insetY, itemWidth - PillInsetX * 2, h - insetY * 2);
    }

    private float HighlightRadius(float fillHeight) => Math.Min(ItemCornerRadius ?? Tokens.RadiusSm, fillHeight / 2f);

    private void PaintHighlight(IDrawingContext ctx, int x, int itemWidth, float h, bool isOpen)
    {
        var (fx, fy, fw, fh) = HighlightRect(x, itemWidth, h);
        if (ItemStyle == MenuItemStyle.Ghost)
        {
            if (isOpen)
                ctx.FillRectangle(
                    x + ItemPaddingH,
                    fy + fh - GhostUnderlineHeight,
                    itemWidth - ItemPaddingH * 2,
                    GhostUnderlineHeight,
                    Tokens.Primary.Base
                );
            return;
        }

        var fill = isOpen ? ItemOpenFill ?? Tokens.SelectionFill : ItemHoverFill ?? Tokens.Surface3;
        if (ItemStyle != MenuItemStyle.Strip)
            ctx.FillRoundedRect(fx, fy, fw, fh, HighlightRadius(fh), fill);
        else if (ItemCornerRadius is { } stripRadius)
            ctx.FillRoundedRect(fx, fy, fw, fh, stripRadius, fill);
        else
            ctx.FillRectangle(fx, fy, fw, fh, fill);
    }

    /// <summary>
    /// The §6 focus treatment (navigation.md) on one item rather than the control's box. Both strokes sit on
    /// the highlight's own rect: the backend rasterises a stroke inside its geometry, so neither spills over
    /// the caption or the neighbouring item.
    /// </summary>
    private void PaintFocusRing(IDrawingContext ctx, int x, int itemWidth, float h)
    {
        var (fx, fy, fw, fh) = HighlightRect(x, itemWidth, h);
        float radius = ItemStyle == MenuItemStyle.Strip ? Math.Min(ItemCornerRadius ?? 0, fh / 2f) : HighlightRadius(fh);
        var ring = FocusRing.Default(Tokens);
        ctx.DrawRoundedRect(fx, fy, fw, fh, radius, ring.Color, ring.Width);
        if (ring.InnerColor is { } inner)
            ctx.DrawRoundedRect(fx, fy, fw, fh, radius, inner, ring.InnerWidth);
    }

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int hit = IndexFromX(x);
        int newHighlight = hit >= 0 && IsNavigable(hit) ? hit : -1;
        Cursor = newHighlight >= 0 ? CursorType.Hand : CursorType.Arrow;
        if (newHighlight == _hoverIndex)
            return;

        _hoverIndex = newHighlight;
        Invalidate();

        // If a popup is already open, switch to the new item's popup
        if (_openPopup is not null && newHighlight != _openIndex && CanHoverOpen(newHighlight))
            OpenDropdown(newHighlight);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_openPopup is null)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        int index = IndexFromX(x);
        if (index < 0 || index >= Items.Count || !IsNavigable(index))
            return;

        _keyboardIndex = -1;
        Invalidate();

        var router = (OwnerWindow ?? FindOwnerWindow())?.InputRouter;
        if (_openPopup is not null && _openIndex == index)
        {
            CloseDropdown();
            // The dropdown's own dismissal path finds it already closed, so menu mode ends here.
            if (router is { IsMenuBarActive: true })
                router.ExitMenuBar();
            return;
        }
        if (Items[index].Children.Count == 0)
            router?.KeepFocusOnClick();
        else
            router?.EnterMenuBarByClick(this);
        OpenDropdown(index);
    }

    private void OpenDropdown(int index, bool highlightFirst = false)
    {
        if (index < 0 || index >= Items.Count || !IsNavigable(index))
            return;

        var item = Items[index];
        if (item.Children.Count == 0 && item.Command is null)
            return;

        // Close existing popup
        CloseDropdown();

        if (item.Children.Count == 0)
        {
            _hoverIndex = -1;
            _keyboardIndex = -1;
            Invalidate();
            if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
                cmd.Execute(item.CommandParameter);
            return;
        }

        DropdownOpening?.Invoke(item);

        var host = HostClientPoint(0, 0).Host;
        _openIndex = index;
        _keyboardIndex = index;
        _returnToBarOnDismiss = false;
        _openPopup = new MenuPopup(item.Children, OnDropdownDismissed)
        {
            TriggerScreenRect = ItemScreenRect(index),
            OwnerHandle = host,
            // Individual bar items aren't separate Controls (just painted regions), so the whole
            // Menu is the finest-grained focus target Esc-close can return to.
            OwnerWindow = OwnerWindow ?? FindOwnerWindow(),
            Trigger = this,
        };
        // Keyboard-opened dropdowns (Down/Enter, neighbor-hop) land on their first enabled row;
        // mouse-opened ones stay unhighlighted until the pointer moves into them.
        if (highlightFirst)
            _openPopup.HighlightFirstEnabled();

        // Open the dropdown directly under the bar item. In retained (visual-node) mode the Menu has
        // no HWND, so map through the host window's client area. A Menu with no HWND host at all
        // (unit tests only — a real menubar always has a Window ancestor) has nowhere on screen to
        // place the popup, so the dropdown state is tracked without creating the HWND.
        if (host != IntPtr.Zero)
        {
            var (px, py) = ToScreen(GetItemX(index), Height);
            _openPopup.Show(px, py);
        }

        Invalidate();
    }

    // ── Hover transfer between open dropdowns ──

    private int _pendingTransferIndex = -1;

    /// <summary>
    /// Whether a mere hover may open top-level item <paramref name="index"/>. Deliberately stricter than
    /// <see cref="OpenDropdown"/>, which also accepts a childless item and then EXECUTES its command: a
    /// pointer sweeping across the bar must never invoke anything, and must not open a disabled item
    /// either. The single authority for that policy — both hover entry points read it.
    /// </summary>
    private bool CanHoverOpen(int index) =>
        index >= 0 && index < Items.Count && IsNavigable(index) && Items[index].Children.Count > 0;

    /// <summary>
    /// Resolve a SCREEN point against the bar. Returns <c>false</c> when the point is off the bar
    /// entirely — the caller must not read that as any kind of bar hover. Returns <c>true</c> with
    /// <paramref name="index"/> = −1 when the point is on the bar strip but not on an item a hover may
    /// open (past the last item, or on a separator / disabled / command-only item), and <c>true</c> with
    /// a real index otherwise.
    /// </summary>
    internal bool TryHitBar(POINT screenPoint, out int index)
    {
        index = -1;
        if (Items.Count == 0)
            return false;

        // The strip and the per-item rects are mapped by the one ToScreen used to place the dropdown,
        // with the same local y arguments (0 and Height), so their vertical bands are identical by
        // construction and a transfer can never disagree with where the popup was opened. That band is
        // also the Y bound IndexFromX lacks — without it a cursor far below the bar, or over another
        // window in the same vertical column, would resolve to a bar item.
        var (stripLeft, stripTop) = ToScreen(0, 0);
        var (stripRight, stripBottom) = ToScreen(Width, Height);
        if (screenPoint.X < stripLeft || screenPoint.X >= stripRight)
            return false;
        if (screenPoint.Y < stripTop || screenPoint.Y >= stripBottom)
            return false;

        for (int i = 0; i < Items.Count; i++)
        {
            var rect = ItemScreenRect(i);
            if (screenPoint.X < rect.Left || screenPoint.X >= rect.Right)
                continue;
            if (CanHoverOpen(i))
                index = i;
            return true;
        }
        return true;
    }

    /// <summary>
    /// The pointer is over the bar while a dropdown is open (reported by the popup that holds capture).
    /// Queue a switch to the hovered item's dropdown. Returns true when a transfer is now pending.
    /// </summary>
    internal bool TryTransferHoverTo(POINT screenPoint)
    {
        if (_openPopup is null || !TryHitBar(screenPoint, out int index) || index < 0 || index == _openIndex)
            return false;

        // Work enqueued while the pump is not running never drains, and the invoke queue is static and
        // process-wide, so it would surface in whatever pumps next.
        if (!MessageLoop.IsRunning)
            return false;

        if (ClaimTransferSlot(index))
        {
            // Never inline: the switch closes this dropdown, and CloseAll's ReleaseCapture makes Windows
            // send WM_CAPTURECHANGED to the popup, which dismisses back into CloseDropdown — all while
            // the popup is still inside the WM_MOUSEMOVE that asked for the transfer.
            MessageLoop.BeginInvoke(RunPendingTransfer);
        }
        return true;
    }

    /// <summary>
    /// Record <paramref name="index"/> as the transfer target, returning true only when the caller must
    /// actually post the deferred run. A single sweep across the bar produces one report per mouse
    /// sample; posting each one would queue a full close+open per sample (visible flicker) and end on an
    /// item the pointer left long ago, so later samples only retarget the one pending transfer.
    /// </summary>
    private bool ClaimTransferSlot(int index)
    {
        bool wasPending = _pendingTransferIndex >= 0;
        _pendingTransferIndex = index;
        return !wasPending;
    }

    private void RunPendingTransfer()
    {
        int index = _pendingTransferIndex;
        _pendingTransferIndex = -1;
        if (NativeMethods.GetCursorPos(out var cursor))
            CommitHoverTransfer(index, cursor);
    }

    /// <summary>
    /// Perform a queued transfer, re-validated against the LIVE cursor: the queued index is only as
    /// fresh as the mouse sample that produced it, and the menu may have closed or moved on before the
    /// pump drained.
    /// </summary>
    internal void CommitHoverTransfer(int index, POINT livePoint)
    {
        if (index < 0 || _openPopup is null || index == _openIndex)
            return;
        if (!TryHitBar(livePoint, out int live) || live != index)
            return;
        OpenDropdown(index);
    }

    internal int PendingTransferIndexForTest => _pendingTransferIndex;

    internal bool ClaimTransferSlotForTest(int index) => ClaimTransferSlot(index);

    // ── Keyboard navigation (menubar; Task 4.5c, ON-7) ──

    private bool IsNavigable(int i) => Items[i].IsEnabled && !Items[i].IsSeparator;

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (Items.Count == 0)
            return base.OnKeyDown(keyCode);

        switch (keyCode)
        {
            case VirtualKeys.Left:
                MoveTopLevel(-1);
                return true;
            case VirtualKeys.Right:
                MoveTopLevel(1);
                return true;
            case VirtualKeys.Down:
            case VirtualKeys.Return:
                // Down/Enter with no dropdown opens the focused one; with a dropdown open these are
                // forwarded to the MenuPopup overlay by the router and never reach here.
                if (_openPopup is null)
                    OpenFocusedDropdown();
                return true;
            case VirtualKeys.Escape:
                // A dropdown Esc-closes through the router's overlay stack, not here. This Esc (no
                // dropdown open) exits Alt/F10 menubar keyboard focus; a Tab-focused bar lets it bubble.
                if (_openPopup is null && (OwnerWindow ?? FindOwnerWindow())?.InputRouter is { IsMenuBarActive: true } router)
                {
                    router.ExitMenuBar();
                    return true;
                }
                return false;
        }
        return base.OnKeyDown(keyCode);
    }

    private void MoveTopLevel(int delta)
    {
        bool wasOpen = _openPopup is not null;
        int from = wasOpen ? _openIndex : _keyboardIndex;
        int next =
            from < 0
                ? (delta > 0 ? RovingIndex.First(Items.Count, IsNavigable) : RovingIndex.Last(Items.Count, IsNavigable))
                : RovingIndex.Move(Items.Count, from, delta, wrap: true, IsNavigable);
        if (next < 0)
            return;

        _keyboardIndex = next;
        // A bar focused by a click has no ring until the keyboard moves it (TabControl does the same).
        IsFocusVisible = true;
        if (wasOpen)
        {
            // Neighbor-hop: close the current dropdown and open the neighbor's, highlighting its first
            // row (navigation.md:172 hover-follow parity).
            OpenDropdown(next, highlightFirst: true);
        }
        else
        {
            Invalidate();
        }
    }

    private void OpenFocusedDropdown()
    {
        if (_keyboardIndex < 0)
            _keyboardIndex = RovingIndex.First(Items.Count, IsNavigable);
        if (_keyboardIndex < 0)
            return;
        IsFocusVisible = true;
        OpenDropdown(_keyboardIndex, highlightFirst: true);
    }

    /// <summary>Enter Alt/F10 menubar keyboard focus — the first enabled top-level item takes the keyboard.</summary>
    internal void BeginKeyboardFocus()
    {
        _keyboardIndex = RovingIndex.First(Items.Count, IsNavigable);
        Invalidate();
    }

    /// <summary>Leave menubar keyboard focus — drop the keyboard item when no dropdown is open.</summary>
    internal void EndKeyboardFocus()
    {
        if (_openPopup is null)
        {
            _keyboardIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnGotFocus()
    {
        base.OnGotFocus();
        // Tab-in: SetFocus has already set IsFocusVisible; Alt/F10 entry has already set the index.
        if (IsFocusVisible && _keyboardIndex < 0)
        {
            _keyboardIndex = RovingIndex.First(Items.Count, IsNavigable);
            Invalidate();
        }
    }

    protected internal override void OnLostFocus()
    {
        base.OnLostFocus();
        (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.LeaveMenuBarByClick(this);
        if (_keyboardIndex >= 0)
        {
            _keyboardIndex = -1;
            Invalidate();
        }
    }

    /// <summary>
    /// Map a point in the Menu's content space to screen coordinates. Walks up to the nearest
    /// ancestor that owns a native HWND (the Window, or the Menu itself in HWND mode), accumulating
    /// each control's offset — which also picks up any enclosing scroll offset.
    /// </summary>
    private (int X, int Y) ToScreen(int localX, int localY)
    {
        var (host, ax, ay) = HostClientPoint(localX, localY);
        if (host == IntPtr.Zero)
            return (ax, ay);
        float scale = DpiUtil.ScaleFor(host);
        var pt = new POINT { X = DpiUtil.ToPhysical(ax, scale), Y = DpiUtil.ToPhysical(ay, scale) };
        NativeMethods.ClientToScreen(host, ref pt);
        return (pt.X, pt.Y);
    }

    /// <summary>The Menu's HWND host together with the point mapped into that host's logical client space.</summary>
    private (IntPtr Host, int X, int Y) HostClientPoint(int localX, int localY)
    {
        // HWND-backed menu: map directly through its own client area.
        if (!IsVisualNode && Handle != IntPtr.Zero)
            return (Handle, localX, localY);

        // Visual-node menu: accumulate offsets up to the host Window/Popover (skipping any
        // intermediate control that happens to own an HWND), then map through its client area.
        int ax = localX,
            ay = localY;
        for (Control? c = this; c is not null; c = c.Parent)
        {
            if ((c is Window || c is Popover) && c.Handle != IntPtr.Zero)
                return (c.Handle, ax, ay);
            ax += c.X;
            ay += c.Y;
        }
        return (IntPtr.Zero, ax, ay);
    }

    internal (int X, int Y) DropdownPointForTest(int index) => ToScreen(GetItemX(index), Height);

    /// <summary>Sets the open-item index directly, bypassing <see cref="OpenDropdown"/>'s real popup HWND
    /// so tests can exercise the open-item paint state without creating a native window.</summary>
    internal void SetOpenIndexForTest(int index) => _openIndex = index;

    internal int HighlightedIndexForTest => _hoverIndex;

    internal int KeyboardIndexForTest => _keyboardIndex;

    internal int OpenIndexForTest => _openIndex;

    internal bool IsDropdownOpen => _openPopup is not null;

    internal bool IsDropdownOpenForTest => IsDropdownOpen;

    internal MenuPopup? OpenPopupForTest => _openPopup;

    /// <summary>Exposes the shared width formula so tests can confirm both <see cref="OnPaintContent"/>
    /// and <see cref="GetItemWidth"/> route their own text-width measurement through it, rather than
    /// each carrying its own copy of the arithmetic.</summary>
    internal int ItemWidthForTest(float textWidth) => ItemWidthFor(textWidth);

    internal int GetItemWidthForTest(string text) => GetItemWidth(text);

    /// <summary>Open a dropdown running the real open/close logic minus the HWND (host is zero in tests).</summary>
    internal void OpenDropdownForTest(int index, bool highlightFirst = false) => OpenDropdown(index, highlightFirst);

    private RECT ItemScreenRect(int index)
    {
        int itemX = GetItemX(index);
        int itemW = GetItemWidth(Items[index].Text);
        var (sx, sy) = ToScreen(itemX, 0);
        // Map the bottom-right corner through the same conversion so the rect edges land on
        // the same physical pixels the dropdown-point mapping produces.
        var (ex, ey) = ToScreen(itemX + itemW, Height);
        return new RECT
        {
            Left = sx,
            Top = sy,
            Right = ex,
            Bottom = ey,
        };
    }

    internal void CloseDropdown()
    {
        if (_openPopup is not { } popup)
            return;

        // Cleared before CloseAll: its ReleaseCapture sends the popup a synchronous WM_CAPTURECHANGED that
        // dismisses back into OnDropdownDismissed, which must find the dropdown already closed.
        _openPopup = null;
        _openIndex = -1;
        _hoverIndex = -1;
        _keyboardIndex = -1;
        popup.CloseAll();
        Invalidate();
    }

    private bool _returnToBarOnDismiss;

    /// <summary>Called by the open dropdown just before an Esc dismissal, so the close hands the selection
    /// back to the item that was open and stays in menu mode, as a native menu bar does.</summary>
    internal void ReturnToBarOnDismiss() => _returnToBarOnDismiss = true;

    private void OnDropdownDismissed()
    {
        int wasOpen = _openIndex;
        bool returnToBar = _returnToBarOnDismiss;
        _returnToBarOnDismiss = false;
        if (_openPopup is null)
            return;

        CloseDropdown();
        if (returnToBar)
        {
            _keyboardIndex = wasOpen;
            IsFocusVisible = true;
            Invalidate();
        }
        // Any other dismissal (a command ran, an outside click, or the single Esc that closes a click-opened
        // menu) ends Alt/F10 menu mode here, before the command executes, so focus is back where it was and a
        // command that moves focus keeps its move.
        else if ((OwnerWindow ?? FindOwnerWindow())?.InputRouter is { IsMenuBarActive: true } router)
        {
            router.ExitMenuBar();
        }
    }

    /// <summary>
    /// The single authority for item width used by every positional consumer (<see cref="IndexFromX"/>,
    /// <see cref="GetItemX"/>, <see cref="ItemScreenRect"/>, <see cref="TotalItemsWidth"/>). Returns a
    /// control-local BORDER-BOX-relative width — paint, hit-testing, and dropdown positioning all lay
    /// items out from local x = 0 (<c>OnPaintContent</c> ignores <c>contentArea.X</c>/<c>.Y</c>), so this
    /// must never subtract the border+padding content inset even though <c>ComputeContentArea</c> applies
    /// one; doing so would desync hit-testing from paint.
    /// </summary>
    private int GetItemWidth(string text)
    {
        var (textW, _) = Graphics.Direct2D.DWriteTextMeasurer.Instance.MeasureText(text, Tokens.FontFamily, Tokens.FontSizeMd, 0);
        return ItemWidthFor(textW);
    }

    private int IndexFromX(int x)
    {
        if (Items.Count == 0)
            return -1;

        int currentX = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            int itemWidth = GetItemWidth(Items[i].Text);
            if (x >= currentX && x < currentX + itemWidth)
                return i;
            currentX += itemWidth;
        }

        return -1;
    }

    private int GetItemX(int index)
    {
        int x = 0;
        for (int i = 0; i < index && i < Items.Count; i++)
            x += GetItemWidth(Items[i].Text);
        return x;
    }

    // ── Layout ──

    public override Size MeasureOverride(Size available)
    {
        var h = HasExplicitHeight ? AuthoredHeight : Tokens.ControlHeight;
        var w =
            HasExplicitWidth ? AuthoredWidth
            : available.Width < int.MaxValue / 2 ? available.Width
            : TotalItemsWidth();
        return new Size(w, h);
    }

    private int TotalItemsWidth()
    {
        int total = 0;
        for (int i = 0; i < Items.Count; i++)
            total += GetItemWidth(Items[i].Text);
        return total;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
        _openPopup?.Invalidate();
    }
}
