using Darkraise.Imaging.Editor.Tools;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;

namespace Darkraise.Imaging.Editor;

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
);

public static class ToolRailView
{
    // Logical pixels (DIPs), matching every other layout constant in this control tree — not
    // physical device pixels.
    public const int SlotSizePx = EditorMetrics.ToolSlot; // metrics-exempt: public alias of EditorMetrics.ToolSlot read by hosts
    public const int RailWidthPx = EditorMetrics.RailWidth; // metrics-exempt: public alias of EditorMetrics.RailWidth read by hosts

    public static IconKind IconFor(ToolId id) =>
        id switch
        {
            ToolId.Move => IconKind.Move,
            ToolId.MarqueeRect => IconKind.SquareDashed,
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
            _ => IconKind.Square,
        };

    public static string ToolNameFor(ToolId id) =>
        id switch
        {
            ToolId.Move => "Move",
            ToolId.MarqueeRect => "Rectangular Marquee",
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
            _ => id.ToString(),
        };

    public static ToolRail Build(ToolManager tools, QuickMaskToggle? quickMask = null)
    {
        ArgumentNullException.ThrowIfNull(tools);

        var root = new StackPanel { Width = RailWidthPx, Gap = StackGap.Xs };
        var slots = new Dictionary<string, Control>();
        var buttons = new Dictionary<string, RailButton>();
        var tooltips = new Dictionary<string, Tooltip>();

        foreach (var group in tools.Rail)
        {
            var (button, tooltip) = BuildSlot(tools, group);
            root.Add(button);
            slots[group.Key] = button;
            buttons[group.Key] = button;
            tooltips[group.Key] = tooltip;
        }

        RailButton? quickMaskButton = null;
        if (quickMask is not null)
        {
            quickMaskButton = new RailButton
            {
                Icon = IconKind.Square,
                Width = SlotSizePx,
                Height = SlotSizePx,
            };
            tooltips["Q"] = new Tooltip { Target = quickMaskButton, Text = "Quick Mask (Q)" };
            quickMaskButton.Click += () => _ = quickMask.ToggleAsync();
            root.Add(quickMaskButton);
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
            foreach (var group in tools.Rail)
            {
                var current = tools.CurrentInGroup(group.Key);
                buttons[group.Key].IsHighlighted = group.Variants.Contains(tools.Active.Id);
                buttons[group.Key].Icon = IconFor(current);
                tooltips[group.Key].Text = $"{ToolNameFor(current)} ({group.Key})";
            }
        }

        RefreshHighlight();

        void OnActiveChanged(object? sender, EventArgs e) => RefreshHighlight();
        tools.ActiveChanged += OnActiveChanged;

        return new ToolRail(
            root,
            slots,
            new Subscription(() =>
            {
                tools.ActiveChanged -= OnActiveChanged;
                if (quickMask is not null)
                    quickMask.Changed -= OnQuickMaskChanged;
            }),
            tooltips,
            quickMaskButton
        );
    }

    /// <summary>
    /// The tooltip is RETURNED rather than discarded into a <c>_ =</c>: <see cref="Build"/> has to keep
    /// it to retarget its text when the group's selected variant changes.
    /// </summary>
    private static (RailButton Button, Tooltip Tooltip) BuildSlot(ToolManager tools, ToolGroup group)
    {
        var button = new RailButton
        {
            Icon = IconFor(group.Primary),
            Width = SlotSizePx,
            Height = SlotSizePx,
        };
        var tooltip = new Tooltip { Target = button, Text = $"{ToolNameFor(group.Primary)} ({group.Key})" };
        button.Click += () => tools.SelectGroup(group.Key);

        if (group.Variants.Length > 1)
            button.RightClicked += () => ShowVariantMenu(tools, group, button);

        return (button, tooltip);
    }

    private static void ShowVariantMenu(ToolManager tools, ToolGroup group, Control trigger)
    {
        var menu = new ContextMenu();
        foreach (var variant in group.Variants)
            menu.Items.Add(new MenuItem { Text = ToolNameFor(variant), Command = new RelayCommand(() => tools.Select(variant)) });
        menu.ShowAtControl(trigger);
    }

    internal static void ActivateSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).ActivateForTest();

    internal static bool IsHighlightedForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).IsHighlighted;

    internal static IconKind? IconOfSlotForTest(ToolRail rail, string key) => ((RailButton)rail.Slots[key]).Icon;

    internal static void ActivateQuickMaskForTest(ToolRail rail) => ((RailButton)rail.QuickMaskButton!).ActivateForTest();

    internal static bool IsQuickMaskHighlightedForTest(ToolRail rail) => ((RailButton)rail.QuickMaskButton!).IsHighlighted;

    private sealed class RailButton : Button
    {
        public RailButton() => Variant = ButtonVariant.Ghost;

        public event Action? RightClicked;

        private bool _isHighlighted;

        public bool IsHighlighted
        {
            get => _isHighlighted;
            set
            {
                if (_isHighlighted == value)
                    return;
                _isHighlighted = value;
                Variant = value ? ButtonVariant.Primary : ButtonVariant.Ghost;
            }
        }

        internal void ActivateForTest() => OnClick();

        protected override void OnMouseUp(MouseButton button, int x, int y)
        {
            base.OnMouseUp(button, x, y);
            if (button == MouseButton.Right)
                RightClicked?.Invoke();
        }
    }

    private sealed class Subscription(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}
