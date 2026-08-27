namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Right-docked icon-only trigger strip shared by <see cref="TimePicker"/> (16px
/// <see cref="IconKind.Clock"/>) and <see cref="DatePicker"/> (16px <see cref="IconKind.Calendar"/>) —
/// the ONLY pointer path that opens their dropdown/popover (date-time.md: "the clickable strip spans
/// the icon plus SpacingSm on each side"). Mirrors <see cref="NumberInput"/>'s internal stepper split:
/// this control owns only the icon glyph and its own hit zone — the host Panel owns the outer
/// border/background and docks this strip <see cref="Layout.DockPosition.Right"/> of the segment field.
/// </summary>
internal sealed class PickerTriggerStrip : Control
{
    private const int IconSize = 16;

    private readonly IconKind _icon;
    private bool _isOpen;

    public PickerTriggerStrip(IconKind icon)
    {
        _icon = icon;
        Cursor = CursorType.Hand;
        UsesBoxModel = false; // the host Panel owns the border/background
    }

    /// <summary>Drives the rest vs. hover-or-open icon color split (date-time.md: "Trigger icon hover
    /// / open: Foreground"). The host sets this from its own dropdown/popover IsOpen state.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
                return;
            _isOpen = value;
            Invalidate();
        }
    }

    /// <summary>Fires on every left-click in the strip so the host can toggle its dropdown/popover.</summary>
    public event Action? Pressed;

    public override Size MeasureOverride(Size available) =>
        new(HasExplicitWidth ? AuthoredWidth : IconSize + Tokens.SpacingSm * 2, Tokens.ControlHeight);

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        var color =
            !Enabled ? Tokens.ForegroundMuted
            : IsHovered || IsOpen ? Tokens.Foreground
            : Tokens.ForegroundMuted;
        float x = area.X + (area.Width - IconSize) / 2f;
        float y = area.Y + (area.Height - IconSize) / 2f;
        IconPainter.Stroke(ctx, _icon, x, y, IconSize, color);
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        Invalidate();
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && Enabled)
            Pressed?.Invoke();
    }

    /// <summary>Test seam mirroring <c>NumberInputStepper.PaintContentForTest</c> — exercises the
    /// paint pass without a live message loop.</summary>
    internal void PaintContentForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);
}
