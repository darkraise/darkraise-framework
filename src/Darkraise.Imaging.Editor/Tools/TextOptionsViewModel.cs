using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The weights the strip offers by name. DirectWrite takes any value in 1..999; these are the named
/// stops of its own scale, which is what a person picks from rather than typing a number.
/// </summary>
public static class FontWeights
{
    public const ushort Light = 300;
    public const ushort Regular = 400;
    public const ushort Medium = 500;
    public const ushort SemiBold = 600;
    public const ushort Bold = 700;

    /// <summary>In the order the picker shows them, lightest first.</summary>
    public static readonly ushort[] Ordered = [Light, Regular, Medium, SemiBold, Bold];

    public static string NameOf(ushort weight) =>
        weight switch
        {
            Light => "Light",
            Regular => "Regular",
            Medium => "Medium",
            SemiBold => "Semibold",
            Bold => "Bold",
            _ => weight.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
}

/// <summary>
/// FR-TXT-02's styling strip, as a view-model. Its eight properties are exactly
/// <see cref="TextStyle"/>'s, so this is a projection of the engine's own style record rather than a
/// second model of text styling — <see cref="ToStyle"/> and <see cref="LoadFrom"/> are the whole of it.
/// </summary>
public sealed class TextOptionsViewModel : ToolOptionsViewModel
{
    public const double MinSizePt = 1.0;
    public const double MaxSizePt = 1638.0; // Photoshop's own ceiling, and well past any real use

    private string _fontFamily = "Segoe UI";
    private double _sizePt = 24;
    private ushort _weight = FontWeights.Regular;
    private FontStyle _style = FontStyle.Normal;
    private ColorRgba _color = new(0, 0, 0, 255);
    private TextAlignment _alignment = TextAlignment.Left;
    private double _lineHeightFactor;
    private double _trackingPerMille;

    public string FontFamily
    {
        get => _fontFamily;
        set => Set(ref _fontFamily, string.IsNullOrWhiteSpace(value) ? _fontFamily : value);
    }

    public double SizePt
    {
        get => _sizePt;
        set => Set(ref _sizePt, Math.Clamp(value, MinSizePt, MaxSizePt));
    }

    public ushort Weight
    {
        get => _weight;
        set => Set(ref _weight, value);
    }

    public FontStyle Style
    {
        get => _style;
        set => Set(ref _style, value);
    }

    public ColorRgba Color
    {
        get => _color;
        set => Set(ref _color, value);
    }

    public TextAlignment Alignment
    {
        get => _alignment;
        set => Set(ref _alignment, value);
    }

    /// <summary>
    /// Zero means automatic — whatever the font's own metrics say — because
    /// <see cref="TextStyle.LineHeightFactor"/> is nullable and a spinner has no null to offer. It is
    /// translated back to null in <see cref="ToStyle"/> rather than passed through: a genuine zero line
    /// height would stack every line on top of the one before it.
    /// </summary>
    public double LineHeightFactor
    {
        get => _lineHeightFactor;
        set => Set(ref _lineHeightFactor, Math.Max(0, value));
    }

    public double TrackingPerMille
    {
        get => _trackingPerMille;
        set => Set(ref _trackingPerMille, value);
    }

    public TextStyle ToStyle() =>
        new()
        {
            FontFamily = _fontFamily,
            Weight = new FontWeight(_weight),
            Style = _style,
            SizePt = _sizePt,
            Color = _color,
            Alignment = _alignment,
            LineHeightFactor = _lineHeightFactor > 0 ? _lineHeightFactor : null,
            TrackingPerMille = _trackingPerMille,
        };

    /// <summary>
    /// Shows an existing layer's styling in the strip. Re-entering a text layer has to display that
    /// layer's own style, not whatever the strip was last left at.
    /// </summary>
    public void LoadFrom(TextStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        FontFamily = style.FontFamily;
        SizePt = style.SizePt;
        Weight = style.Weight.Value;
        Style = style.Style;
        Color = style.Color;
        Alignment = style.Alignment;
        LineHeightFactor = style.LineHeightFactor ?? 0;
        TrackingPerMille = style.TrackingPerMille;
    }

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var saved = settings.Text;
        // Assign through the properties so bindings refresh and clamping applies.
        FontFamily = saved.FontFamily;
        SizePt = saved.SizePt;
        Weight = saved.Weight;
        Style = saved.Style;
        Color = new ColorRgba(saved.ColorR, saved.ColorG, saved.ColorB, saved.ColorA);
        Alignment = saved.Alignment;
        LineHeightFactor = saved.LineHeightFactor;
        TrackingPerMille = saved.TrackingPerMille;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Text = new TextOptions(
                        FontFamily,
                        SizePt,
                        Weight,
                        Style,
                        Color.R,
                        Color.G,
                        Color.B,
                        Color.A,
                        Alignment,
                        LineHeightFactor,
                        TrackingPerMille
                    ),
                },
            }
        );
    }
}
