using System.ComponentModel;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// A built tool rail: its root panel, one slot per tool group, and what keeps them in step.
/// </summary>
/// <param name="Root">The panel that holds every slot.</param>
/// <param name="Slots">Each group's slot control, by group key.</param>
/// <param name="Subscription">Keeps the slots in step with the tool selection until it is disposed.</param>
/// <param name="Tooltips">
/// Each slot's tooltip, by group key. Held here rather than discarded at construction because the
/// text has to be retargeted when a group's selected variant changes — and because a tooltip that
/// nothing references is a tooltip nothing can assert on.
/// </param>
/// <param name="QuickMaskButton">
/// FR-SEL-08's toggle, or null when the rail was built without one. Not a slot: Quick Mask is a mode of
/// the document, so pressing it leaves the selected tool alone (v0.34 D95).
/// </param>
public sealed record ToolRail(
    Panel Root,
    IReadOnlyDictionary<string, Control> Slots,
    IDisposable Subscription,
    IReadOnlyDictionary<string, Tooltip> Tooltips,
    Control? QuickMaskButton = null
)
{
    /// <summary>The hairlines between the rail's groups of tools, in rail order.</summary>
    public IReadOnlyList<Control> Separators { get; init; } = [];

    /// <summary>The colour chips, swap and reset, and Quick Mask at the rail's foot; null when it has none of them.</summary>
    public Control? Foot { get; init; }

    /// <summary>True shows the Develop rail: Crop, Hand and Zoom only, with no foot.</summary>
    public Action<bool> SetDevelopView { get; init; } = static _ => { };
}

/// <summary>What the rail's foot works with.</summary>
/// <param name="Colors">The colours the chips show. Null leaves the chips, swap and reset out.</param>
/// <param name="Invoke">Runs a command: swap, reset, and Develop's crop mode from the Crop slot in the Develop rail.</param>
/// <param name="OpenColorPicker">Opens the colour picker on a well. Null leaves the chips display only.</param>
public sealed record ToolRailOptions(
    ToolColorState? Colors = null,
    Action<CommandId>? Invoke = null,
    Action<ColorWell>? OpenColorPicker = null
);

public static class ToolRailView
{
    /// <summary>The square tool slot, in DIPs: <see cref="EditorMetrics.ToolSlot"/>, kept public for hosts.</summary>
    public const int SlotSizePx = EditorMetrics.ToolSlot; // metrics-exempt: public alias read by hosts

    /// <summary>The rail's width, in DIPs: <see cref="EditorMetrics.RailWidth"/>, kept public for hosts (darkfoto).</summary>
    public const int RailWidthPx = EditorMetrics.RailWidth; // metrics-exempt: public alias read by hosts

    /// <summary>How long a press on a slot with variants is held before its flyout opens.</summary>
    internal const float LongPressMs = 400f;

    private const string CropKey = "C";

    private static readonly string[] DevelopKeys = [CropKey, "H", "Z"];

    public static IconKind IconFor(ToolId id) =>
        id switch
        {
            ToolId.Move => IconKind.Move,
            ToolId.MarqueeRect => IconKind.SquareDashed,
            ToolId.MarqueeRoundedRect => IconKind.SquircleDashed,
            ToolId.MarqueeEllipse => IconKind.Circle,
            ToolId.Lasso => IconKind.Lasso,
            ToolId.PolygonLasso => IconKind.Spline,
            ToolId.Wand => IconKind.Wand,
            ToolId.Crop => IconKind.Crop,
            ToolId.Brush => IconKind.Brush,
            ToolId.Pencil => IconKind.Pencil,
            ToolId.Eraser => IconKind.Eraser,
            ToolId.Clone => IconKind.Stamp,
            ToolId.SpotHeal => IconKind.Bandage,
            ToolId.HealingBrush => IconKind.Pill,
            ToolId.Type => IconKind.Type,
            ToolId.Gradient => IconKind.Blend,
            ToolId.PaintBucket => IconKind.PaintBucket,
            ToolId.Eyedropper => IconKind.Pipette,
            ToolId.Shapes => IconKind.Shapes,
            ToolId.Hand => IconKind.Hand,
            ToolId.Zoom => IconKind.ZoomIn,
            ToolId.Slice => IconKind.Slice,
            _ => IconKind.Square,
        };

    public static string ToolNameFor(ToolId id) =>
        id switch
        {
            ToolId.Move => "Move",
            ToolId.MarqueeRect => "Rectangular Marquee",
            ToolId.MarqueeRoundedRect => "Rounded Rectangle Marquee",
            ToolId.MarqueeEllipse => "Elliptical Marquee",
            ToolId.Lasso => "Lasso",
            ToolId.PolygonLasso => "Polygon Lasso",
            ToolId.Wand => "Magic Wand",
            ToolId.Crop => "Crop",
            ToolId.Brush => "Brush",
            ToolId.Pencil => "Pencil",
            ToolId.Eraser => "Eraser",
            ToolId.Clone => "Clone Stamp",
            ToolId.SpotHeal => "Spot Healing",
            ToolId.HealingBrush => "Healing Brush",
            ToolId.Type => "Type",
            ToolId.Gradient => "Gradient",
            ToolId.PaintBucket => "Paint Bucket",
            ToolId.Eyedropper => "Eyedropper",
            ToolId.Shapes => "Shapes",
            ToolId.Hand => "Hand",
            ToolId.Zoom => "Zoom",
            ToolId.Slice => "Slice",
            _ => id.ToString(),
        };

    /// <summary>
    /// The rail's group a slot belongs to: move | selection | crop | painting | retouching | type and shapes |
    /// sampling and navigation. Keyed by the group's chord letter, which <see cref="ToolManager"/> fixes per group.
    /// </summary>
    internal static int SectionOf(string groupKey) =>
        groupKey switch
        {
            "V" => 0,
            "M" or "L" or "W" => 1,
            "C" or "K" => 2,
            "B" or "E" or "G" => 3,
            "J" or "S" => 4,
            "T" or "U" => 5,
            _ => 6,
        };

    /// <summary>The imaging glyph a tool paints in place of its Lucide icon, or null for a tool that has none.</summary>
    internal static CustomIconPainter? GlyphFor(ToolId id) =>
        id switch
        {
            ToolId.Clone => EditorGlyphs.CloneStamp,
            ToolId.SpotHeal or ToolId.HealingBrush => EditorGlyphs.Healing,
            _ => null,
        };

    public static ToolRail Build(ToolManager tools, QuickMaskToggle? quickMask = null, ToolRailOptions? options = null) =>
        Build(tools, quickMask, OpenFlyout, options);

    /// <summary>
    /// <paramref name="openFlyout"/> shows a variant flyout. The public overload opens the popover's window; a test
    /// records the popover instead, because no test may create a popup window.
    /// </summary>
    internal static ToolRail Build(
        ToolManager tools,
        QuickMaskToggle? quickMask,
        Action<Popover> openFlyout,
        ToolRailOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(openFlyout);

        var column = new RailColumn();
        var root = new RailRoot(column) { Width = RailWidthPx };
        var slots = new Dictionary<string, Control>();
        var buttons = new Dictionary<string, RailButton>();
        var tooltips = new Dictionary<string, Tooltip>();
        // Which tool each slot's tooltip names, so a variant change rebuilds it once rather than on every refresh.
        var named = new Dictionary<string, ToolId>();
        var separators = new List<Control>();
        bool developing = false;
        StackPanel? foot = null;
        ColorChips? chips = null;

        var flyout = new Popover { AttachTriggerEvents = false, Placement = PopoverPlacement.RightStart };

        void ShowFlyout(ToolGroup group, RailButton slot)
        {
            // Read at each opening, so a density change since the rail was built is followed.
            flyout.ContentInsets = new Padding(ThemeManager.Current.SpacingXs);
            var list = new StackPanel { Gap = StackGap.None };
            foreach (var variant in group.Variants)
            {
                var row = new VariantRow(variant, group.Key, variant == tools.CurrentInGroup(group.Key));
                row.Click += () =>
                {
                    flyout.IsOpen = false;
                    tools.Select(variant);
                };
                list.Add(row);
            }
            flyout.Target = slot;
            flyout.Content = list;
            openFlyout(flyout);
        }

        void ActivateSlot(string key)
        {
            if (developing && key == CropKey && options?.Invoke is { } invoke)
                invoke(CommandId.ToggleDevelopCrop);
            else
                tools.SelectGroup(key);
        }

        int? previousSection = null;
        foreach (var group in tools.Rail)
        {
            int section = SectionOf(group.Key);
            if (previousSection is { } previous && previous != section)
            {
                var separator = new RailSeparator();
                column.Add(separator);
                separators.Add(separator);
            }
            previousSection = section;

            var (button, tooltip) = BuildSlot(group, ActivateSlot);
            if (group.Variants.Length > 1)
                button.FlyoutRequested += () => ShowFlyout(group, button);
            column.Add(button);
            slots[group.Key] = button;
            buttons[group.Key] = button;
            tooltips[group.Key] = tooltip;
            named[group.Key] = group.Primary;
        }

        var footColumn = new StackPanel { Gap = StackGap.Xs, Align = StackAlign.Center };

        Button FootButton(IconKind icon, string tip, CommandId command, string key)
        {
            var button = new Button
            {
                Icon = icon,
                Variant = ButtonVariant.Ghost,
                Width = EditorMetrics.SmallIconButton,
                Height = EditorMetrics.SmallIconButton,
                IconSize = EditorMetrics.SmallGlyph,
                Command = new RelayCommand(() => options?.Invoke?.Invoke(command)),
            };
            tooltips[key] = new Tooltip { Target = button, Text = tip };
            return button;
        }

        if (options?.Colors is { } colors)
        {
            chips = new ColorChips(colors, options.OpenColorPicker);
            footColumn.Add(chips);
            var pair = new Inline { Gap = StackGap.None };
            pair.Add(FootButton(IconKind.ArrowLeftRight, "Swap colors (X)", CommandId.SwapColors, "X"));
            pair.Add(FootButton(IconKind.RotateCcw, "Default colors (D)", CommandId.ResetColors, "D"));
            footColumn.Add(pair);
        }

        RailButton? quickMaskButton = null;
        if (quickMask is not null)
        {
            quickMaskButton = new RailButton { Icon = IconKind.Square, CustomIcon = EditorGlyphs.QuickMask };
            tooltips["Q"] = EditorTooltips.Command(quickMaskButton, CommandId.ToolQuickMask, "Quick Mask");
            quickMaskButton.Click += () => _ = quickMask.ToggleAsync();
            footColumn.Add(quickMaskButton);
        }

        if (footColumn.Children.Count > 0)
        {
            // The scrolling tools end flush against the foot, so a tool cut off there would read as sliding
            // under the chips; the hairline marks the edge as the end of a scrolling region.
            footColumn.Insert(0, new RailSeparator());
            foot = footColumn;
            root.SetFoot(footColumn);
        }

        void RefreshQuickMask()
        {
            if (quickMaskButton is not null && quickMask is not null)
                quickMaskButton.IsHighlighted = quickMask.IsOn;
        }

        RefreshQuickMask();
        void OnQuickMaskChanged(object? sender, EventArgs e) => RefreshQuickMask();
        if (quickMask is not null)
            quickMask.Changed += OnQuickMaskChanged;

        // Icon and tooltip follow the SELECTED VARIANT, not the group's primary. Through v0.5 both were
        // built once from group.Primary and never updated, so choosing the elliptical marquee moved the
        // highlight while the slot went on showing a rectangle and saying "Rectangular Marquee". That
        // shipped knowingly, because the only two groups with variants were inert placeholders; v0.6
        // makes them real, which makes it a defect a person can see.
        void RefreshHighlight()
        {
            RailButton? active = null;
            foreach (var group in tools.Rail)
            {
                var current = tools.CurrentInGroup(group.Key);
                var button = buttons[group.Key];
                button.IsHighlighted = group.Variants.Contains(tools.Active.Id);
                if (button.IsHighlighted)
                    active = button;
                button.Icon = IconFor(current);
                button.CustomIcon = GlyphFor(current);
                // A rich tooltip's content is built once, so naming another variant means building another.
                if (named[group.Key] != current)
                {
                    named[group.Key] = current;
                    tooltips[group.Key] = EditorTooltips.Tool(button, current, group.Key);
                }
            }
            column.ActiveSlot = active;
            if (active is not null)
                root.Reveal(active);
        }

        RefreshHighlight();

        // Develop's rail hides every tool but Crop, Hand and Zoom, so a hidden tool must not stay active behind it: its
        // press would still edit the layers Develop hides, and the hint row would still describe it. Hand stands in
        // for it until the Edit view returns, whether it was active on entry or a host selected it during Develop.
        ToolId? editTool = null;

        bool HiddenInDevelop(ToolId id) =>
            tools.Rail.FirstOrDefault(g => g.Variants.Contains(id)) is { } group && !DevelopKeys.Contains(group.Key);

        void OnActiveChanged(object? sender, EventArgs e)
        {
            if (developing && HiddenInDevelop(tools.Active.Id) && tools.Rail.FirstOrDefault(g => g.Key == "H") is { } hand)
            {
                editTool = tools.Active.Id;
                tools.Select(hand.Primary);
                return;
            }
            RefreshHighlight();
        }
        tools.ActiveChanged += OnActiveChanged;

        // A hairline shows only between two visible slots, and only the one nearest the later slot, so hiding
        // whole groups never leaves a doubled or dangling line.
        void SwapForDevelopView(bool value)
        {
            if (value)
            {
                var activeGroup = tools.Rail.FirstOrDefault(g => g.Variants.Contains(tools.Active.Id));
                if (activeGroup is null || DevelopKeys.Contains(activeGroup.Key))
                    return;
                if (tools.Rail.FirstOrDefault(g => g.Key == "H") is not { } hand)
                    return;
                editTool = tools.Active.Id;
                tools.Select(hand.Primary);
            }
            else if (editTool is { } restore)
            {
                editTool = null;
                tools.Select(restore);
            }
        }

        void ApplyDevelopView(bool value)
        {
            if (developing == value)
                return;
            developing = value;
            SwapForDevelopView(value);
            foreach (var group in tools.Rail)
                slots[group.Key].Visible = !value || DevelopKeys.Contains(group.Key);

            Control? pending = null;
            bool seenSlot = false;
            foreach (var child in column.Children)
            {
                if (separators.Contains(child))
                {
                    child.Visible = false;
                    if (seenSlot)
                        pending = child;
                    continue;
                }
                if (!child.Visible)
                    continue;
                if (pending is not null)
                {
                    pending.Visible = true;
                    pending = null;
                }
                seenSlot = true;
            }

            if (foot is not null)
                foot.Visible = !value;
        }

        return new ToolRail(
            root,
            slots,
            new Subscription(() =>
            {
                tools.ActiveChanged -= OnActiveChanged;
                if (quickMask is not null)
                    quickMask.Changed -= OnQuickMaskChanged;
                chips?.Detach();
                flyout.Dispose();
            }),
            tooltips,
            quickMaskButton
        )
        {
            Separators = separators,
            Foot = foot,
            SetDevelopView = ApplyDevelopView,
        };
    }

    private static void OpenFlyout(Popover flyout) => flyout.IsOpen = true;

    /// <summary>
    /// The tooltip is RETURNED rather than discarded into a <c>_ =</c>: <see cref="Build(ToolManager, QuickMaskToggle?, ToolRailOptions?)"/>
    /// has to keep it to retarget its text when the group's selected variant changes.
    /// </summary>
    private static (RailButton Button, Tooltip Tooltip) BuildSlot(ToolGroup group, Action<string> activate)
    {
        var button = new RailButton
        {
            Icon = IconFor(group.Primary),
            CustomIcon = GlyphFor(group.Primary),
            HasVariants = group.Variants.Length > 1,
        };
        var tooltip = EditorTooltips.Tool(button, group.Primary, group.Key);
        button.Click += () => activate(group.Key);
        return (button, tooltip);
    }

    /// <summary>A right triangle of single-pixel rows in the box's bottom-right corner, so it lands on whole pixels.</summary>
    private static void PaintVariantMark(IDrawingContext ctx, Rectangle box, Color color)
    {
        int size = EditorMetrics.VariantMark;
        int right = box.X + box.Width - EditorMetrics.VariantMarkInset;
        int top = box.Y + box.Height - EditorMetrics.VariantMarkInset - size;
        for (int row = 0; row < size; row++)
            ctx.FillRectangle(right - (row + 1), top + row, row + 1, 1, color);
    }

    internal static void ActivateSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).ActivateForTest();

    internal static bool IsHighlightedForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).IsHighlighted;

    internal static IconKind? IconOfSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).Icon;

    internal static void ActivateQuickMaskForTest(ToolRail rail) => ((RailButton)rail.QuickMaskButton!).ActivateForTest();

    internal static bool IsQuickMaskHighlightedForTest(ToolRail rail) => ((RailButton)rail.QuickMaskButton!).IsHighlighted;

    internal static IReadOnlyList<Control> ColumnForTest(ToolRail rail) => ((RailRoot)rail.Root).Column.Children;

    internal static BoxStyle SlotStyleForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).StyleForTest();

    internal static void PaintSlotForegroundForTest(ToolRail rail, string key, IDrawingContext ctx) =>
        ((RailButton)rail.Slots[key]).PaintForegroundForTest(ctx);

    internal static void PaintRootForegroundForTest(ToolRail rail, IDrawingContext ctx) =>
        ((RailRoot)rail.Root).PaintForegroundForTest(ctx);

    internal static void PaintColumnForegroundForTest(ToolRail rail, IDrawingContext ctx) =>
        ((RailRoot)rail.Root).Column.PaintForegroundForTest(ctx);

    internal static void PaintSeparatorForTest(Control separator, IDrawingContext ctx) =>
        ((RailSeparator)separator).PaintForTest(ctx);

    internal static void RightClickSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).RightClickForTest();

    internal static void RightReleaseSlotOutsideForTest(ToolRail rail, string key) =>
        ((RailButton)rail.Slots[key]).RightReleaseOutsideForTest();

    internal static void PressSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).PressForTest();

    internal static void AdvancePressClockForTest(ToolRail rail, string key, float deltaMs) =>
        ((RailButton)rail.Slots[key]).AdvancePressClockForTest(deltaMs);

    internal static void ReleaseSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).ReleaseForTest();

    internal static void ReleaseSlotOutsideForTest(ToolRail rail, string key) =>
        ((RailButton)rail.Slots[key]).ReleaseOutsideForTest();

    internal static IReadOnlyList<(ToolId Tool, string Name, string Chord)> FlyoutRowsForTest(Popover flyout) =>
        [.. ((Panel)flyout.Content!).Children.OfType<VariantRow>().Select(r => (r.Tool, r.ToolName, r.Chord))];

    internal static IReadOnlyList<ToolId> FlyoutCurrentRowsForTest(Popover flyout) =>
        [.. ((Panel)flyout.Content!).Children.OfType<VariantRow>().Where(r => r.IsCurrent).Select(r => r.Tool)];

    internal static CustomIconPainter? FlyoutGlyphForTest(Popover flyout, ToolId tool) =>
        ((Panel)flyout.Content!).Children.OfType<VariantRow>().Single(r => r.Tool == tool).Glyph;

    internal static (int GlyphToName, int NameToChord, int Small, int Large) FlyoutRowGapsForTest(Popover flyout, ToolId tool) =>
        ((Panel)flyout.Content!).Children.OfType<VariantRow>().Single(r => r.Tool == tool).GapsForTest();

    internal static void PickFlyoutRowForTest(Popover flyout, ToolId tool) =>
        ((Panel)flyout.Content!).Children.OfType<VariantRow>().Single(r => r.Tool == tool).ActivateForTest();

    internal static void PaintChipsForTest(ToolRail rail, IDrawingContext ctx) => ChipsOf(rail).PaintForTest(ctx);

    internal static void ClickChipForTest(ToolRail rail, int x, int y) => ChipsOf(rail).ClickForTest(x, y);

    private static ColorChips ChipsOf(ToolRail rail) => ((Panel)rail.Foot!).Children.OfType<ColorChips>().Single();

    /// <summary>The scroll offset that brings a slot spanning <paramref name="top"/> to <paramref name="bottom"/>
    /// fully into a view of <paramref name="viewHeight"/> scrolled to <paramref name="scrollY"/>, moving it as
    /// little as possible.</summary>
    internal static int RevealOffset(int top, int bottom, int scrollY, int viewHeight)
    {
        if (top < scrollY)
            return top;
        if (bottom > scrollY + viewHeight)
            return bottom - viewHeight;
        return scrollY;
    }

    private sealed class RailRoot : DockPanel
    {
        private readonly ScrollViewer _scroller;

        public RailRoot(RailColumn column)
        {
            Column = column;
            LastChildFill = true;
            // A rail taller than its host scrolls instead of painting its last tools over the foot and the hint
            // row below the editor. The bar overlays the column so the slots stay centred when it appears.
            _scroller = new ScrollViewer { ReserveScrollbarSpace = false };
            _scroller.Add(column);
            _scroller.ScrollChanged += Invalidate;
            Add(_scroller);
        }

        // The head's counterpart of the foot's hairline, painted rather than laid out so that scrolling never
        // resizes the region it scrolls: a tool cut off at the top then reads as scrolled past, not clipped.
        protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
        {
            base.OnPaintForeground(ctx, contentArea);
            if (_scroller.ScrollY <= 0)
                return;
            ctx.FillRectangle(
                contentArea.X + (Width - EditorMetrics.RailSeparator) / 2f,
                contentArea.Y + _scroller.Y,
                EditorMetrics.RailSeparator,
                1,
                Tokens.BorderSubtle
            );
        }

        internal void PaintForegroundForTest(IDrawingContext ctx) => OnPaintForeground(ctx, new Rectangle(0, 0, Width, Height));

        public RailColumn Column { get; }

        public void Reveal(Control slot) =>
            _scroller.ScrollTo(RevealOffset(slot.Y, slot.Y + slot.Height, _scroller.ScrollY, _scroller.Height));

        public void SetFoot(Control foot)
        {
            Insert(0, foot);
            SetDock(foot, DockPosition.Bottom);
        }
    }

    /// <summary>The slots, top to bottom. It paints the active slot's accent bar, which sits at the rail's own
    /// left edge rather than inside the slot.</summary>
    private sealed class RailColumn : StackPanel
    {
        private RailButton? _activeSlot;

        public RailColumn()
        {
            Gap = StackGap.Xs;
            Align = StackAlign.Center;
        }

        public RailButton? ActiveSlot
        {
            get => _activeSlot;
            set
            {
                if (ReferenceEquals(_activeSlot, value))
                    return;
                _activeSlot = value;
                Invalidate();
            }
        }

        protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
        {
            base.OnPaintForeground(ctx, contentArea);
            if (_activeSlot is not { Visible: true } slot)
                return;
            float y = contentArea.Y + slot.Y + (slot.Height - EditorMetrics.RailAccentBarLength) / 2f;
            ctx.FillRectangle(
                contentArea.X,
                y,
                EditorMetrics.RailAccentBarWidth,
                EditorMetrics.RailAccentBarLength,
                Tokens.Primary.Base
            );
        }

        internal void PaintForegroundForTest(IDrawingContext ctx) => OnPaintForeground(ctx, new Rectangle(0, 0, Width, Height));
    }

    private sealed class RailSeparator : Control
    {
        public override Size MeasureOverride(Size available) => new(EditorMetrics.RailSeparator, 1);

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            ctx.FillRectangle(contentArea.X, contentArea.Y, EditorMetrics.RailSeparator, 1, Tokens.BorderSubtle);

        internal void PaintForTest(IDrawingContext ctx) =>
            OnPaintContent(ctx, new Rectangle(0, 0, EditorMetrics.RailSeparator, 1));
    }

    /// <summary>
    /// The foreground chip over the background chip, offset so the background shows at the bottom right. A press
    /// on either opens the picker on that well when there is a picker; without one the chips only show the colours.
    /// </summary>
    private sealed class ColorChips : Control
    {
        private readonly ToolColorState _colors;
        private readonly Action<ColorWell>? _openPicker;
        private ColorWell? _pressedWell;

        public ColorChips(ToolColorState colors, Action<ColorWell>? openPicker)
        {
            _colors = colors;
            _openPicker = openPicker;
            Width = EditorMetrics.IconButton;
            Height = EditorMetrics.IconButton;
            Cursor = openPicker is null ? CursorType.Arrow : CursorType.Hand;
            colors.PropertyChanged += OnColorsChanged;
        }

        private static int Offset => EditorMetrics.IconButton - EditorMetrics.ChipSize;

        public void Detach() => _colors.PropertyChanged -= OnColorsChanged;

        private void OnColorsChanged(object? sender, PropertyChangedEventArgs e) => Invalidate();

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            PaintChip(ctx, contentArea.X + Offset, contentArea.Y + Offset, _colors.Background);
            PaintChip(ctx, contentArea.X, contentArea.Y, _colors.Foreground);
        }

        private static void PaintChip(IDrawingContext ctx, int x, int y, ColorRgba color)
        {
            int size = EditorMetrics.ChipSize;
            ctx.FillRectangle(x, y, size, size, new Color(color.R, color.G, color.B, color.A));
            ctx.DrawRectangle(x + 0.5f, y + 0.5f, size - 1, size - 1, Tokens.Foreground, 1f);
            ctx.DrawRectangle(x + 1.5f, y + 1.5f, size - 3, size - 3, Tokens.SurfaceBase, 1f);
        }

        private static ColorWell? WellAt(int x, int y)
        {
            int size = EditorMetrics.ChipSize;
            if (x >= 0 && y >= 0 && x < size && y < size)
                return ColorWell.Foreground;
            if (x >= Offset && y >= Offset && x < Offset + size && y < Offset + size)
                return ColorWell.Background;
            return null;
        }

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            _pressedWell = button == MouseButton.Left ? WellAt(x, y) : null;
        }

        protected override void OnClick()
        {
            base.OnClick();
            if (_pressedWell is { } well)
                _openPicker?.Invoke(well);
            _pressedWell = null;
        }

        internal void PaintForTest(IDrawingContext ctx) => OnPaintContent(ctx, new Rectangle(0, 0, Width, Height));

        internal void ClickForTest(int x, int y)
        {
            OnMouseDown(MouseButton.Left, x, y);
            OnClick();
        }
    }

    // Re-implements IFrameTickable, which hides Button's busy-spinner tick: a rail slot is never busy, and the
    // tick is what times the long press.
    private sealed class RailButton : Button, IFrameTickable
    {
        private bool _isHighlighted;
        private bool _hasVariants;
        private bool _pressArmed;
        private float _pressMs;
        private bool _suppressClick;

        public RailButton()
        {
            Variant = ButtonVariant.Ghost;
            Width = EditorMetrics.ToolSlot;
            Height = EditorMetrics.ToolSlot;
        }

        /// <summary>A right-click, or a left press held for <see cref="LongPressMs"/>, on a slot with variants.</summary>
        public event Action? FlyoutRequested;

        public bool IsHighlighted
        {
            get => _isHighlighted;
            set
            {
                if (_isHighlighted == value)
                    return;
                _isHighlighted = value;
                IconColor = value ? Tokens.Foreground : null;
                InvalidateBoxStyle(animate: false);
            }
        }

        public bool HasVariants
        {
            get => _hasVariants;
            set
            {
                if (_hasVariants == value)
                    return;
                _hasVariants = value;
                Invalidate();
            }
        }

        protected override BoxStyle ComputeBoxStyle()
        {
            var style = base.ComputeBoxStyle();
            return _isHighlighted ? style with { Background = Tokens.Surface3 } : style;
        }

        protected override void OnThemeChanged()
        {
            base.OnThemeChanged();
            if (_isHighlighted)
                IconColor = Tokens.Foreground;
        }

        protected override void OnPaintForeground(IDrawingContext ctx, Rectangle contentArea)
        {
            base.OnPaintForeground(ctx, contentArea);
            if (_hasVariants)
                PaintVariantMark(ctx, contentArea, Tokens.ForegroundSubtle);
        }

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            base.OnMouseDown(button, x, y);
            _suppressClick = false;
            if (button != MouseButton.Left || !_hasVariants)
                return;
            _pressArmed = true;
            _pressMs = 0f;
            StartFrameTicks();
        }

        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            DisarmLongPress();
            // A release off the slot delivers no click to consume the long press's latch, which would then eat the
            // slot's next Enter or Space.
            if (button == MouseButton.Left && ReleaseLandedOutside)
                _suppressClick = false;
            if (button == MouseButton.Right && _hasVariants && !ReleaseLandedOutside)
                FlyoutRequested?.Invoke();
        }

        protected override void OnMouseLeave()
        {
            base.OnMouseLeave();
            DisarmLongPress();
        }

        // The release that ends a long press is not a click on the slot: the flyout it opened is the answer.
        protected override void OnClick()
        {
            if (_suppressClick)
            {
                _suppressClick = false;
                return;
            }
            base.OnClick();
        }

        void IFrameTickable.OnFrameTick(float deltaMs)
        {
            if (!_pressArmed)
                return;
            _pressMs += deltaMs;
            if (_pressMs < LongPressMs)
                return;
            DisarmLongPress();
            _suppressClick = true;
            FlyoutRequested?.Invoke();
        }

        private void DisarmLongPress()
        {
            if (!_pressArmed)
                return;
            _pressArmed = false;
            StopFrameTicks();
        }

        internal void ActivateForTest() => OnClick();

        internal BoxStyle StyleForTest() => ComputeBoxStyle();

        internal void PaintForegroundForTest(IDrawingContext ctx) => OnPaintForeground(ctx, new Rectangle(0, 0, Width, Height));

        internal void RightClickForTest() => OnMouseUp(MouseButton.Right, 1, 1);

        internal void RightReleaseOutsideForTest() => MouseUpForTest(MouseButton.Right, 1, 1, landedOutside: true);

        internal void PressForTest() => OnMouseDown(MouseButton.Left, 1, 1);

        internal void ReleaseOutsideForTest() => MouseUpForTest(MouseButton.Left, 1, 1, landedOutside: true);

        internal void AdvancePressClockForTest(float deltaMs) => ((IFrameTickable)this).OnFrameTick(deltaMs);

        internal void ReleaseForTest()
        {
            OnMouseUp(MouseButton.Left, 1, 1);
            OnClick();
        }
    }

    /// <summary>One variant in a slot's flyout: its glyph, its name and its chord. The row takes the click; its
    /// parts are display only.</summary>
    private sealed class VariantRow : Panel
    {
        public VariantRow(ToolId tool, string chord, bool isCurrent)
        {
            Tool = tool;
            IsCurrent = isCurrent;
            ToolName = ToolNameFor(tool);
            Chord = chord;
            var dock = new DockLayout();
            Layout = dock;
            MinHeight = Tokens.CellSm;
            Padding = new Padding(Tokens.SpacingSm, 0);
            Cursor = CursorType.Hand;

            Glyph = GlyphFor(tool);
            Control glyph = Glyph is { } painter
                ? new PainterGlyph(painter)
                : new Icon { Kind = IconFor(tool), IconSize = EditorMetrics.Glyph };
            glyph.IsHitTestVisible = false;
            glyph.Margin = new Margin(0, 0, Tokens.SpacingSm, 0);
            var key = new Label
            {
                Text = chord,
                TextColor = ThemeColor.Muted,
                VAlign = 1,
                IsHitTestVisible = false,
                Margin = new Margin(Tokens.SpacingLg, 0, 0, 0),
            };
            var name = new Label
            {
                Text = ToolName,
                TextColor = isCurrent ? ThemeColor.Primary : ThemeColor.Default,
                VAlign = 1,
                IsHitTestVisible = false,
            };
            Add(glyph);
            dock.SetDockPosition(glyph, DockPosition.Left);
            Add(key);
            dock.SetDockPosition(key, DockPosition.Right);
            Add(name);
            dock.SetDockPosition(name, DockPosition.Fill);
        }

        public ToolId Tool { get; }

        public string ToolName { get; }

        public string Chord { get; }

        public CustomIconPainter? Glyph { get; }

        public bool IsCurrent { get; }

        protected override BoxStyle ComputeBoxStyle() =>
            base.ComputeBoxStyle() with
            {
                Background = IsHovered ? Tokens.HoverStepFor(HostSurface) : null,
                Radius = new CornerRadius(Tokens.RadiusSm),
            };

        internal void ActivateForTest() => OnClick();

        /// <summary>Laid out at its own desired size: the glyph-to-text and text-to-chord gaps, and the two spacings they should be.</summary>
        internal (int GlyphToName, int NameToChord, int Small, int Large) GapsForTest()
        {
            var size = Measure(new Size(2000, 200));
            Layout!.Arrange(Children, new Rectangle(0, 0, size.Width, size.Height), Padding);
            var glyph = Children[0];
            var key = Children[1];
            var name = Children[2];
            int textWidth = name.Measure(new Size(2000, 200)).Width;
            return (name.X - (glyph.X + glyph.Width), key.X - (name.X + textWidth), Tokens.SpacingSm, Tokens.SpacingLg);
        }
    }

    /// <summary>A glyph-sized control that paints an imaging glyph, for a flyout row whose tool has one.</summary>
    private sealed class PainterGlyph : Control
    {
        private readonly CustomIconPainter _painter;

        public PainterGlyph(CustomIconPainter painter)
        {
            _painter = painter;
            Width = EditorMetrics.Glyph;
            Height = EditorMetrics.Glyph;
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) =>
            _painter(ctx, contentArea.X, contentArea.Y, EditorMetrics.Glyph, Tokens.Foreground);
    }

    private sealed class Subscription(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}
