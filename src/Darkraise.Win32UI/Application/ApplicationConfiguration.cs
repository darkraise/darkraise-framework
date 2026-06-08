namespace Darkraise.Win32UI.Application;

using System.Reflection;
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

    /// <summary>Initial window border thickness axis (1–4 px).</summary>
    public int WindowBorderSize { get; set; } = 1;

    /// <summary>Initial window border intensity axis (1–4 → 0/25/50/75% accent tint).</summary>
    public int WindowBorderIntensity { get; set; } = 2;

    /// <summary>Initial accent-title-bar axis — paints the caption strip in the accent color.</summary>
    public bool AccentTitleBar { get; set; }

    public bool SingleInstance { get; set; } = true;
    public Assembly[] Assemblies { get; set; } = [];
}
