using System.Text.Json.Serialization;
using Darkraise.Win32UI.Application;

namespace Darkraise.Win32UI.Theming;

/// <summary>
/// The persisted theme state — the eight enum/scalar axes plus the selection tint, the disabled Primary look, the
/// control border contrast and the font family override. Stores <see cref="Mode"/> (not the derived <c>Theme</c>) so a
/// "follow system" choice survives. Custom accent/surface and the surface recipe are deferred (see spec §12).
/// </summary>
public sealed class ThemeState
{
    public ThemeMode Mode { get; set; } = ThemeMode.Dark;

    [JsonConverter(typeof(ThemePresetJsonConverter))]
    public ThemePreset Preset { get; set; } = ThemePreset.Default;
    public AccentPreset Accent { get; set; } = AccentPreset.Default;
    public SurfacePalette Surface { get; set; } = SurfacePalette.Neutral;
    public Radius Radius { get; set; } = Radius.Rounded;
    public BackgroundStyle BackgroundStyle { get; set; } = BackgroundStyle.Solid;
    public int WindowBorderIntensity { get; set; } = 2;
    public bool AccentTitleBar { get; set; }

    /// <summary>UI density axis. Absent in pre-density saves ⇒ deserializes to Comfortable (back-compat).</summary>
    public Density Density { get; set; } = Density.Comfortable;

    /// <summary>UI font family override. Null (the default, and the value in every pre-font save) means
    /// the active preset's family.</summary>
    public string? FontFamily { get; set; }

    /// <summary>The hue of the selected row's fill. Absent in older saves ⇒ deserializes to Accent.</summary>
    public SelectionTint SelectionTint { get; set; } = SelectionTint.Accent;

    /// <summary>How a disabled Primary button looks. Absent in older saves ⇒ deserializes to Dimmed.</summary>
    public DisabledPrimaryLook DisabledPrimaryLook { get; set; } = DisabledPrimaryLook.Dimmed;

    /// <summary>The contrast of the input controls' outlines. Absent in older saves ⇒ deserializes to Standard.</summary>
    public ControlBorderContrast ControlBorderContrast { get; set; } = ControlBorderContrast.Standard;

    /// <summary>Copy the persisted axes from <paramref name="other"/> into this instance (in place).</summary>
    public void CopyFrom(ThemeState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Mode = other.Mode;
        Preset = other.Preset;
        Accent = other.Accent;
        Surface = other.Surface;
        Radius = other.Radius;
        BackgroundStyle = other.BackgroundStyle;
        WindowBorderIntensity = other.WindowBorderIntensity;
        AccentTitleBar = other.AccentTitleBar;
        Density = other.Density;
        FontFamily = other.FontFamily;
        SelectionTint = other.SelectionTint;
        DisabledPrimaryLook = other.DisabledPrimaryLook;
        ControlBorderContrast = other.ControlBorderContrast;
    }

    /// <summary>Project an <see cref="ApplicationConfiguration"/> onto a ThemeState (first run / no saved file).</summary>
    public static ThemeState FromConfiguration(ApplicationConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new ThemeState
        {
            Mode = config.Theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light,
            Preset = config.Preset,
            Accent = config.Accent,
            Surface = config.Surface,
            Radius = config.Radius,
            BackgroundStyle = config.BackgroundStyle,
            WindowBorderIntensity = config.WindowBorderIntensity,
            AccentTitleBar = config.AccentTitleBar,
            Density = config.Density,
            FontFamily = null,
            SelectionTint = config.SelectionTint,
            DisabledPrimaryLook = config.DisabledPrimaryLook,
            ControlBorderContrast = config.ControlBorderContrast,
        };
    }
}
