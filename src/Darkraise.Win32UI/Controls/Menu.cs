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

    private int _highlightedIndex = -1;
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
    /// Corner radius for the per-item highlight fill (hover/open). Null paints the today-default sharp
    /// <c>FillRectangle</c>; a value switches to <c>FillRoundedRect</c>. Unrelated to <see cref="BoxStyle.
    /// Radius"/>/<see cref="BoxStyle.EffectiveRadius"/> — the bar's own outer chrome radius is a separate
    /// concept from this per-item paint detail.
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

    protected override BoxStyle ComputeBoxStyle() =>
        _showChrome
            ? new()
            {
                Background = BackgroundColor ?? Tokens.SurfaceHeader,
                // Bottom separator as a real box-model border (per-edge bottom thickness) rather than a
                // hand-painted DrawLine — the renderer draws it under the menu bar.
                BorderColor = Tokens.BorderSubtle,
                BorderThickness = new BorderThickness(0, 0, 0, 1),
            }
            : new();

    // ── Painting ──

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var h = (float)contentArea.Height;

        // Items
        int x = 0;
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var (textW, _) = Renderer.MeasureText(ctx, item.Text);
            int itemWidth = ItemWidthFor(textW);

            bool isHighlighted = i == _highlightedIndex || i == _openIndex;

            if (isHighlighted)
            {
                // Fill the full content height (already inset by the 1px bottom border) so the highlight
                // sits flush against the separator with no gap. This flush-fill invariant is guaranteed
                // only for the sharp default (FillRectangle) — an opted-in ItemCornerRadius rounds all
                // four corners of the same full-height rect, which can visually carve a gap at the top
                // edge and the separator depending on the radius; there is no vertical inset knob to turn
                // it into a pill, unlike e.g. SegmentedControl's inset selection. The open item uses the
                // same translucent SelectionFill recipe as every other "current" marker (design-system.md
                // §2) — never a solid accent block — so its label stays Foreground below rather than
                // switching on-color.
                var fillColor = i == _openIndex ? ItemOpenFill ?? Tokens.SelectionFill : ItemHoverFill ?? Tokens.Surface3;
                if (ItemCornerRadius is { } radius)
                    ctx.FillRoundedRect(x, 0, itemWidth, h, radius, fillColor);
                else
                    ctx.FillRectangle(x, 0, itemWidth, h, fillColor);
            }

            Renderer.DrawText(
                ctx,
                item.Text,
                Tokens.Foreground,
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

    // ── Mouse interaction ──

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);

        int newHighlight = IndexFromX(x);
        Cursor = newHighlight >= 0 ? CursorType.Hand : CursorType.Arrow;
        if (newHighlight == _highlightedIndex)
            return;

        _highlightedIndex = newHighlight;
        Invalidate();

        // If a popup is already open, switch to the new item's popup
        if (_openPopup is not null && newHighlight >= 0 && newHighlight != _openIndex)
            OpenDropdown(newHighlight);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();

        if (_openPopup is null)
        {
            _highlightedIndex = -1;
            Invalidate();
        }
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left)
            return;

        int index = IndexFromX(x);
        if (index < 0 || index >= Items.Count)
            return;

        if (_openPopup is not null && _openIndex == index)
            CloseDropdown();
        else
            OpenDropdown(index);
    }

    private void OpenDropdown(int index, bool highlightFirst = false)
    {
        if (index < 0 || index >= Items.Count)
            return;

        var item = Items[index];
        if (item.Children.Count == 0 && item.Command is null)
            return;

        // Close existing popup
        CloseDropdown();

        if (item.Children.Count == 0)
        {
            // No children, just execute the command
            if (item.Command is { } cmd && cmd.CanExecute(item.CommandParameter))
                cmd.Execute(item.CommandParameter);
            return;
        }

        var host = HostClientPoint(0, 0).Host;
        _openIndex = index;
        _openPopup = new MenuPopup(item.Children, CloseDropdown)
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
        int from = wasOpen ? _openIndex : _highlightedIndex;
        int next =
            from < 0
                ? (delta > 0 ? RovingIndex.First(Items.Count, IsNavigable) : RovingIndex.Last(Items.Count, IsNavigable))
                : RovingIndex.Move(Items.Count, from, delta, wrap: true, IsNavigable);
        if (next < 0)
            return;

        if (wasOpen)
        {
            // Neighbor-hop: close the current dropdown and open the neighbor's, highlighting its first
            // row (navigation.md:172 hover-follow parity).
            OpenDropdown(next, highlightFirst: true);
        }
        else
        {
            _highlightedIndex = next;
            Invalidate();
        }
    }

    private void OpenFocusedDropdown()
    {
        if (_highlightedIndex < 0)
            _highlightedIndex = RovingIndex.First(Items.Count, IsNavigable);
        if (_highlightedIndex >= 0)
            OpenDropdown(_highlightedIndex, highlightFirst: true);
    }

    /// <summary>Enter Alt/F10 menubar keyboard focus — highlight the first enabled top-level item.</summary>
    internal void BeginKeyboardFocus()
    {
        _highlightedIndex = RovingIndex.First(Items.Count, IsNavigable);
        Invalidate();
    }

    /// <summary>Leave menubar keyboard focus — clear the highlight when no dropdown is open.</summary>
    internal void EndKeyboardFocus()
    {
        if (_openPopup is null)
        {
            _highlightedIndex = -1;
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

    internal int HighlightedIndexForTest => _highlightedIndex;

    internal int OpenIndexForTest => _openIndex;

    internal bool IsDropdownOpenForTest => _openPopup is not null;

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
        if (_openPopup is null)
            return;

        _openPopup.CloseAll();
        _openPopup = null;
        _openIndex = -1;
        _highlightedIndex = -1;
        Invalidate();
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
        var h = Height > 0 ? Height : Tokens.ControlHeight;
        var w =
            Width > 0 ? Width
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
