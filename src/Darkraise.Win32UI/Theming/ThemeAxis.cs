namespace Darkraise.Win32UI.Theming;

/// <summary>
/// Identifies the adjustable theme axes for selective show/hide in
/// <see cref="Darkraise.Win32UI.Controls.ThemeSettings"/>. A flags enum so a
/// visible-set can be expressed as a single bitmask.
/// </summary>
[Flags]
public enum ThemeAxis
{
    None = 0,
    Mode = 1,
    Preset = 2,
    Background = 4,
    Accent = 8,
    Radius = 16,
    WindowBorderIntensity = 32,
    AccentTitleBar = 64,
    Density = 128,
    All = Mode | Preset | Background | Accent | Radius | WindowBorderIntensity | AccentTitleBar | Density,
}
