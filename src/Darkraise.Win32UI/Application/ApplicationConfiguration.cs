namespace Darkraise.Win32UI.Application;

using System.Reflection;
using Darkraise.Win32UI.Theming;

public class ApplicationConfiguration
{
    public string ApplicationName { get; set; } = "Darkraise Application";
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public AccentPreset Accent { get; set; } = AccentPreset.Blue;
    public SurfacePalette Surface { get; set; } = SurfacePalette.Neutral;
    public bool SingleInstance { get; set; } = true;
    public Assembly[] Assemblies { get; set; } = [];
}
