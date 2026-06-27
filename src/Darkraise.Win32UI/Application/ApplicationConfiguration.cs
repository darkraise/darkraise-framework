namespace Darkraise.Win32UI.Application;

using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class ApplicationConfiguration
{
    public string ApplicationName { get; set; } = "Darkraise Application";
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public AccentPreset Accent { get; set; } = AccentPreset.Blue;
    public SurfacePalette Surface { get; set; } = SurfacePalette.Neutral;

    /// <summary>Initial radius axis — controls global corner rounding.</summary>
    public Radius Radius { get; set; } = Radius.Rounded;

    /// <summary>Initial background-style axis — Solid surface or Gradient wash.</summary>
    public BackgroundStyle BackgroundStyle { get; set; } = BackgroundStyle.Solid;

    /// <summary>Initial window border intensity axis (1–4 → 0/33/66/100% accent tint on the DWM edge border).</summary>
    public int WindowBorderIntensity { get; set; } = 2;

    /// <summary>Initial accent-title-bar axis — paints the caption strip in the accent color.</summary>
    public bool AccentTitleBar { get; set; }

    /// <summary>Initial UI density axis — scales spacing, control heights, paddings and font sizes.</summary>
    public Density Density { get; set; } = Density.Comfortable;

    /// <summary>When true, the configured theme persists to (and loads from) a settings file across restarts.</summary>
    public bool PersistTheme { get; set; }

    /// <summary>Optional settings file path. Null = next to the executable (AppContext.BaseDirectory/settings.json).</summary>
    public string? SettingsFilePath { get; set; }

    public bool SingleInstance { get; set; } = true;
    public Assembly[] Assemblies { get; set; } = [];

    /// <summary>App icon used for both the title-bar brand and the native window icon (taskbar/alt-tab).</summary>
    public AppIcon? AppIcon { get; set; }
}
