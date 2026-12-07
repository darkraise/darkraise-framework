namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>One level of a <see cref="Breadcrumb"/> trail.</summary>
/// <param name="Label">The text shown for the level; a long label is truncated in the middle.</param>
/// <param name="Icon">An optional glyph drawn before the label.</param>
/// <param name="Tag">Caller data handed back untouched through <see cref="Breadcrumb.ItemClicked"/>.</param>
public sealed record BreadcrumbItem(string Label, IconKind? Icon = null, object? Tag = null);

/// <summary>Text and row size of a <see cref="Breadcrumb"/>.</summary>
public enum BreadcrumbSize
{
    /// <summary>Compact row height and 14px glyphs.</summary>
    Sm,

    /// <summary>Standard row height and 16px glyphs.</summary>
    Md,
}

/// <summary>
/// A trail of clickable ancestors joined by chevrons; the last item is the current page. When the trail
/// does not fit, the middle collapses into a "…" chip that lists the hidden items in a menu.
/// </summary>
public sealed class Breadcrumb : Control
{
    internal const int MaxLabelWidth = 160;
    private const string Ellipsis = "…";
    private const int NoFocus = int.MinValue;

    internal readonly record struct Slot(int ItemIndex, float X, float Width, string Display);

    private IReadOnlyList<BreadcrumbItem> _items = [];
    private BreadcrumbSize _size = BreadcrumbSize.Md;

    // The focused item rather than its slot, so a resize that re-collapses the trail keeps the ring on it;
    // -1 is the ellipsis.
    private int _focusItem = NoFocus;
    private int _hoverSlot = -1;
    private int _pressSlot = -1;
    private DropdownMenu? _overflowMenu;

    // The last layout and every input it was laid out from: paint, every pointer move, key and focus change read
    // the slots, and each layout measures every label.
    private List<Slot>? _slots;
    private float _slotsAvailable;
    private int _slotsThemeGeneration;
    private BreadcrumbSize _slotsSize;
    private BreadcrumbItem[] _slotsItems = [];

    /// <summary>Creates an empty, focusable breadcrumb.</summary>
    public Breadcrumb() => Focusable = true;

    /// <summary>
    /// Raised when a clickable item is chosen, from the bar or from the overflow menu. It fires after the
    /// overflow menu (if the choice came from it) has been asked to close; the current item never raises it.
    /// </summary>
    public event Action<BreadcrumbItem>? ItemClicked;

    /// <summary>The trail from root to current page; the last item is the current page.</summary>
    public IReadOnlyList<BreadcrumbItem> Items
    {
        get => _items;
        set
        {
            _items = value ?? [];
            _focusItem = NoFocus;
            _hoverSlot = -1;
            RequestHostLayout();
            Invalidate();
        }
    }

    /// <summary>Text and row size.</summary>
    public BreadcrumbSize Size
    {
        get => _size;
        set
        {
            _size = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    private float FontSize => _size == BreadcrumbSize.Sm ? Tokens.FontSizeSm : Tokens.FontSizeMd;

    private float GlyphSize => _size == BreadcrumbSize.Sm ? 14f : 16f;

    private int RowHeight => _size == BreadcrumbSize.Sm ? Tokens.CellSm : Tokens.Cell;

    private static float PadX => Tokens.SpacingXs;

    private float SeparatorWidth => GlyphSize + 2 * Tokens.SpacingXs;

    private float EllipsisWidth => MeasureText(Ellipsis) + 2 * PadX;

    private static int CurrentItemWeight => Tokens.FontWeightBold;

    private static float EmphasisSize => ResolveFontSize(Theming.FontSize.Emphasis);

    private float MeasureText(string text, bool current = false) =>
        ThemeRenderer
            .MeasureText(text, current ? EmphasisSize : FontSize, current ? CurrentItemWeight : Tokens.FontWeightNormal)
            .Width;

    internal static string TruncateMiddle(string text, float maxWidth, Func<string, float> measure)
    {
        if (measure(text) <= maxWidth)
            return text;
        int lo = 0;
        int hi = text.Length - 1;
        string best = Ellipsis;
        while (lo <= hi)
        {
            int keep = (lo + hi) / 2;
            int head = (keep + 1) / 2;
            int tail = keep / 2;
            string candidate = text[..head] + Ellipsis + text[(text.Length - tail)..];
            if (measure(candidate) <= maxWidth)
            {
                best = candidate;
                lo = keep + 1;
            }
            else
            {
                hi = keep - 1;
            }
        }
        return best;
    }

    private bool IsCurrent(int index) => index == _items.Count - 1;

    private string Display(int index)
    {
        bool current = IsCurrent(index);
        return TruncateMiddle(_items[index].Label, MaxLabelWidth, s => MeasureText(s, current));
    }

    private float NaturalWidth(int index) =>
        2 * PadX
        + (_items[index].Icon is null ? 0f : GlyphSize + Tokens.SpacingXs)
        + MeasureText(Display(index), IsCurrent(index));

    private List<Slot> ComputeSlots(float available)
    {
        if (_slots is not null && SlotInputsMatch(available))
            return _slots;
        _slots = LayOutSlots(available);
        _slotsAvailable = available;
        _slotsThemeGeneration = ThemeManager.Generation;
        _slotsSize = _size;
        _slotsItems = [.. _items];
        return _slots;
    }

    // Items is compared item by item rather than by reference, because a caller may edit the list it handed over in
    // place; BreadcrumbItem is an immutable record, so reference equality per item is enough. Width and Padding reach
    // the key through the available width, and every theme or density change bumps the generation.
    private bool SlotInputsMatch(float available)
    {
        if (
            available != _slotsAvailable
            || _slotsThemeGeneration != ThemeManager.Generation
            || _slotsSize != _size
            || _slotsItems.Length != _items.Count
        )
            return false;
        for (int i = 0; i < _slotsItems.Length; i++)
        {
            if (!ReferenceEquals(_slotsItems[i], _items[i]))
                return false;
        }
        return true;
    }

    private List<Slot> LayOutSlots(float available)
    {
        if (_items.Count == 0)
            return [];
        var widths = new float[_items.Count];
        for (int i = 0; i < widths.Length; i++)
            widths[i] = NaturalWidth(i);
        var indices = BreadcrumbCollapse.Collapse(widths, SeparatorWidth, EllipsisWidth, available);
        var slots = new List<Slot>(indices.Count);
        float x = 0f;
        foreach (int index in indices)
        {
            if (slots.Count > 0)
                x += SeparatorWidth;
            float w = index < 0 ? EllipsisWidth : widths[index];
            slots.Add(new Slot(index, x, w, index < 0 ? Ellipsis : Display(index)));
            x += w;
        }
        return slots;
    }

    private bool IsClickable(Slot slot) => slot.ItemIndex < 0 || slot.ItemIndex < _items.Count - 1;

    // The same layout OnPaintContent draws: the content box's width, with slot X relative to its left edge.
    private List<Slot> CurrentSlots() => ComputeSlots(LocalContentBox().Width);

    /// <inheritdoc />
    public override Size MeasureOverride(Size available)
    {
        float natural = 0f;
        if (_items.Count > 0)
        {
            natural = (_items.Count - 1) * SeparatorWidth;
            for (int i = 0; i < _items.Count; i++)
                natural += NaturalWidth(i);
        }
        var box = InflateByBoxInsets(new Size((int)MathF.Ceiling(natural), RowHeight));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }

    /// <inheritdoc />
    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // With no item there is nothing of its own to ring, so the control's whole box shows the ring.
        if (_items.Count == 0 && IsFocusVisible)
            VisualTreeRenderer.PaintFocusRing(
                ctx,
                Width,
                Height,
                new BoxStyle { FocusRing = FocusRing.Default(Tokens), Radius = new CornerRadius(Tokens.RadiusSm) }
            );
        var slots = ComputeSlots(contentArea.Width);
        int focusSlot = FocusSlot(slots);
        float glyphY = contentArea.Y + (contentArea.Height - GlyphSize) / 2f;
        uint clip = ctx.SaveState();
        ctx.SetClip(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height);
        for (int i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            float x = contentArea.X + slot.X;
            if (i > 0)
            {
                IconPainter.Stroke(
                    ctx,
                    IconKind.ChevronRight,
                    x - SeparatorWidth + (SeparatorWidth - GlyphSize) / 2f,
                    glyphY,
                    GlyphSize,
                    Tokens.ForegroundSubtle,
                    1.35f
                );
            }

            bool isCurrent = IsCurrent(slot.ItemIndex);
            bool clickable = IsClickable(slot);
            bool hovered = Enabled && clickable && i == _hoverSlot;
            if (hovered)
                ctx.FillRoundedRect(
                    x,
                    contentArea.Y,
                    slot.Width,
                    contentArea.Height,
                    Tokens.RadiusSm,
                    Tokens.HoverStepFor(HostSurface)
                );
            if (i == focusSlot && IsFocusVisible)
                ctx.DrawRoundedRect(x, contentArea.Y, slot.Width, contentArea.Height, Tokens.RadiusSm, Tokens.BorderFocus, 1f);

            var color = isCurrent || hovered ? Tokens.Foreground : Tokens.ForegroundMuted;
            float textX = x + PadX;
            if (slot.ItemIndex >= 0 && _items[slot.ItemIndex].Icon is { } icon)
            {
                IconPainter.Stroke(ctx, icon, textX, glyphY, GlyphSize, color, 1.35f);
                textX += GlyphSize + Tokens.SpacingXs;
            }
            ThemeRenderer.DrawText(
                ctx,
                slot.Display,
                color,
                textX,
                contentArea.Y,
                x + slot.Width - PadX - textX,
                contentArea.Height,
                isCurrent ? EmphasisSize : FontSize,
                isCurrent ? CurrentItemWeight : Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1
            );
        }
        ctx.RestoreState(clip);
    }

    private void Activate(int slotIndex)
    {
        var slots = CurrentSlots();
        if (!Enabled || slotIndex < 0 || slotIndex >= slots.Count || !IsClickable(slots[slotIndex]))
            return;
        var slot = slots[slotIndex];
        if (slot.ItemIndex >= 0)
        {
            ItemClicked?.Invoke(_items[slot.ItemIndex]);
            return;
        }

        if (_overflowMenu is { IsOpen: true } open)
        {
            open.IsOpen = false;
            return;
        }
        _overflowMenu?.Dispose();
        var shown = slots.Where(s => s.ItemIndex >= 0).Select(s => s.ItemIndex).ToHashSet();
        var menu = new DropdownMenu
        {
            Target = this,
            AttachTriggerEvents = false,
            Placement = PopoverPlacement.BottomStart,
            AnchorRect = new Rectangle(LocalContentBox().X + (int)slot.X, 0, (int)MathF.Ceiling(slot.Width), Height),
            HwndFreeOpenForTest = HwndFreeMenusForTest,
        };
        for (int i = 0; i < _items.Count; i++)
        {
            if (shown.Contains(i))
                continue;
            var item = _items[i];
            menu.AddItem(item.Label, item.Icon, () => ItemClicked?.Invoke(item));
        }
        _overflowMenu = menu;
        menu.IsOpen = true;
    }

    private int[] ClickableSlots(List<Slot> slots) =>
        Enumerable.Range(0, slots.Count).Where(i => IsClickable(slots[i])).ToArray();

    /// <summary>
    /// The slot showing the focused item; an item collapsed out of view falls to the ellipsis that lists it,
    /// and a focus with no slot falls to the last clickable one. -1 when nothing is focused.
    /// </summary>
    private int FocusSlot(List<Slot> slots)
    {
        if (_focusItem == NoFocus)
            return -1;
        int at = slots.FindIndex(s => s.ItemIndex == _focusItem);
        if (at < 0 && _focusItem >= 0)
            at = slots.FindIndex(s => s.ItemIndex < 0);
        if (at >= 0 && IsClickable(slots[at]))
            return at;
        var clickable = ClickableSlots(slots);
        return clickable.Length == 0 ? -1 : clickable[^1];
    }

    private void FocusSlotAt(List<Slot> slots, int slotIndex)
    {
        _focusItem = slots[slotIndex].ItemIndex;
        Invalidate();
    }

    /// <inheritdoc />
    protected internal override void OnGotFocus()
    {
        var slots = CurrentSlots();
        var clickable = ClickableSlots(slots);
        _focusItem = clickable.Length == 0 ? NoFocus : slots[clickable[^1]].ItemIndex;
        Invalidate();
        base.OnGotFocus();
    }

    /// <inheritdoc />
    protected internal override bool OnKeyDown(int keyCode)
    {
        var slots = CurrentSlots();
        var clickable = ClickableSlots(slots);
        if (clickable.Length == 0)
            return base.OnKeyDown(keyCode);
        int focus = FocusSlot(slots);
        int at = Math.Max(0, Array.IndexOf(clickable, focus));
        switch (keyCode)
        {
            case VirtualKeys.Left:
                FocusSlotAt(slots, clickable[Math.Max(0, at - 1)]);
                return true;
            case VirtualKeys.Right:
                FocusSlotAt(slots, clickable[Math.Min(clickable.Length - 1, at + 1)]);
                return true;
            case VirtualKeys.Home:
                FocusSlotAt(slots, clickable[0]);
                return true;
            case VirtualKeys.End:
                FocusSlotAt(slots, clickable[^1]);
                return true;
            case VirtualKeys.Return:
            case VirtualKeys.Space:
                Activate(focus);
                return true;
        }
        return base.OnKeyDown(keyCode);
    }

    /// <inheritdoc />
    protected override void OnDisposing()
    {
        _overflowMenu?.Dispose();
        _overflowMenu = null;
        base.OnDisposing();
    }

    /// <inheritdoc />
    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int hover = SlotAt(x);
        if (hover == _hoverSlot)
            return;
        _hoverSlot = hover;
        Invalidate();
    }

    /// <inheritdoc />
    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        _hoverSlot = -1;
        Invalidate();
    }

    /// <inheritdoc />
    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left)
            _pressSlot = SlotAt(x);
    }

    /// <inheritdoc />
    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left)
            return;
        int slot = SlotAt(x);
        int pressed = _pressSlot;
        _pressSlot = -1;
        if (slot == pressed)
            Activate(slot);
    }

    private int SlotAt(int x)
    {
        var slots = CurrentSlots();
        int localX = x - LocalContentBox().X;
        for (int i = 0; i < slots.Count; i++)
        {
            if (localX >= slots[i].X && localX < slots[i].X + slots[i].Width)
                return i;
        }
        return -1;
    }

    /// <summary>Test switch: this breadcrumb's overflow menus open without a popup window.</summary>
    internal bool HwndFreeMenusForTest { get; set; }

    internal IReadOnlyList<Slot> SlotsForTest(int width) => ComputeSlots(width);

    internal void ActivateSlotForTest(int slotIndex)
    {
        HwndFreeMenusForTest = true;
        Activate(slotIndex);
    }

    internal int FocusedSlotForTest => FocusSlot(CurrentSlots());

    internal DropdownMenu? OverflowMenuForTest => _overflowMenu;
}
