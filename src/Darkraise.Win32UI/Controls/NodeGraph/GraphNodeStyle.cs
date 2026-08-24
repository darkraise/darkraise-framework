namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// How a <c>"shape"</c> node paints. Every colour and metric is nullable and a null resolves to
/// the theme at paint time, so an unstyled shape follows a theme switch and a styled one keeps
/// its author's choice. Setters notify through <see cref="Changed"/>, which <see cref="GraphNode"/>
/// wires to its own restyle notification — nothing repaints on its own in a retained tree.
/// </summary>
public sealed class GraphNodeStyle
{
    internal Action? Changed { get; set; }

    private Color? _fill;

    public Color? Fill
    {
        get => _fill;
        set => Set(ref _fill, value);
    }

    private Color? _stroke;

    public Color? Stroke
    {
        get => _stroke;
        set => Set(ref _stroke, value);
    }

    private float? _strokeWidth;

    /// <summary>Outline thickness in graph units; null resolves to 1.5.</summary>
    public float? StrokeWidth
    {
        get => _strokeWidth;
        set => Set(ref _strokeWidth, value);
    }

    private GraphDash _dash;

    public GraphDash Dash
    {
        get => _dash;
        set => Set(ref _dash, value);
    }

    private DashStyle? _customDash;

    /// <summary>Read only when <see cref="Dash"/> is <see cref="GraphDash.Custom"/>.</summary>
    public DashStyle? CustomDash
    {
        get => _customDash;
        set => Set(ref _customDash, value);
    }

    private float? _cornerRadius;

    /// <summary>Corner radius for the shapes that have corners; null resolves to the theme's medium radius.</summary>
    public float? CornerRadius
    {
        get => _cornerRadius;
        set => Set(ref _cornerRadius, value);
    }

    private Color? _textColor;

    public Color? TextColor
    {
        get => _textColor;
        set => Set(ref _textColor, value);
    }

    private float? _fontSize;

    public float? FontSize
    {
        get => _fontSize;
        set => Set(ref _fontSize, value);
    }

    private LabelPlacement _labelPlacement;

    public LabelPlacement LabelPlacement
    {
        get => _labelPlacement;
        set => Set(ref _labelPlacement, value);
    }

    private void Set<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return;
        field = value;
        Changed?.Invoke();
    }
}
