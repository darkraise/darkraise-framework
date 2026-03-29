namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Declarative visual properties for a control — equivalent to CSS computed style.
/// Value type to avoid per-frame GC allocation.
/// </summary>
public record struct BoxStyle
{
    public Color? Background { get; init; }
    public Color? BorderColor { get; init; }
    public float BorderWidth { get; init; }
    public CornerRadius Radius { get; init; }
    public ReadOnlyMemory<BoxShadow> Shadows { get; init; }
    public FocusRing? FocusRing { get; init; }
    public bool ClipChildren { get; init; } = true;
    public float Opacity { get; init; } = 1f;

    public BoxStyle() { }
    public static BoxStyle Default => new();
}
