namespace Darkraise.Win32UI.Application;

using System.Reflection;
using Darkraise.DependencyInjection;
using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

public class ApplicationConfiguration
{
    public string ApplicationName { get; set; } = "Darkraise Application";
    public AppTheme Theme { get; set; } = AppTheme.Dark;
    public AccentPreset Accent { get; set; } = AccentPreset.Default;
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

    /// <summary>Initial selection tint — the hue of the selected row's fill (accent or neutral grey).</summary>
    public SelectionTint SelectionTint { get; set; } = SelectionTint.Accent;

    /// <summary>Initial look of a disabled Primary button — dimmed like every other control, or neutral grey.</summary>
    public DisabledPrimaryLook DisabledPrimaryLook { get; set; } = DisabledPrimaryLook.Dimmed;

    /// <summary>Initial contrast of the input controls' own outlines — the structural border, or 3:1 and more.</summary>
    public ControlBorderContrast ControlBorderContrast { get; set; } = ControlBorderContrast.Standard;

    /// <summary>Initial visual preset. A saved theme, when <see cref="PersistTheme"/> is on, wins over it.</summary>
    public ThemePreset Preset { get; set; } = ThemePreset.Default;

    /// <summary>When true, the configured theme persists to (and loads from) a settings file across restarts.</summary>
    public bool PersistTheme { get; set; }

    /// <summary>When true, Ctrl+= / Ctrl+- / Ctrl+0 (and their Shift and numpad twins) step
    /// <see cref="Core.AppZoom"/> in every window, and the start level is applied before the root window
    /// exists.</summary>
    public bool EnableZoom { get; set; }

    /// <summary>When true together with <see cref="EnableZoom"/>, the zoom level persists to the
    /// <c>"zoom"</c> section of the settings file.</summary>
    public bool PersistZoom { get; set; }

    /// <summary>A zoom level for this run only, applied at startup and never written by the load — how an
    /// app pins a test run to 100% or asks for a zoomed capture. Null starts at the saved level, or 0.</summary>
    public int? StartupZoomLevel { get; set; }

    /// <summary>Optional settings file path, which wins over <see cref="SettingsUserFolderName"/>. Null = the per-user file
    /// when <see cref="SettingsUserFolderName"/> is set, otherwise next to the executable
    /// (AppContext.BaseDirectory/settings.json).</summary>
    public string? SettingsFilePath { get; set; }

    /// <summary>Opts in to a per-user settings file, <c>ApplicationData/&lt;name&gt;/settings.json</c>
    /// (<see cref="Darkraise.Settings.SettingsOptions.UserFolderName"/>): while it does not exist, the settings file
    /// next to the executable is loaded as its starting point and left unchanged. Null keeps the file next to the
    /// executable.</summary>
    public string? SettingsUserFolderName { get; set; }

    /// <summary>When the application exits in response to windows closing.</summary>
    public ShutdownMode ShutdownMode { get; set; } = ShutdownMode.OnLastWindowClose;

    /// <summary>Initial root window width in pixels.</summary>
    public int WindowWidth { get; set; } = 1200;

    /// <summary>Initial root window height in pixels.</summary>
    public int WindowHeight { get; set; } = 800;

    /// <summary>
    /// When true, a second launch of the application exits immediately instead of opening
    /// another instance (enforced with a named cross-process guard keyed on <see cref="ApplicationName"/>).
    /// </summary>
    public bool SingleInstance { get; set; }

    /// <summary>
    /// With <see cref="SingleInstance"/>, a second launch hands its command-line arguments to the running copy
    /// and exits: the running copy brings its window to the front and receives them through
    /// <c>DarkraiseApplication.OnArgumentsForwarded</c>. A second launch with no arguments only brings the window
    /// forward. Arguments travel exactly as given: a host that accepts relative paths makes them absolute
    /// before calling <c>Run(args)</c>, because the running copy's working directory is not the second launch's.
    /// Ignored without <see cref="SingleInstance"/>.
    /// </summary>
    public bool ForwardArguments { get; set; }

    /// <summary>
    /// How the root window is put on screen at startup. The default activates it, as a launched app
    /// should. Set <see cref="WindowShowMode.Maximized"/> for an app that always wants the whole
    /// screen — that is the only way to get there without the window first appearing at its normal
    /// size — <see cref="WindowShowMode.Inactive"/> for a run that must not steal focus but still
    /// needs a window on screen, or <see cref="WindowShowMode.Hidden"/> for one that needs a live
    /// window to dispatch against but must not be seen at all.
    /// </summary>
    public WindowShowMode RootWindowShowMode { get; set; } = WindowShowMode.Activated;

    public Assembly[] Assemblies { get; set; } = [];

    /// <summary>
    /// Opts out of assembly scanning and uses <see cref="RootViewModelFactory"/> plus explicit
    /// <c>DataTemplateBinder.RegisterAot</c> mappings instead. This is required for NativeAOT apps.
    /// </summary>
    public bool UseReflectionBootstrap { get; set; } = true;

    /// <summary>
    /// Produces the application root when <see cref="UseReflectionBootstrap"/> is false. The factory
    /// keeps constructor injection explicit and avoids reflecting over <c>[RootViewModel]</c>. A root
    /// <c>AppShellViewModel</c> binds to the framework's <c>AppShellView</c> by itself; register any other shell with
    /// <c>DataTemplateBinder.RegisterAppShellAot</c>.
    /// </summary>
    public Func<IServiceResolver, DarkraiseScreen>? RootViewModelFactory { get; set; }

    /// <summary>App icon used for both the title-bar brand and the native window icon (taskbar/alt-tab).</summary>
    public AppIcon? AppIcon { get; set; }
}
