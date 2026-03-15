using System.Reflection;
using System.Windows.Markup;

namespace Darkraise.WpfEx;

/// <summary>
/// Configuration options for a Darkraise WPF application.
/// </summary>
public class ApplicationConfiguration : MarkupExtension
{
    /// <summary>
    /// Gets or sets the application name.
    /// </summary>
    public string ApplicationName { get; set; } = Assembly.GetEntryAssembly()?.FullName ?? string.Empty;

    /// <summary>
    /// Gets or sets whether to enforce single instance mode.
    /// </summary>
    public bool SingleInstance { get; set; } = true;

    /// <summary>
    /// Gets or sets the unique instance identifier for single instance detection.
    /// </summary>
    public string? InstanceId { get; set; }

    /// <summary>
    /// Gets or sets whether to use a global mutex (cross-user).
    /// </summary>
    public bool UseGlobalMutex { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to auto-register ViewModels from scanned assemblies.
    /// </summary>
    public bool AutoRegisterDefaultViewModels { get; set; } = true;

    /// <summary>
    /// Gets or sets additional assemblies to scan for ViewModels.
    /// </summary>
    public Assembly[] Assemblies { get; set; } = [];

    /// <summary>
    /// Gets or sets whether to use software rendering (for compatibility).
    /// </summary>
    public bool UseSoftwareRendering { get; set; } = false;

    /// <summary>
    /// Gets or sets whether to use the default logging configuration.
    /// </summary>
    public bool UseDefaultLogConfiguration { get; set; } = true;

    /// <summary>
    /// Gets or sets whether to use overlay dialogs instead of separate window dialogs.
    /// When true, dialogs render as an in-window overlay. Requires <see cref="OverlayDialogHost"/>
    /// in the root shell view. Default: false.
    /// </summary>
    public bool UseOverlayDialogs { get; set; }

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return this;
    }
}
