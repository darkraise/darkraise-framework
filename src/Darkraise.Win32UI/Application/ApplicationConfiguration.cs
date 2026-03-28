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

    /// <summary>
    /// Controls how the UI is rendered. Default is <see cref="RendererType.Legacy"/> (HWND-per-control).
    /// </summary>
    public RendererType Renderer { get; set; } = RendererType.Legacy;

    /// <summary>
    /// The active renderer type for the current application instance.
    /// Set during <see cref="DarkraiseApplication.Run"/> and read by Window to decide rendering mode.
    /// </summary>
    internal static RendererType CurrentRendererType { get; set; }
}
